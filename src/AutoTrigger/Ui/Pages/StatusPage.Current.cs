using System;
using System.Collections.Generic;
using System.Linq;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Documents;
using AutoTrigger.Core.Engine;
using AutoTrigger.Core.Model;
using AutoTrigger.Core.Text;

namespace AutoTrigger.Ui
{
    // The Current application card: at the top the error summary, one line per source whose error is not cleared;
    // then one block per open application shown as running, the most recent at the top.
    internal sealed partial class StatusPage
    {
        // Lines of actions shown under an error line, the others counted.
        private const int MaxErrorLines = 5;

        private readonly StackPanel _errorList = new StackPanel();
        private List<ErrorSource> _errorSources = new List<ErrorSource>();
        private readonly StackPanel _currentList = new StackPanel();
        private readonly Dictionary<Guid, CurrentBlock> _blocks = new Dictionary<Guid, CurrentBlock>();
        private Dictionary<Guid, Profile> _profiles = new Dictionary<Guid, Profile>();
        private AppSettings _settings = new AppSettings();
        private EngineSnapshot _snapshot = EngineSnapshot.Empty;
        private string _shownBlocks;

        public event Action OpenLogRequested;

        public event Action<Guid> ClearErrorsRequested;

        private Border BuildCurrentCard()
        {
            var panel = new StackPanel();
            panel.Children.Add(_errorList);
            panel.Children.Add(_currentList);
            var grid = new Grid();
            grid.Children.Add(panel);
            return Card(grid, Spacing.Panel);
        }

        // The sources with an error not cleared, the most recent first; their dots turn red on this page.
        public void ShowErrors(IReadOnlyList<ErrorSource> sources)
        {
            _errorSources = sources.ToList();
            _errorIds = new HashSet<Guid>(sources.Select(s => s.Id));
            ShowStates();
            foreach (CurrentBlock block in _blocks.Values)
                block.ShowState();
            _errorList.Children.Clear();
            for (int i = 0; i < sources.Count; i++)
            {
                if (i > 0)
                    _errorList.Children.Add(Kit.Separator(new Thickness(0, Spacing.Medium, 0, Spacing.Medium)));
                _errorList.Children.Add(ErrorLine(sources[i]));
            }
            if (sources.Count > 0)
                _errorList.Children.Add(Kit.Separator(new Thickness(0, Spacing.Medium, 0, Spacing.Medium)));
        }

        private void ShowStates()
        {
            foreach (Action show in _showState.Values)
                show();
        }

        // "Error: name · Open log", Clear on the right, then the actions that failed.
        private StackPanel ErrorLine(ErrorSource source)
        {
            string name = source.Name;
            var head = new Grid();
            head.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            head.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            head.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            var dot = new MarkDot { Mark = AppMark.Error, Margin = Spacing.Right(Spacing.Medium), VerticalAlignment = VerticalAlignment.Center };
            head.Children.Add(dot);
            TextBlock text = Res.Text(string.Empty);
            text.TextWrapping = TextWrapping.Wrap;
            text.TextTrimming = TextTrimming.None;
            text.Inlines.Clear();
            text.Inlines.Add(new Run(Texts.ErrorOf(name)));
            text.Inlines.Add(new Run(Separator));
            text.Inlines.Add(Kit.InlineLink(new Run(Texts.OpenLog), () => OpenLogRequested?.Invoke()));
            Grid.SetColumn(text, 1);
            head.Children.Add(text);
            var clear = Kit.Button(Texts.ClearErrors);
            clear.Margin = Spacing.Left(Spacing.Medium);
            clear.VerticalAlignment = VerticalAlignment.Center;
            AutomationProperties.SetName(clear, Texts.ClearErrors + " " + name);
            Guid id = source.Id;
            clear.Click += (s, e) => ClearErrorsRequested?.Invoke(id);
            Grid.SetColumn(clear, 2);
            head.Children.Add(clear);

            var line = new StackPanel();
            line.Children.Add(head);
            int shown = Math.Min(source.Lines.Count, MaxErrorLines);
            for (int i = 0; i < shown; i++)
                line.Children.Add(ErrorDetail(source.Lines[i]));
            if (source.Lines.Count > shown)
                line.Children.Add(ErrorDetail(Texts.OthersCount(source.Lines.Count - shown)));
            return line;
        }

