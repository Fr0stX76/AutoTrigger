using System;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using AutoTrigger.Core.Engine;
using AutoTrigger.Core.Logging;
using AutoTrigger.Core.Model;
using AutoTrigger.Core.Text;
using Microsoft.Win32;
using ToggleSwitch = Wpf.Ui.Controls.ToggleSwitch;
using UiButton = Wpf.Ui.Controls.Button;
using UiTextBox = Wpf.Ui.Controls.TextBox;

namespace AutoTrigger.Ui
{
    internal sealed class ApplicationDialog : FormDialog
    {
        private const int SaveWaitMs = 500;

        private readonly AppSettings _settings;
        private readonly AppEntry _existing;
        private readonly AppIcons _icons;
        private readonly UiTextBox _path;
        private readonly UiTextBox _name;
        private readonly AppIconBox _icon = new AppIconBox(44, 8);
        private readonly RadioButton _byPath;
        private readonly RadioButton _byName;
        private readonly ToggleSwitch _waitForReopen;
        private readonly ToggleSwitch _showAsOpen;
        private readonly TextBlock _error = ErrorLine();
        private readonly TextBlock _iconError = ErrorLine();
        private readonly TextBlock _iconHint;
        private readonly UiButton _removeIcon;
        private Guid _profileId;
        private string _launch;
        private string _autoName = string.Empty;
        private string _iconPath = string.Empty;
        private int _reopenWaitSec;
        private string _programPath;
        private Task<ProgramInfo> _program;

        // Kept here until Save, so that Cancel leaves the icon as it was.
        private byte[] _pendingIcon;
        private bool _iconRemoved;

