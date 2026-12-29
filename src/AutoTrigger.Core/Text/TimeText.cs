using System;
using System.Globalization;

namespace AutoTrigger.Core.Text
{
    public static class TimeText
    {
        // "12 min", "1 h 05 min": whole minutes, with the units added by the program as everywhere else.
        public static string Duration(TimeSpan time)
        {
            long minutes = Math.Max(0, (long)time.TotalMinutes);
            if (minutes < 60)
                return minutes.ToString(CultureInfo.InvariantCulture) + " " + Texts.Minutes;
            return (minutes / 60).ToString(CultureInfo.InvariantCulture) + " " + Texts.Hours + " "
                + (minutes % 60).ToString("00", CultureInfo.InvariantCulture) + " " + Texts.Minutes;
        }
    }
}
