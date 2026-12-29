using System;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using AutoTrigger.Core.Text;

namespace AutoTrigger.Ui
{
    internal sealed class AppIconBox : Grid
    {
        private static readonly char[] WordSeparators = { ' ', '-', '_', '.' };

        private readonly Image _image;
        private readonly Border _tile;
        private readonly TextBlock _initials;
        private readonly Grid _picture = new Grid();
        private readonly MarkDot _dot;
        private readonly DrawingBrush _cutout;

        public AppIconBox(double size, double radius)
        {
            Width = size;
            Height = size;
            _initials = Res.Text(string.Empty, size >= 40 ? 14 : 12, FontWeights.SemiBold, Res.TextPrimary);
            _initials.HorizontalAlignment = HorizontalAlignment.Center;
            _initials.TextTrimming = TextTrimming.None;
            _tile = new Border { CornerRadius = new CornerRadius(radius), BorderThickness = new Thickness(1), Child = _initials };
            _tile.SetResourceReference(Border.BackgroundProperty, Res.ControlFill);
            _tile.SetResourceReference(Border.BorderBrushProperty, Res.CardStroke);
            _image = new Image
            {
                Width = size - 4,
                Height = size - 4,
                Stretch = Stretch.Uniform,
                HorizontalAlignment = HorizontalAlignment.Center,
                VerticalAlignment = VerticalAlignment.Center,
                Visibility = Visibility.Collapsed,
            };
            RenderOptions.SetBitmapScalingMode(_image, BitmapScalingMode.HighQuality);
            _picture.Children.Add(_tile);
            _picture.Children.Add(_image);
            Children.Add(_picture);

            _dot = new MarkDot { HorizontalAlignment = HorizontalAlignment.Right, VerticalAlignment = VerticalAlignment.Bottom };
            Children.Add(_dot);
            _cutout = Cutout(size, MarkDot.Size);
        }

        // Red with "!" while the application has an error line, green while it is open, else no dot. The dot is cut
        // out from the picture by a thin ring, as on the tray icon. Returns what the dot says, for screen readers.
        public string ShowState(bool open, bool error, string name)
        {
            string text = error ? (open ? Texts.AppRunning + " \u00B7 " : string.Empty) + Texts.ErrorOf(name)
                : open ? Texts.AppRunning : string.Empty;
            AppMark mark = error ? AppMark.Error : open ? AppMark.Open : AppMark.None;
            _dot.Mark = mark;
            _dot.ToolTip = mark == AppMark.None ? null : CutText.PlainTip(text);
            _picture.OpacityMask = mark == AppMark.None ? null : _cutout;
            return text;
        }

        private static DrawingBrush Cutout(double size, double dot)
        {
            double center = size - dot / 2;
            var picture = new CombinedGeometry(GeometryCombineMode.Exclude, new RectangleGeometry(new Rect(0, 0, size, size)),
                new EllipseGeometry(new Point(center, center), dot / 2 + 2, dot / 2 + 2));
            var area = new Rect(0, 0, size, size);
            var mask = new DrawingBrush(new GeometryDrawing(Brushes.Black, null, picture))
            {
                Stretch = Stretch.None,
                ViewboxUnits = BrushMappingMode.Absolute,
                Viewbox = area,
                ViewportUnits = BrushMappingMode.Absolute,
                Viewport = area,
            };
            mask.Freeze();
            return mask;
        }

        public void ShowInitials(string name)
        {
            _initials.Text = Initials(name);
            _tile.Visibility = Visibility.Visible;
            _image.Visibility = Visibility.Collapsed;
        }

        public void ShowImage(ImageSource image)
        {
            if (image == null)
                return;
            _image.Source = image;
            _image.Visibility = Visibility.Visible;
            _tile.Visibility = Visibility.Collapsed;
        }

        private static string Initials(string name)
        {
            string[] words = (name ?? string.Empty).Split(WordSeparators, StringSplitOptions.RemoveEmptyEntries);
            if (words.Length == 0)
                return "?";
            if (words.Length == 1)
                return words[0].Substring(0, Math.Min(2, words[0].Length)).ToUpperInvariant();
            return (words[0].Substring(0, 1) + words[1].Substring(0, 1)).ToUpperInvariant();
        }
    }
}
