using System;
using System.Collections.Generic;
using System.Linq;

namespace AutoTrigger.Core.Model
{
    public enum TrayBadge
    {
        None,
        Open,
        Error,
        Update,
    }

    public static class TrayStatus
    {
        // Windows keeps 127 characters of a tray tooltip and cuts the rest without an ellipsis.
        public const int MaxToolTipLength = 127;

        private const string Separator = " \u00B7 ";
        private const string Ellipsis = "\u2026";

        // The tray shows a tooltip with line breaks on several lines.
        private const string LineBreak = "\n";

        // An error first, then an open application, then an update. While paused, nothing counts as open.
        public static TrayBadge BadgeFor(bool error, bool paused, int openApps, bool update)
        {
            if (error)
                return TrayBadge.Error;
            if (!paused && openApps > 0)
                return TrayBadge.Open;
            return update ? TrayBadge.Update : TrayBadge.None;
        }

        // One line per application, "name · status": those with an error first, the most recent first, then those
        // open, each once; an open application with an error says only error, as its dot. While paused, nothing
        // counts as open.
        public static List<string> Lines(IReadOnlyList<KeyValuePair<Guid, string>> errors,
            IReadOnlyList<KeyValuePair<Guid, string>> open, bool paused, string error, string running)
        {
            var lines = errors.Select(e => e.Value + Separator + error).ToList();
            if (!paused)
            {
                var listed = new HashSet<Guid>(errors.Select(e => e.Key));
                lines.AddRange(open.Where(o => listed.Add(o.Key)).Select(o => o.Value + Separator + running));
            }
            return lines;
        }

        // The head and the update on the first line, then the lines of the applications. A tooltip too long loses
        // lines from the end, counted on a last line by others; then it is cut with an ellipsis.
        public static string ToolTip(string head, string update, IReadOnlyList<string> lines, Func<int, string> others,
            int max = MaxToolTipLength)
        {
            string first = string.IsNullOrEmpty(update) ? head : head + Separator + update;
            int count = lines?.Count ?? 0;
            string text = Compose(first, lines, count, others);
            for (int shown = count - 1; text.Length > max && shown >= 0; shown--)
                text = Compose(first, lines, shown, others);
            return text.Length <= max ? text : text.Substring(0, max - Ellipsis.Length) + Ellipsis;
        }

        private static string Compose(string first, IReadOnlyList<string> lines, int shown, Func<int, string> others)
        {
            var parts = new List<string> { first };
            int count = lines?.Count ?? 0;
            if (count > 0)
                parts.AddRange(lines.Take(shown));
            if (shown < count)
                parts.Add(others(count - shown));
            return string.Join(LineBreak, parts);
        }
    }
}
