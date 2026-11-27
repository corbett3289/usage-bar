using System;
using System.Collections;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Web.Script.Serialization;

namespace UsageBar
{
    internal sealed class DesktopUsage
    {
        public QuotaWindow FiveHour;
        public QuotaWindow SevenDay;
        public string Plan;
        public readonly List<KeyValuePair<string, QuotaWindow>> Models = new List<KeyValuePair<string, QuotaWindow>>();
    }

    // Reads the plan usage card that Claude Desktop reports to its Code sessions. A scheduled Desktop task copies
    // that card into claude-desktop.json. The file's write time is the observation time.
    internal static class ClaudeDesktop
    {
        internal const string FileName = "claude-desktop.json";
        internal const string SourceName = "Claude Desktop";

        public static DesktopUsage Read()
        {
            string json = LocalData.Read(FileName);
            if (json == null) return new DesktopUsage();
            DateTime written = File.GetLastWriteTimeUtc(Path.Combine(LocalData.DirectoryPath, FileName));
            return Parse(json, new DateTimeOffset(written, TimeSpan.Zero));
        }

        internal static DesktopUsage Parse(string json, DateTimeOffset observedAt)
        {
            var usage = new DesktopUsage();
            IDictionary<string, object> plan = DecodeObject(json);
            if (plan == null || !string.Equals(plan.ContainsKey("status") ? plan["status"] as string : null, "ok", StringComparison.OrdinalIgnoreCase))
                return usage;

            object value;
            usage.Plan = plan.TryGetValue("plan", out value) ? value as string : null;
            var windows = plan.TryGetValue("windows", out value) ? value as IEnumerable : null;
            if (windows == null || windows is string) return usage;

            foreach (object item in windows)
            {
                var window = item as IDictionary<string, object>;
                string label = window != null && window.TryGetValue("label", out value) ? value as string : null;
                double used;
                if (string.IsNullOrWhiteSpace(label) || !TryPercent(window, out used)) continue;

                var quota = new QuotaWindow { UsedPercent = used, ObservedAt = observedAt, ResetsAt = ReadReset(window), Source = SourceName };
                string key = label.Trim().ToLowerInvariant();
                if (key.Contains("all models") || key == "weekly")
                {
                    if (usage.SevenDay == null) usage.SevenDay = quota;
                }
                else if (key.Contains("hour") || key.Contains("session"))
                {
                    if (usage.FiveHour == null) usage.FiveHour = quota;
                }
                else
                {
                    usage.Models.Add(new KeyValuePair<string, QuotaWindow>(ModelName(label), quota));
                }
            }
            return usage;
        }

        // "Weekly · Fable" becomes "Fable weekly".
        private static string ModelName(string label)
        {
            int dot = label.IndexOf('·');
            if (dot < 0) return label.Trim();
            string period = label.Substring(0, dot).Trim();
            string model = label.Substring(dot + 1).Trim();
            if (model.Length == 0) return label.Trim();
            return period.Length == 0 ? model : model + " " + period.ToLowerInvariant();
        }

        private static bool TryPercent(IDictionary<string, object> window, out double used)
        {
            used = 0;
            object value;
            if (!window.TryGetValue("percentUsed", out value) ||
                !(value is int || value is long || value is decimal || value is double))
                return false;
            used = Convert.ToDouble(value, CultureInfo.InvariantCulture);
            return used >= 0 && used <= 100;
        }

        private static DateTimeOffset? ReadReset(IDictionary<string, object> window)
        {
            object value;
            DateTimeOffset reset;
            if (window.TryGetValue("resetsAt", out value) && value is string &&
                DateTimeOffset.TryParse((string)value, CultureInfo.InvariantCulture,
                    DateTimeStyles.AssumeUniversal | DateTimeStyles.AdjustToUniversal, out reset))
            {
                return reset;
            }
            return null;
        }

        // The file is written by a Claude session, so tolerate a byte order mark or Markdown fences around the object.
        private static IDictionary<string, object> DecodeObject(string json)
        {
            if (string.IsNullOrWhiteSpace(json)) return null;
            int first = json.IndexOf('{');
            int last = json.LastIndexOf('}');
            if (first < 0 || last <= first) return null;
            try { return new JavaScriptSerializer().DeserializeObject(json.Substring(first, last - first + 1)) as IDictionary<string, object>; }
            catch (ArgumentException) { return null; }
            catch (InvalidOperationException) { return null; }
        }
    }
}
