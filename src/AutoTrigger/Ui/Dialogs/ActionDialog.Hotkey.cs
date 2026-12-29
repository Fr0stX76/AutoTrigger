using System.Windows.Controls;
using AutoTrigger.Core.Model;
using AutoTrigger.Core.Text;

namespace AutoTrigger.Ui
{
    internal sealed partial class ActionDialog
    {
        private StackPanel _hotkeyPanel;
        private HotkeyBox _hotkeyBox;

        private void BuildHotkey(PressHotkeyAction hotkey)
        {
            _hotkeyPanel = new StackPanel();
            _hotkeyBox = new HotkeyBox(hotkey?.Keys, Texts.PressKeys);
            _hotkeyBox.Captured += keys => ShowError(_error, null);
            _hotkeyPanel.Children.Add(Kit.Field(Texts.KeyboardShortcut, _hotkeyBox, help: Texts.HelpHotkeyKeys));
        }

        private bool TrySaveHotkey(int delay)
        {
            KeyCombination keys = _hotkeyBox.Keys;
            if (!keys.IsSet)
            {
                ShowError(_error, Texts.ErrorNoHotkey);
                return false;
            }
            Profile owner = ShortcutRules.OwnerOf(_settings, keys);
            if (owner != null)
            {
                ShowError(_error, Texts.ErrorHotkeyIsShortcut(ActionText.ProfileName(owner.Name)));
                return false;
            }
            Result = new PressHotkeyAction { Name = _name.Text.Trim(), Keys = keys, DelayMs = delay };
            return true;
        }
    }
}
