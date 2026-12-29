using System;

namespace AutoTrigger.Core.Model
{
    // The "!" of a red dot, in whole device pixels from the top left of the dot. Its width and height have the parity of
    // the dot, so that it is centered on whole pixels at every size.
    public readonly struct ErrorMark
    {
        private ErrorMark(int left, int top, int width, int bar, int gap)
        {
            Left = left;
            Top = top;
            Width = width;
            Bar = bar;
            Gap = gap;
        }

        public int Left { get; }

        public int Top { get; }

        public int Width { get; }

        public int Bar { get; }

        public int Gap { get; }

        public int Height => Bar + Gap + Width;

        public int DotTop => Top + Bar + Gap;

        public static ErrorMark For(int diameter)
        {
            int width = Math.Max(diameter % 2 == 0 ? 2 : 3, NearestWithParity(diameter * 0.16, diameter));
            int gap = Math.Max(1, width / 2);
            double barSize = diameter * 0.375;
            int bar = (int)Math.Round(barSize, MidpointRounding.AwayFromZero);
            if ((diameter - bar - gap - width) % 2 != 0)
                bar += barSize >= bar ? 1 : -1;
            return new ErrorMark((diameter - width) / 2, (diameter - bar - gap - width) / 2, width, bar, gap);
        }

        // Ties go to the larger value.
        private static int NearestWithParity(double size, int diameter)
        {
            int low = (int)Math.Floor(size);
            if ((diameter - low) % 2 != 0)
                low--;
            int high = low + 2;
            return size - low < high - size ? low : high;
        }
    }
}
