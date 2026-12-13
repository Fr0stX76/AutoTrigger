using AutoTrigger.Core.Displays;
using AutoTrigger.Core.Json;

namespace AutoTrigger.Core.Model
{
    public static partial class SettingsJson
    {
        // What a display offered when last seen; AutoTrigger measures it again when the display is there.
        private static DisplayCapabilities ReadCapabilities(JsonValue known, string at, Reader read)
        {
            if (known == null)
                return null;
            var caps = new DisplayCapabilities
            {
                HdrSupported = read.Flag(known, at, "hdr", false),
                Nvidia = read.Flag(known, at, "nvidia", false),
            };
            foreach ((JsonValue item, string place) in read.Items(known, at, "desktopSizes"))
            {
                PixelSize size = ReadSize(item);
                if (!size.IsSet)
                    read.Error(place, item, "is not a size; it is ignored.");
                else if (!caps.DesktopSizes.Contains(size))
                    caps.DesktopSizes.Add(size);
            }
            JsonValue signal = known["signal"];
            caps.Signal = ReadSize(signal);
            if (!caps.Signal.IsSet && signal != null && signal.Kind != JsonKind.Null)
                read.Error(Reader.Place(at, "signal"), signal, "is not a size; it is ignored.");
            foreach ((JsonValue rate, string place) in read.Items(known, at, "refreshRates"))
            {
                if (rate.Kind == JsonKind.Array && rate.Count == 2 && rate[0].AsNumber() > 0 && rate[1].AsNumber() > 0)
                    caps.RefreshRates.Add(new RefreshRate((uint)rate[0].AsNumber().Value, (uint)rate[1].AsNumber().Value));
                else
                    read.Error(place, rate, "is not a refresh rate; it is ignored.");
            }
            foreach ((JsonValue color, string place) in read.Items(known, at, "colors"))
            {
                if (color.Kind == JsonKind.Array && color.Count == 3 && color[0].AsNumber() > 0
                    && color[1].Kind == JsonKind.String && color[2].Kind == JsonKind.String)
                    caps.Colors.Add(new ColorSetting((int)color[0].AsNumber().Value, color[1].AsString(), color[2].AsString()));
                else
                    read.Error(place, color, "is not a color setting; it is ignored.");
            }
            return caps;
        }

        private static PixelSize ReadSize(JsonValue pair)
        {
            if (pair == null || pair.Kind != JsonKind.Array || pair.Count != 2)
                return default;
            double width = pair[0].AsNumber() ?? 0;
            double height = pair[1].AsNumber() ?? 0;
            return width > 0 && height > 0 ? new PixelSize((int)width, (int)height) : default;
        }

        private static JsonValue WriteCapabilities(DisplayCapabilities caps)
        {
            if (caps == null)
                return JsonValue.Null;
            var sizes = JsonValue.NewArray();
            foreach (PixelSize size in caps.DesktopSizes)
                sizes.Add(WriteSize(size));
            var rates = JsonValue.NewArray();
            foreach (RefreshRate rate in caps.RefreshRates)
            {
                rates.Add(JsonValue.NewArray()
                    .Add(JsonValue.FromNumber((long)rate.Numerator))
                    .Add(JsonValue.FromNumber((long)rate.Denominator)));
            }
            var colors = JsonValue.NewArray();
            foreach (ColorSetting color in caps.Colors)
            {
                colors.Add(JsonValue.NewArray()
                    .Add(JsonValue.FromNumber((long)color.Bpc))
                    .Add(JsonValue.FromString(color.Format))
                    .Add(JsonValue.FromString(color.Range)));
            }
            return JsonValue.NewObject()
                .Set("desktopSizes", sizes)
                .Set("signal", caps.Signal.IsSet ? WriteSize(caps.Signal) : JsonValue.Null)
                .Set("refreshRates", rates)
                .Set("hdr", caps.HdrSupported)
                .Set("nvidia", caps.Nvidia)
                .Set("colors", colors);
        }

        public static bool SameCapabilities(DisplayCapabilities stored, DisplayCapabilities live)
        {
            string saved = WriteCapabilities(stored).ToJson(false);
            string reloaded = WriteCapabilities(ReadCapabilities(WriteCapabilities(live), string.Empty, new Reader(null))).ToJson(false);
            return saved == reloaded;
        }

        private static JsonValue WriteSize(PixelSize size) =>
            JsonValue.NewArray().Add(JsonValue.FromNumber((long)size.Width)).Add(JsonValue.FromNumber((long)size.Height));
    }
}
