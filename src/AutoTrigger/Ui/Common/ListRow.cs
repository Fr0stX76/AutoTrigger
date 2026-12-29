using System;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Automation.Peers;
using System.Windows.Automation.Provider;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;

namespace AutoTrigger.Ui
{
    internal sealed class ListRow : Border
    {
        private static readonly Style FocusStyle = Res.FocusOutline(new CornerRadius(4));

        private readonly Border _pill;
        private bool _selected;

        // label: the text that names the row for screen readers, kept up to date with it.
        public ListRow(UIElement content, Thickness padding, TextBlock label)
        {
            Label = label;
            AutomationProperties.SetLabeledBy(this, label);
            CornerRadius = new CornerRadius(4);
            Padding = padding;
            Background = Brushes.Transparent;
            Focusable = true;
            FocusVisualStyle = FocusStyle;
            _pill = new Border
            {
                Width = 3,
                Height = 16,
                CornerRadius = new CornerRadius(2),
                HorizontalAlignment = HorizontalAlignment.Left,
                VerticalAlignment = VerticalAlignment.Center,
                Margin = new Thickness(-padding.Left, 0, 0, 0),
                Visibility = Visibility.Hidden,
            };
            _pill.SetResourceReference(Border.BackgroundProperty, Res.AccentFill);
            var grid = new Grid();
            grid.Children.Add(_pill);
            grid.Children.Add(content);
            Child = grid;

            MouseEnter += (s, e) => UpdateBackground();
            MouseLeave += (s, e) => UpdateBackground();
            MouseLeftButtonDown += (s, e) =>
            {
                Focus();
                Clicked?.Invoke();
            };
            KeyDown += (s, e) =>
            {
                if (e.Key == Key.Enter || e.Key == Key.Space)
                {
                    Clicked?.Invoke();
                    e.Handled = true;
                }
            };
        }

        public event Action Clicked;

        public TextBlock Label { get; }

        // The row chosen is told to screen readers too, not only drawn.
        public bool IsSelected
        {
            get => _selected;
            set
            {
                bool was = _selected;
                _selected = value;
                _pill.Visibility = value ? Visibility.Visible : Visibility.Hidden;
                UpdateBackground();
                if (was != value && UIElementAutomationPeer.FromElement(this) is RowPeer peer)
                    peer.SelectionChanged(was, value);
            }
        }

        protected override AutomationPeer OnCreateAutomationPeer() => new RowPeer(this);

        private void UpdateBackground()
        {
            if (_selected)
                SetResourceReference(BackgroundProperty, IsMouseOver ? Res.SubtlePressed : Res.SubtleHover);
            else if (IsMouseOver)
                SetResourceReference(BackgroundProperty, Res.SubtleHover);
            else
                Background = Brushes.Transparent;
        }

        private sealed class RowPeer : FrameworkElementAutomationPeer, ISelectionItemProvider
        {
            public RowPeer(ListRow owner)
                : base(owner)
            {
            }

            private ListRow Row => (ListRow)Owner;

            public bool IsSelected => Row.IsSelected;

            public IRawElementProviderSimple SelectionContainer => null;

            public override object GetPattern(PatternInterface patternInterface) =>
                patternInterface == PatternInterface.SelectionItem ? this : base.GetPattern(patternInterface);

            public void Select() => Row.Clicked?.Invoke();

            public void AddToSelection() => throw new InvalidOperationException("One row is chosen at a time.");

            public void RemoveFromSelection() => throw new InvalidOperationException("One row is chosen at a time.");

            public void SelectionChanged(bool was, bool now)
            {
                RaisePropertyChangedEvent(SelectionItemPatternIdentifiers.IsSelectedProperty, was, now);
                if (now)
                    RaiseAutomationEvent(AutomationEvents.SelectionItemPatternOnElementSelected);
            }

            protected override AutomationControlType GetAutomationControlTypeCore() => AutomationControlType.ListItem;

            protected override string GetClassNameCore() => nameof(ListRow);
        }
    }
}
