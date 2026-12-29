using System.Globalization;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Documents;
using System.Windows.Media;

namespace AutoTrigger.Ui
{
    // One tooltip for two things: a text that ends with an ellipsis shows in full, whatever the language, and an
    // option shows its help sentence (Help). With neither, nothing shows.
    // Texts get the marker when they are built, so a tooltip set by a page is never replaced.
    internal static class CutText
    {
        public static readonly object Marker = new FullText();

        private const double TipMaxWidth = 360;

        public static void Register()
        {
            EventManager.RegisterClassHandler(typeof(FrameworkElement), FrameworkElement.ToolTipOpeningEvent,
                new ToolTipEventHandler(Opening));
        }

        private static void Opening(object sender, ToolTipEventArgs e)
        {
            var owner = (FrameworkElement)sender;
            if (!(owner.ToolTip is FullText) && !(owner.ToolTip is Tip))
                return;
            TextBlock text = owner as TextBlock ?? MarkedText(owner);
            string full = text != null && IsCut(text) ? text.Text : null;
            string help = Help.Shown ? Help.Find(owner) : null;
            if (full == null && string.IsNullOrEmpty(help))
                e.Handled = true;
            else
                owner.ToolTip = new Tip(full, help);
        }

        // In a combo box, the only marked text is its selection: the list opens in a popup, outside its visual tree.
        private static TextBlock MarkedText(DependencyObject parent)
        {
            for (int i = 0; i < VisualTreeHelper.GetChildrenCount(parent); i++)
            {
                DependencyObject child = VisualTreeHelper.GetChild(parent, i);
                if (child is TextBlock block && (block.ToolTip is FullText || block.ToolTip is Tip))
                    return block;
                TextBlock found = MarkedText(child);
                if (found != null)
                    return found;
            }
            return null;
        }

        private static bool IsCut(TextBlock block)
        {
            if (block.TextTrimming == TextTrimming.None || block.TextWrapping != TextWrapping.NoWrap || string.IsNullOrEmpty(block.Text))
                return false;
            var typeface = new Typeface(block.FontFamily, block.FontStyle, block.FontWeight, block.FontStretch);
            var formatted = new FormattedText(block.Text, CultureInfo.CurrentUICulture, block.FlowDirection, typeface,
                block.FontSize, Brushes.Black, VisualTreeHelper.GetDpi(block).PixelsPerDip);
            // Layout rounding can make a text that fits up to a pixel narrower than measured.
            return formatted.Width > block.ActualWidth - block.Padding.Left - block.Padding.Right + 1;
        }

        // Not a string, so screen readers do not read every text twice as its help text.
        private sealed class FullText
        {
            public override string ToString() => string.Empty;
        }

        // A tooltip of its own, laid out as the composed ones: wrapped and aligned to the left.
        public static TextBlock PlainTip(string text) => new TextBlock
        {
            Text = text,
            TextWrapping = TextWrapping.Wrap,
            TextAlignment = TextAlignment.Left,
            MaxWidth = TipMaxWidth,
        };

        // The full text first, then the help, wrapped so that a long sentence in any language stays readable.
        private sealed class Tip : TextBlock
        {
            public Tip(string full, string help)
            {
                TextWrapping = TextWrapping.Wrap;
                // The tooltip style of WPF UI justifies its text; Windows aligns it to the left.
                TextAlignment = TextAlignment.Left;
                MaxWidth = TipMaxWidth;
                if (full != null)
                    Inlines.Add(new Run(full) { FontWeight = help == null ? FontWeights.Normal : FontWeights.SemiBold });
                if (full != null && help != null)
                    Inlines.Add(new LineBreak());
                if (help != null)
                    Inlines.Add(new Run(help));
            }
        }
    }
}
