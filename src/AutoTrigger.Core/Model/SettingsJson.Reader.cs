using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using AutoTrigger.Core.Json;

namespace AutoTrigger.Core.Model
{
    public static partial class SettingsJson
    {
        // Reads the values of settings.json. A value that is there but cannot be used is replaced, and the
        // replacement is noted in Errors with its place in the file: the setting asked for is not applied.
        // A missing value (or null) is not an error, since older versions did not write every key.
        private sealed class Reader
        {
            private const int ShownLength = 60;

            public Reader(List<string> errors) => Errors = errors ?? new List<string>();

            public List<string> Errors { get; }

            public static string Place(string at, string key) => at.Length == 0 ? key : at + "." + key;

            public void Error(string place, JsonValue value, string problem) =>
                Errors.Add($"settings.json: {place} {Shown(value)} {problem}");

            public string Text(JsonValue obj, string at, string key, string fallback)
            {
                JsonValue value = Present(obj, key);
                if (value == null)
                    return fallback;
                if (value.Kind == JsonKind.String)
                    return value.AsString();
                Error(Place(at, key), value, $"is not a text; {JsonValue.FromString(fallback).ToJson(false)} is used.");
                return fallback;
            }

            public bool Flag(JsonValue obj, string at, string key, bool fallback)
            {
                JsonValue value = Present(obj, key);
                if (value == null)
                    return fallback;
                if (value.Kind == JsonKind.Bool)
                    return value.AsBool().Value;
                Error(Place(at, key), value, $"is not true or false; {(fallback ? "true" : "false")} is used.");
                return fallback;
            }

            // A number may also be written as text. One out of range takes its nearest limit, or the fallback
            // when a limit would mean something else (a key code, for example).
            public double Number(JsonValue obj, string at, string key, double fallback, double min, double max, bool nearest = true)
            {
                JsonValue value = Present(obj, key);
                if (value == null)
                    return fallback;
                double number = ParseNumber(value);
                if (double.IsNaN(number))
                {
                    Error(Place(at, key), value, $"is not a number; {Invariant(fallback)} is used.");
                    return fallback;
                }
                if (number >= min && number <= max)
                    return number;
                double kept = nearest ? Math.Max(min, Math.Min(max, number)) : fallback;
                Errors.Add($"settings.json: {Place(at, key)} {Invariant(number)} is outside {Invariant(min)} to {Invariant(max)}; {Invariant(kept)} is used.");
                return kept;
            }

            // One of a few words, in any case; returned as spelled in allowed. An empty text is the fallback
            // when the fallback is empty, as for a color left unchanged.
            public string Choice(JsonValue obj, string at, string key, string fallback, params string[] allowed)
            {
                JsonValue value = Present(obj, key);
                if (value == null)
                    return fallback;
                if (value.Kind == JsonKind.String)
                {
                    string text = value.AsString().Trim();
                    if (text.Length == 0 && fallback.Length == 0)
                        return fallback;
                    string match = allowed.FirstOrDefault(a => string.Equals(a, text, StringComparison.OrdinalIgnoreCase));
                    if (match != null)
                        return match;
                }
                string used = fallback.Length == 0 ? "\"\"" : fallback;
                Error(Place(at, key), value, $"is not {Either(allowed)}; {used} is used.");
                return fallback;
            }

            // The id of the object itself: a new one when it is missing or cannot be read.
            public Guid OwnId(JsonValue obj, string at, string key)
            {
                JsonValue value = Present(obj, key);
                Guid id = Guid.Empty;
                if (value != null && !TryId(value, out id))
                    Error(Place(at, key), value, "is not an id; a new id is used.");
                return id == Guid.Empty ? Guid.NewGuid() : id;
            }

            // An id that points to something else; none (Guid.Empty) when missing, empty or unreadable.
            public Guid Reference(JsonValue obj, string at, string key)
            {
                JsonValue value = Present(obj, key);
                if (value == null)
                    return Guid.Empty;
                if (TryId(value, out Guid id))
                    return id;
                Error(Place(at, key), value, "is not an id; none is used.");
                return Guid.Empty;
            }

            public JsonValue Object(JsonValue obj, string at, string key)
            {
                JsonValue value = Present(obj, key);
                if (value == null || value.Kind == JsonKind.Object)
                    return value;
                Error(Place(at, key), value, "is not an object; it is ignored.");
                return null;
            }

            public IEnumerable<(JsonValue Item, string At)> Items(JsonValue obj, string at, string key)
            {
                JsonValue value = Present(obj, key);
                if (value == null)
                    yield break;
                string place = Place(at, key);
                if (value.Kind != JsonKind.Array)
                {
                    Error(place, value, "is not a list; it is ignored.");
                    yield break;
                }
                int index = 0;
                foreach (JsonValue item in value.Items)
                    yield return (item, place + "[" + (index++).ToString(CultureInfo.InvariantCulture) + "]");
            }

            public IEnumerable<(JsonValue Item, string At)> Objects(JsonValue obj, string at, string key)
            {
                foreach ((JsonValue item, string place) in Items(obj, at, key))
                {
                    if (item.Kind == JsonKind.Object)
                        yield return (item, place);
                    else
                        Error(place, item, "is not an object; it is ignored.");
                }
            }

            public static double ParseNumber(JsonValue value)
            {
                if (value.Kind == JsonKind.Number)
                    return value.AsNumber().Value;
                if (value.Kind == JsonKind.String
                    && double.TryParse(value.AsString(), NumberStyles.Float, CultureInfo.InvariantCulture, out double number))
                    return number;
                return double.NaN;
            }

            private static JsonValue Present(JsonValue obj, string key)
            {
                JsonValue value = obj[key];
                return value == null || value.Kind == JsonKind.Null ? null : value;
            }

            // An empty text stands for no id, like null.
            private static bool TryId(JsonValue value, out Guid id)
            {
                id = Guid.Empty;
                if (value.Kind != JsonKind.String)
                    return false;
                string text = value.AsString();
                return text.Length == 0 || Guid.TryParse(text, out id);
            }

            private static string Either(string[] allowed) =>
                allowed.Length == 1 ? allowed[0] : string.Join(", ", allowed, 0, allowed.Length - 1) + " or " + allowed[allowed.Length - 1];

            // The value as written, cut short so that a long list does not flood the log.
            private static string Shown(JsonValue value)
            {
                string text = value == null ? "(none)" : value.ToJson(false);
                return text.Length <= ShownLength ? text : text.Substring(0, ShownLength - 3) + "...";
            }
        }

        private static string Invariant(double number) => number.ToString(CultureInfo.InvariantCulture);
    }
}