        public ApplicationDialog(AppSettings settings, AppEntry existing, IProcessSystem processes, AppIcons icons)
            : base(null,
                existing == null ? Texts.AddApplication : Texts.EditApplication,
                existing == null ? Texts.Add : Texts.Save,
                600)
        {
            _settings = settings;
            _existing = existing;
            _icons = icons;
            _profileId = existing?.ProfileId ?? Guid.Empty;
            if (settings.FindProfile(_profileId) == null)
                _profileId = Guid.Empty;

            _path = Kit.TextField(existing?.Path ?? string.Empty, null, Texts.ChooseExe);
            _path.LostKeyboardFocus += (s, e) => ProgramChanged();
            var pathRow = new Grid();
            pathRow.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            pathRow.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            pathRow.Children.Add(_path);
            var browse = Kit.Button(Texts.Browse);
            browse.Margin = Spacing.Left(Spacing.Small);
            browse.Click += (s, e) =>
            {
                string chosen = ActionDialog.BrowseForFile(_path.Text, true);
                if (chosen == null)
                    return;
                _path.Text = chosen;
                ProgramChanged();
            };
            Grid.SetColumn(browse, 1);
            pathRow.Children.Add(browse);
            var program = new StackPanel();
            program.Children.Add(pathRow);
            var running = Kit.Button(Texts.ChooseRunning, Kit.IconList);
            running.HorizontalAlignment = HorizontalAlignment.Left;
            running.Margin = Spacing.Top(Spacing.Small);
            running.Click += (s, e) =>
            {
                var picker = new ProcessPickerDialog(processes);
                if (!picker.Run(this))
                    return;
                _path.Text = picker.SelectedPath;
                ProgramChanged();
            };
            program.Children.Add(running);
            Body.Children.Add(Kit.Field(Texts.Program, program, named: _path));

            _name = Kit.TextField(existing?.Name ?? string.Empty, null, Texts.NameFromProgram);
            Body.Children.Add(Kit.Field(Texts.DisplayName, _name));

            // The buttons sit next to the icon they change, under its label.
            var iconRow = new StackPanel { Orientation = Orientation.Horizontal };
            iconRow.Children.Add(_icon);
            var importIcon = Kit.Button(Texts.ImportIcon);
            importIcon.Margin = Spacing.Left(Spacing.Medium);
            importIcon.VerticalAlignment = VerticalAlignment.Center;
            importIcon.Click += (s, e) => ImportIcon();
            iconRow.Children.Add(importIcon);
            _removeIcon = Kit.Button(Texts.RemoveIcon);
            _removeIcon.Margin = Spacing.Left(Spacing.Small);
            _removeIcon.VerticalAlignment = VerticalAlignment.Center;
            _removeIcon.Click += (s, e) => IconChanged(null, true);
            iconRow.Children.Add(_removeIcon);
            StackPanel iconField = Kit.Field(Texts.Icon, iconRow);
            _iconHint = Kit.Wrapped(Texts.IconShortcutHint, 12, Res.TextSecondary);
            _iconHint.Margin = Spacing.Top(Spacing.Tight);
            _iconHint.Visibility = Visibility.Collapsed;
            iconField.Children.Add(_iconHint);
            iconField.Children.Add(_iconError);
            Body.Children.Add(iconField);

            bool byName = existing != null && existing.MatchByFileName;
            _byPath = new RadioButton { Content = Texts.FullPath, GroupName = "recognize", IsChecked = !byName };
            _byName = new RadioButton
            {
                Content = Texts.FileNameOnly,
                GroupName = "recognize",
                IsChecked = byName,
                Margin = Spacing.Left(Spacing.Large),
            };
            var recognize = new StackPanel { Orientation = Orientation.Horizontal };
            recognize.Children.Add(_byPath);
            recognize.Children.Add(_byName);
            Body.Children.Add(Kit.Field(Texts.RecognizeBy, recognize, help: Texts.HelpRecognizeBy));

            // The seconds stay in place while the switch is off, so the dialog does not change size.
            _reopenWaitSec = existing?.ReopenWaitSec ?? AppEntry.DefaultReopenWaitSec;
            TextBox reopenSeconds = Kit.NumberBox(_reopenWaitSec, AppEntry.MinReopenWaitSec, AppEntry.MaxReopenWaitSec,
                v => _reopenWaitSec = v, 72);
            reopenSeconds.Margin = Spacing.Left(Spacing.Large);
            System.Windows.Automation.AutomationProperties.SetName(reopenSeconds, Texts.WaitForReopen);
            _waitForReopen = Kit.Switch(existing != null && existing.WaitForReopen,
                on => reopenSeconds.IsEnabled = on, Texts.WaitForReopen);
            System.Windows.Automation.AutomationProperties.SetHelpText(_waitForReopen, Texts.WaitForReopenHint);
            reopenSeconds.IsEnabled = _waitForReopen.IsChecked == true;
            var reopenRow = new StackPanel { Orientation = Orientation.Horizontal };
            reopenRow.Children.Add(_waitForReopen);
            reopenRow.Children.Add(reopenSeconds);
            TextBlock reopenUnit = Kit.Caption(Texts.Seconds);
            reopenUnit.Margin = Spacing.Left(Spacing.Small);
            reopenUnit.VerticalAlignment = VerticalAlignment.Center;
            reopenRow.Children.Add(reopenUnit);
            StackPanel reopenField = Kit.Field(Texts.WaitForReopen, reopenRow);
            TextBlock reopenHint = Kit.Wrapped(Texts.WaitForReopenHint, 12, Res.TextSecondary);
            reopenHint.Margin = Spacing.Top(Spacing.Tight);
            reopenField.Children.Add(reopenHint);
            Body.Children.Add(reopenField);

            ComboBox profile = Kit.WithScrollBar(Kit.Combo(Kit.ProfileChoices(settings), _profileId, id => _profileId = id));
            profile.HorizontalAlignment = HorizontalAlignment.Stretch;
            Body.Children.Add(Kit.Field(Texts.Profile, profile, help: Texts.HelpProfile));

            _launch = existing == null ? LaunchChoices.None : LaunchChoices.KeyOf(existing);
            ComboBox launch = Kit.WithScrollBar(Kit.Combo(LaunchChoices.For(settings), _launch, key => _launch = key));
            launch.HorizontalAlignment = HorizontalAlignment.Stretch;
            Body.Children.Add(Kit.Field(Texts.LaunchButton, launch, help: Texts.HelpLaunchButton));

            _showAsOpen = Kit.Switch(existing == null || existing.ShowAsOpen, _ => { }, Texts.ShowAsOpen);
            Body.Children.Add(Kit.Field(Texts.ShowAsOpen, _showAsOpen, help: Texts.HelpShowAsOpen));
            Body.Children.Add(_error);

            _icon.ShowInitials(existing?.DisplayName);
            ShowIcon();
            _removeIcon.IsEnabled = UsesImportedIcon;
            Loaded += (s, e) => _path.Focus();
        }

        public AppEntry Result { get; private set; }

        private void ProgramChanged()
        {
            string path = ActionExecutor.ExpandPath(_path.Text);
            ShowIcon();
            if (path.Length == 0)
                return;
            ReadProgram(path).ContinueWith(t => Dispatcher.BeginInvoke(new Action(() =>
            {
                if (t.Status != TaskStatus.RanToCompletion || ActionExecutor.ExpandPath(_path.Text) != path)
                    return;
                if (_name.Text.Trim().Length == 0 || _name.Text == _autoName)
                {
                    _autoName = t.Result.Name;
                    _name.Text = _autoName;
                }
            })), TaskScheduler.Default);
        }

        private sealed class ProgramInfo
        {
            public bool Exists;
            public string Name;
        }

        // A typed path can be on a network share that does not answer: the file is read off the UI thread, once per path.
        private Task<ProgramInfo> ReadProgram(string path)
        {
            if (_program == null || _programPath != path)
            {
                _programPath = path;
                _program = Task.Run(() => new ProgramInfo { Exists = File.Exists(path), Name = SuggestedName(path) });
            }
            return _program;
        }

