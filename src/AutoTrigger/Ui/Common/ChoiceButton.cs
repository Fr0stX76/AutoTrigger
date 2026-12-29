using System;
using System.Windows.Automation;
using System.Windows.Automation.Peers;
using System.Windows.Automation.Provider;
using UiButton = Wpf.Ui.Controls.Button;
using UiControlAppearance = Wpf.Ui.Controls.ControlAppearance;

namespace AutoTrigger.Ui
{
    // One of a few choices shown as buttons, such as HDR on, off or unchanged. The chosen one has the accent color,
    // and screen readers hear each as an option, selected or not.
    internal sealed class ChoiceButton : UiButton
    {
        private bool _chosen;

        public ChoiceButton()
        {
            SetResourceReference(StyleProperty, typeof(UiButton));
            Appearance = UiControlAppearance.Secondary;
        }

        public bool IsChosen
        {
            get => _chosen;
            set
            {
                bool was = _chosen;
                _chosen = value;
                Appearance = value ? UiControlAppearance.Primary : UiControlAppearance.Secondary;
                if (was != value && UIElementAutomationPeer.FromElement(this) is ChoicePeer peer)
                    peer.SelectionChanged(was, value);
            }
        }

        protected override AutomationPeer OnCreateAutomationPeer() => new ChoicePeer(this);

        private sealed class ChoicePeer : ButtonAutomationPeer, ISelectionItemProvider
        {
            public ChoicePeer(ChoiceButton owner)
                : base(owner)
            {
            }

            private ChoiceButton Choice => (ChoiceButton)Owner;

            public bool IsSelected => Choice.IsChosen;

            public IRawElementProviderSimple SelectionContainer => null;

            public override object GetPattern(PatternInterface patternInterface) =>
                patternInterface == PatternInterface.SelectionItem ? this : base.GetPattern(patternInterface);

            public void Select() => Choice.OnClick();

            public void AddToSelection() => throw new InvalidOperationException("One choice is chosen at a time.");

            public void RemoveFromSelection() => throw new InvalidOperationException("One choice is chosen at a time.");

            public void SelectionChanged(bool was, bool now)
            {
                RaisePropertyChangedEvent(SelectionItemPatternIdentifiers.IsSelectedProperty, was, now);
                if (now)
                    RaiseAutomationEvent(AutomationEvents.SelectionItemPatternOnElementSelected);
            }

            protected override AutomationControlType GetAutomationControlTypeCore() => AutomationControlType.RadioButton;

            protected override string GetClassNameCore() => nameof(ChoiceButton);
        }
    }
}