        private static TextBlock ErrorDetail(string text)
        {
            TextBlock detail = Res.Text(text, 12, null, Res.TextSecondary);
            detail.Margin = new Thickness(MarkDot.Size + Spacing.Medium, 2, 0, 0);
            return detail;
        }

        // Settings change: profiles, names and imported icons are shown again.
        private void RebuildCurrent()
        {
            ShowErrors(_errorSources);
            _shownBlocks = null;
            _blocks.Clear();
            ShowCurrent(_snapshot);
        }

        private void ShowCurrent(EngineSnapshot snapshot)
        {
            _snapshot = snapshot;
            List<AppStatus> open = snapshot.Apps
                .Where(a => a.Running && _apps.TryGetValue(a.Id, out AppEntry app) && app.ShowAsOpen)
                .OrderByDescending(a => a.OpenedAt)
                .ToList();
            string shown = string.Join("|", open.Select(a => a.Id));
            if (shown != _shownBlocks)
            {
                _shownBlocks = shown;
                _currentList.Children.Clear();
                foreach (Guid gone in _blocks.Keys.Where(id => open.All(a => a.Id != id)).ToList())
                    _blocks.Remove(gone);
                if (open.Count == 0)
                    _currentList.Children.Add(Res.Text(Texts.NoApplicationOpen));
                for (int i = 0; i < open.Count; i++)
                {
                    if (i > 0)
                        _currentList.Children.Add(Kit.Separator(new Thickness(0, Spacing.Medium, 0, Spacing.Medium)));
                    if (!_blocks.TryGetValue(open[i].Id, out CurrentBlock block))
                        _blocks[open[i].Id] = block = new CurrentBlock(this, _apps[open[i].Id]);
                    _currentList.Children.Add(block.Root);
                }
            }
            DateTime now = DateTime.UtcNow;
            foreach (AppStatus status in open)
                _blocks[status.Id].Show(status, now);
        }

        // The times move on while the page is shown; App calls it on the timer that reads the displays again.
        public void RefreshTimes()
        {
            DateTime now = DateTime.UtcNow;
            foreach (CurrentBlock block in _blocks.Values)
                block.ShowTime(now);
        }

        private sealed class CurrentBlock
        {
            private readonly StatusPage _page;
            private readonly AppEntry _app;
            private readonly AppIconBox _icon;
            private readonly TextBlock _inFront;
            private readonly Run _time = new Run();
            private readonly StackPanel _progress = new StackPanel { Margin = Spacing.Top(Spacing.Small) };
            private readonly TextBlock _actions = Res.Text(string.Empty, 12, null, Res.TextSecondary);
            private readonly ProgressBar _bar = new ProgressBar { Height = 4, Minimum = 0, Margin = Spacing.Top(Spacing.Tight) };
            private readonly Grid _current = new Grid { Margin = Spacing.Top(Spacing.Small) };
            private readonly TextBlock _result = Res.Text(string.Empty, 12, null, Res.TextSecondary);
            private DateTime _openedAt;
            private ProfileAction _shownAction;

            public CurrentBlock(StatusPage page, AppEntry app)
            {
                _page = page;
                _app = app;

                var icon = new AppIconBox(40, 8) { VerticalAlignment = VerticalAlignment.Top };
                _icon = icon;
                icon.ShowInitials(app.DisplayName);
                ShowState();
                page._icons.Get(app, icon.ShowImage);

                var head = new Grid();
                head.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
                head.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
                TextBlock name = Res.Text(app.DisplayName, 16, FontWeights.SemiBold);
                head.Children.Add(name);
                _inFront = Res.Text(Texts.InFront, 12, null, Res.AccentFill);
                _inFront.Margin = Spacing.Left(Spacing.Small);
                _inFront.VerticalAlignment = VerticalAlignment.Center;
                Grid.SetColumn(_inFront, 1);
                head.Children.Add(_inFront);

                TextBlock info = Res.Text(string.Empty, 12, null, Res.TextSecondary);
                info.TextWrapping = TextWrapping.Wrap;
                info.TextTrimming = TextTrimming.None;
                info.Margin = Spacing.Top(2);
                info.Inlines.Clear();
                AddProfile(info, app, page._profiles);
                info.Inlines.Add(new Run(Separator));
                info.Inlines.Add(_time);

                _progress.Children.Add(_actions);
                _progress.Children.Add(_bar);
                AutomationProperties.SetLabeledBy(_bar, _actions);
                _current.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
                _current.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
                _progress.Children.Add(_current);
                _result.TextWrapping = TextWrapping.Wrap;
                _result.TextTrimming = TextTrimming.None;
                _result.Margin = Spacing.Top(Spacing.Small);
                _progress.Children.Add(_result);

                var text = new StackPanel { Margin = Spacing.Left(Spacing.Medium) };
                text.Children.Add(head);
                text.Children.Add(info);
                text.Children.Add(_progress);

                Root = new Grid();
                Root.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
                Root.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
                Root.Children.Add(icon);
                Grid.SetColumn(text, 1);
                Root.Children.Add(text);
            }

