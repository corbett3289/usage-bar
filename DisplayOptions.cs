using System;
using System.Collections.Generic;
using System.IO;
using System.Web.Script.Serialization;

namespace UsageBar
{
    // What the taskbar meter shows. Saved in %LOCALAPPDATA%\UsageBar\display.json.
    internal sealed class DisplayOptions
    {
        private const string FileName = "display.json";

        public bool Codex = true;
        public bool Claude = true;
        public bool Agents = true;
        public bool Weekly = true;
        // Label the five-hour and weekly columns with the time left until each reset instead of "5h" and "7d".
        public bool Countdown = true;

        // Null means Auto: show the five-hour column only while a shown tool reports a five-hour window.
        public bool? FiveHour;

        public bool ShowFiveHour(bool anyFiveHourData)
        {
            return FiveHour.HasValue ? FiveHour.Value : anyFiveHourData;
        }

        public static DisplayOptions Load()
        {
            try { return Parse(LocalData.Read(FileName)); }
            catch (IOException) { return new DisplayOptions(); }
            catch (UnauthorizedAccessException) { return new DisplayOptions(); }
        }

        public void Save()
        {
            LocalData.Write(FileName, Serialize());
        }

        internal static DisplayOptions Parse(string json)
        {
            var options = new DisplayOptions();
            if (string.IsNullOrWhiteSpace(json)) return options;

            IDictionary<string, object> values;
            try { values = new JavaScriptSerializer().DeserializeObject(json) as IDictionary<string, object>; }
            catch (ArgumentException) { return options; }
            catch (InvalidOperationException) { return options; }
            if (values == null) return options;

            options.Codex = Flag(values, "codex", true);
            options.Claude = Flag(values, "claude", true);
            options.Agents = Flag(values, "agents", true);
            options.Weekly = Flag(values, "weekly", true);
            options.Countdown = Flag(values, "reset_countdown", true);
            object fiveHour;
            if (values.TryGetValue("five_hour", out fiveHour) && fiveHour is bool) options.FiveHour = (bool)fiveHour;

            // Never leave the meter empty.
            if (!options.Codex && !options.Claude) options.Codex = options.Claude = true;
            if (!options.Agents && !options.Weekly && options.FiveHour != true) options.Weekly = true;
            return options;
        }

        internal string Serialize()
        {
            var values = new Dictionary<string, object>
            {
                { "codex", Codex },
                { "claude", Claude },
                { "agents", Agents },
                { "weekly", Weekly },
                { "reset_countdown", Countdown },
                { "five_hour", FiveHour.HasValue ? (object)FiveHour.Value : null }
            };
            return new JavaScriptSerializer().Serialize(values);
        }

        private static bool Flag(IDictionary<string, object> values, string key, bool fallback)
        {
            object value;
            return values.TryGetValue(key, out value) && value is bool ? (bool)value : fallback;
        }
    }
}
