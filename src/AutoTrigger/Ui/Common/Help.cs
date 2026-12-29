using System.Windows;
using System.Windows.Automation;
using System.Windows.Media;

namespace AutoTrigger.Ui
{
    // The help sentence of an option: shown in the tooltip of its line, after the full text of a label cut by the
    // layout (CutText), and given to screen readers as the help text of its control.
    internal static class Help
    {
        private static readonly DependencyProperty TextProperty =
            DependencyProperty.RegisterAttached("Text", typeof(string), typeof(Help));

        // Settings, "Show help in tooltips"; screen readers keep the help either way.
        public static bool Shown { get; set; } = true;

        // Hovering anything in the area without a tooltip of its own shows the help, the label and the control alike.
        public static void Attach(FrameworkElement area, string text, UIElement control = null)
        {
            if (string.IsNullOrEmpty(text))
                return;
            area.SetValue(TextProperty, text);
            if (area.ToolTip == null)
                area.ToolTip = CutText.Marker;
            if (control != null)
                AutomationProperties.SetHelpText(control, text);
        }

        // The help of the element or of the nearest area around it.
        public static string Find(DependencyObject element)
        {
            for (DependencyObject current = element; current != null; current = Parent(current))
            {
                if (current.GetValue(TextProperty) is string text)
                    return text;
            }
            return null;
        }

        private static DependencyObject Parent(DependencyObject element) =>
            element is Visual ? VisualTreeHelper.GetParent(element) ?? LogicalTreeHelper.GetParent(element)
                : LogicalTreeHelper.GetParent(element);
    }
}