            public Grid Root { get; }

            public void ShowState() => _icon.ShowState(true, _page._errorIds.Contains(_app.Id), _app.DisplayName);

            // "Profile: name", the name a link to the profile; the language decides where the name goes.
            private void AddProfile(TextBlock line, AppEntry app, Dictionary<Guid, Profile> profiles)
            {
                const string Mark = "\u0001";
                string[] parts = Texts.ProfileOf(Mark).Split(new[] { Mark }, StringSplitOptions.None);
                line.Inlines.Add(new Run(parts[0]));
                if (profiles.TryGetValue(app.ProfileId, out Profile profile))
                {
                    Guid id = profile.Id;
                    line.Inlines.Add(Kit.InlineLink(new Run(ActionText.ProfileName(profile.Name)), () => _page.ProfileClicked?.Invoke(id)));
                }
                else
                {
                    line.Inlines.Add(new Run(Texts.StatusNoProfile));
                }
                if (parts.Length > 1)
                    line.Inlines.Add(new Run(parts[1]));
            }

            public void Show(AppStatus status, DateTime now)
            {
                _openedAt = status.OpenedAt;
                ShowTime(now);
                _inFront.Visibility = status.InFront ? Visibility.Visible : Visibility.Collapsed;

                PassStatus pass = status.Pass;
                // An application without Started actions shows no progress.
                _progress.Visibility = pass == null ? Visibility.Collapsed : Visibility.Visible;
                if (pass == null)
                    return;
                _actions.Text = Texts.ActionsDone(pass.Done, pass.Total);
                _bar.Maximum = Math.Max(1, pass.Total);
                _bar.Value = pass.Done;
                ShowAction(pass.Finished ? null : pass.Current);
                _result.Visibility = pass.Finished ? Visibility.Visible : Visibility.Collapsed;
                if (pass.Finished)
                    ShowResult(pass);
            }

            public void ShowTime(DateTime now) => _time.Text = Texts.RunningFor(TimeText.Duration(now - _openedAt));

            // The action running: its type icon and name; the tooltip tells its type and what it does.
            private void ShowAction(ProfileAction action)
            {
                _current.Visibility = action == null ? Visibility.Collapsed : Visibility.Visible;
                if (action == null || action == _shownAction)
                    return;
                _shownAction = action;
                _current.Children.Clear();
                Wpf.Ui.Controls.SymbolRegular? symbol = ActionText.TypeIcon(action);
                if (symbol != null)
                {
                    FrameworkElement icon = Kit.Symbol(symbol.Value, 16, Res.TextSecondary);
                    icon.Margin = Spacing.Right(Spacing.Small);
                    _current.Children.Add(icon);
                }
                string summary = ActionText.Summary(action, _page._settings);
                TextBlock name = Res.Text(summary, 12, null, Res.TextSecondary);
                name.VerticalAlignment = VerticalAlignment.Center;
                Grid.SetColumn(name, 1);
                _current.Children.Add(name);
                // Not a help sentence: it stays when help in tooltips is off, and it holds the full name if cut.
                string details = ActionText.Details(action, _page._settings);
                string tip = ActionText.TypeName(action) + Separator + summary;
                if (!string.IsNullOrWhiteSpace(details) && details != summary)
                    tip += Environment.NewLine + details;
                name.ToolTip = CutText.PlainTip(tip);
                _current.ToolTip = CutText.PlainTip(tip);
            }

            // The log is opened from the error line at the top of the card.
            private void ShowResult(PassStatus pass) => _result.Text = Texts.ActionResults(pass.Succeeded, pass.Failed);
        }
    }
}
