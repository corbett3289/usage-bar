using System;
using System.Collections.Generic;
using System.Globalization;
using System.Web.Script.Serialization;

namespace UsageBar
{
    internal static class ManualClaude
    {
        private const string FileName = "claude-manual.json";

        public static ClaudeResult Read()
        {
            string json = LocalData.Read(FileName);
            return json == null ? new ClaudeResult() : Parse(json);
        }

        internal static ClaudeResult Parse(string json)
        {
            try
            {
                var values = new JavaScriptSerializer().DeserializeObject(json) as IDictionary<string, object>;
                return new ClaudeResult { FiveHour = GetWindow(values, "five_hour"), SevenDay = GetWindow(values, "seven_day") };
            }
            catch (ArgumentException) { return new ClaudeResult(); }
            catch (InvalidOperationException) { return new ClaudeResult(); }
        }

        public static void Save(QuotaWindow fiveHour, QuotaWindow sevenDay)
        {
            ClaudeResult existing = Read();
            var values = new Dictionary<string, object>();
            values["five_hour"] = ToRecord(fiveHour ?? existing.FiveHour);
            values["seven_day"] = ToRecord(sevenDay ?? existing.SevenDay);
            LocalData.Write(FileName, new JavaScriptSerializer().Serialize(values));
        }

        private static object ToRecord(QuotaWindow window)
        {
            if (window == null) return null;
            return new Dictionary<string, object>
            {
                { "used_percentage", window.UsedPercent },
                { "observed_at", window.ObservedAt.ToString("O", CultureInfo.InvariantCulture) },
                { "resets_at", window.ResetsAt.HasValue ? window.ResetsAt.Value.ToString("O", CultureInfo.InvariantCulture) : null }
            };
        }

        private static QuotaWindow GetWindow(IDictionary<string, object> values, string key)
        {
            object value;
            if (values == null || !values.TryGetValue(key, out value)) return null;
            var fields = value as IDictionary<string, object>;
            if (fields == null) return null;

            object storedPercent;
            object storedObservation;
            DateTimeOffset observedAt;
            if (!fields.TryGetValue("used_percentage", out storedPercent) ||
                !(storedPercent is int || storedPercent is long || storedPercent is decimal || storedPercent is double) ||
                !fields.TryGetValue("observed_at", out storedObservation) ||
                !TryTimestamp(storedObservation, out observedAt)) return null;
            double percent = Convert.ToDouble(storedPercent, CultureInfo.InvariantCulture);
            if (!(percent >= 0 && percent <= 100)) return null;

            object storedReset;
            DateTimeOffset resetsAt;
            DateTimeOffset? reset = fields.TryGetValue("resets_at", out storedReset) && TryTimestamp(storedReset, out resetsAt)
                ? resetsAt : (DateTimeOffset?)null;
            return new QuotaWindow { UsedPercent = percent, ObservedAt = observedAt, ResetsAt = reset, Source = "Manual" };
        }

        private static bool TryTimestamp(object value, out DateTimeOffset timestamp)
        {
            return DateTimeOffset.TryParseExact(value as string, "O", CultureInfo.InvariantCulture, DateTimeStyles.None, out timestamp);
        }

        internal static bool TryPercent(string value, CultureInfo culture, out double percent)
        {
            return double.TryParse(value, NumberStyles.AllowDecimalPoint, culture, out percent) && percent >= 0 && percent <= 100;
        }
    }
}
