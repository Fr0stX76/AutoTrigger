using System;
using System.Windows;
using System.Windows.Media;
using AutoTrigger.Core.Model;

namespace AutoTrigger.Ui
{
    internal enum AppMark
    {
        None,
        Open,
        Error,
    }

    // The dot of an application, 12 px at every size: green when open, red with "!" while its error line stays. The
    // "!" is the one of the tray icon (ErrorMark).
    internal sealed class MarkDot : FrameworkElement
    {
        public const double Size = 12;

        public static readonly DependencyProperty OpenBrushProperty = DependencyProperty.Register(nameof(OpenBrush),
            typeof(Brush), typeof(MarkDot), new FrameworkPropertyMetadata(null, FrameworkPropertyMetadataOptions.AffectsRender));

        // The red of the tray icon in every theme, so that the white "!" stays readable.
        private static readonly Brush ErrorBrush = Frozen(Color.FromRgb(0xD1, 0x34, 0x38));

        private AppMark _mark;

        public MarkDot()
        {
            Width = Size;
            Height = Size;
            Visibility = Visibility.Collapsed;
            SetResourceReference(OpenBrushProperty, Res.Success);
        }

        public Brush OpenBrush
        {
            get => (Brush)GetValue(OpenBrushProperty);
            set => SetValue(OpenBrushProperty, value);
        }

        public AppMark Mark
        {
            get => _mark;
            set
            {
                if (_mark == value)
                    return;
                _mark = value;
                Visibility = value == AppMark.None ? Visibility.Collapsed : Visibility.Visible;
                InvalidateVisual();
            }
        }

        protected override void OnDpiChanged(DpiScale oldDpi, DpiScale newDpi)
        {
            base.OnDpiChanged(oldDpi, newDpi);
            InvalidateVisual();
        }

        protected override void OnRender(DrawingContext drawingContext)
        {
            if (_mark == AppMark.None)
                return;
            Brush fill = _mark == AppMark.Error ? ErrorBrush : OpenBrush ?? Brushes.Green;
            double scale = VisualTreeHelper.GetDpi(this).DpiScaleX;
            ErrorMark mark = ErrorMark.For((int)Math.Round(Size * scale, MidpointRounding.AwayFromZero));
            double left = mark.Left / scale;
            double right = (mark.Left + mark.Width) / scale;
            double top = mark.Top / scale;
            double barBottom = (mark.Top + mark.Bar) / scale;
            double dotTop = mark.DotTop / scale;
            double bottom = (mark.DotTop + mark.Width) / scale;

            // Every guideline is a whole number of device pixels from the top left of the dot, so that the dot and the
            // "!" move onto the pixel grid together.
            var guides = new GuidelineSet(new[] { 0, left, right }, new[] { 0, top, barBottom, dotTop, bottom });
            guides.Freeze();
            drawingContext.PushGuidelineSet(guides);
            drawingContext.DrawEllipse(fill, null, new Point(Size / 2, Size / 2), Size / 2, Size / 2);
            if (_mark == AppMark.Error)
            {
                drawingContext.DrawRectangle(Brushes.White, null, new Rect(left, top, right - left, barBottom - top));
                drawingContext.DrawRectangle(Brushes.White, null, new Rect(left, dotTop, right - left, bottom - dotTop));
            }
            drawingContext.Pop();
        }

        private static SolidColorBrush Frozen(Color color)
        {
            var brush = new SolidColorBrush(color);
            brush.Freeze();
            return brush;
        }
    }
}