        // Saving waits a moment for that reading, enough for a local file; a share that does not answer is not waited for.
        // A file found missing is looked for again, as it may have been copied there since.
        private ProgramInfo KnownProgram(string path)
        {
            Task<ProgramInfo> read = ReadProgram(path);
            if (read.Status == TaskStatus.RanToCompletion && !read.Result.Exists)
            {
                _program = null;
                read = ReadProgram(path);
            }
            return Task.WaitAny(new Task[] { read }, SaveWaitMs) == 0 && read.Status == TaskStatus.RanToCompletion ? read.Result : null;
        }

        private bool UsesImportedIcon => _pendingIcon != null || (!_iconRemoved && _icons.Custom.Existing(_existing) != null);

        private void ShowIcon(bool force = false)
        {
            string path = ActionExecutor.ExpandPath(_path.Text);
            if (path == _iconPath && !force)
                return;
            _iconPath = path;
            _icon.ShowInitials(_name.Text.Length > 0 ? _name.Text : SafeName(path));
            if (_pendingIcon != null)
                _icon.ShowImage(AppIcons.FromIco(_pendingIcon));
            else if (UsesImportedIcon)
                _icons.Get(_existing, _icon.ShowImage);
            else if (path.Length > 0)
                _icons.Get(path, image => { if (_iconPath == path && !UsesImportedIcon) _icon.ShowImage(image); });
        }

        private void ImportIcon()
        {
            string types = string.Join(";", IconImport.Extensions.Select(e => "*" + e));
            var dialog = new OpenFileDialog
            {
                CheckFileExists = true,
                Filter = ActionDialog.FilterName(Texts.FileTypeIcons) + " (" + types + ")|" + types,
            };
            if (dialog.ShowDialog(this) != true)
                return;
            byte[] ico = IconImport.FromFile(dialog.FileName);
            if (ico == null)
            {
                ShowError(_iconError, Texts.IconUnusable);
                return;
            }
            IconChanged(ico, false);
        }

        private void IconChanged(byte[] ico, bool removed)
        {
            _pendingIcon = ico;
            _iconRemoved = removed;
            ShowError(_iconError, null);
            // A shortcut already on the desktop keeps the icon it was made with.
            _iconHint.Visibility = _existing != null ? Visibility.Visible : Visibility.Collapsed;
            _removeIcon.IsEnabled = UsesImportedIcon;
            ShowIcon(true);
        }

        private bool SaveIcon(AppEntry entry)
        {
            try
            {
                if (_pendingIcon != null)
                    _icons.Custom.Save(entry.Id, _pendingIcon);
                else if (_iconRemoved)
                    _icons.Custom.Delete(entry.Id);
                else
                    return true;
                entry.CustomIcon = _pendingIcon != null;
                return true;
            }
            catch (Exception ex) when (ex is IOException || ex is UnauthorizedAccessException)
            {
                Log.Error("Imported icon not saved", ex);
                ShowError(_iconError, Texts.IconSaveFailed(ex.Message));
                return false;
            }
        }

        private static string SuggestedName(string path)
        {
            try
            {
                if (File.Exists(path))
                {
                    FileVersionInfo info = FileVersionInfo.GetVersionInfo(path);
                    if (!string.IsNullOrWhiteSpace(info.FileDescription))
                        return info.FileDescription.Trim();
                    if (!string.IsNullOrWhiteSpace(info.ProductName))
                        return info.ProductName.Trim();
                }
            }
            catch (Exception ex) when (ex is IOException || ex is UnauthorizedAccessException || ex is ArgumentException)
            {
                // A file Windows cannot read gets the name of its file, as one without a description.
            }
            return SafeName(path);
        }

        private static string SafeName(string path)
        {
            try
            {
                return Path.GetFileNameWithoutExtension(path);
            }
            catch (ArgumentException)
            {
                return path;
            }
        }

        protected override bool TrySave()
        {
            string path = ActionExecutor.ExpandPath(_path.Text);
            if (path.Length == 0 || !path.EndsWith(".exe", StringComparison.OrdinalIgnoreCase))
            {
                ShowError(_error, Texts.ErrorChooseExe);
                return false;
            }
            bool pathChanged = _existing == null || !PathMatcher.SamePath(_existing.Path, path);
            ProgramInfo program = KnownProgram(path);
            if (pathChanged && program != null && !program.Exists)
            {
                ShowError(_error, Texts.ErrorFileMissing);
                return false;
            }
            string name = _name.Text.Trim();
            if (name.Length == 0)
                name = program?.Name ?? SafeName(path);

            AppEntry entry = _existing ?? new AppEntry();
            if (!SaveIcon(entry))
                return false;
            entry.Path = path;
            entry.Name = name;
            entry.MatchByFileName = _byName.IsChecked == true;
            entry.WaitForReopen = _waitForReopen.IsChecked == true;
            entry.ReopenWaitSec = _reopenWaitSec;
            entry.ShowAsOpen = _showAsOpen.IsChecked == true;
            entry.ProfileId = _profileId;
            LaunchChoices.Apply(entry, _launch);
            Result = entry;
            return true;
        }
    }
}
