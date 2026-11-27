using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Threading;
using System.Web.Script.Serialization;

namespace UsageBar
{
    internal sealed class ClaudeResult
    {
        public QuotaWindow FiveHour;
        public QuotaWindow SevenDay;
    }

    internal static class ClaudeStatusline
    {
        private const string CacheFileName = "claude-statusline.json";
        private const string SourceName = "Claude Code";
        private static readonly DateTimeOffset UnixEpoch = new DateTimeOffset(1970, 1, 1, 0, 0, 0, TimeSpan.Zero);

        public static int Main(string[] args)
        {
            try
            {
                var sample = ParsePayload(Console.In.ReadToEnd(), DateTimeOffset.UtcNow);
                if (sample.FiveHour == null && sample.SevenDay == null)
                {
                    Console.WriteLine("Claude usage unavailable");
                    return 0;
                }

                Save(sample);
                Console.WriteLine(FormatStatus(sample));
                return 0;
            }
            catch (IOException)
            {
                Console.Error.WriteLine("Could not update the Claude usage cache.");
                return 1;
            }
            catch (UnauthorizedAccessException)
            {
                Console.Error.WriteLine("Could not access the Claude usage cache.");
                return 1;
            }
        }

        public static ClaudeResult Read()
        {
            try
            {
                return ReadCache();
            }
            catch (IOException)
            {
                return new ClaudeResult();
            }
            catch (UnauthorizedAccessException)
            {
                return new ClaudeResult();
            }
        }

        internal static ClaudeResult ParsePayload(string json, DateTimeOffset observedAt)
        {
            var limits = ObjectAt(ParseObject(json), "rate_limits");
            return new ClaudeResult
            {
                FiveHour = ParseWindow(ObjectAt(limits, "five_hour"), observedAt),
                SevenDay = ParseWindow(ObjectAt(limits, "seven_day"), observedAt)
            };
        }

        private static ClaudeResult ReadCache()
        {
            var cache = ParseObject(LocalData.Read(CacheFileName));
            return new ClaudeResult
            {
                FiveHour = ParseCachedWindow(ObjectAt(cache, "five_hour")),
                SevenDay = ParseCachedWindow(ObjectAt(cache, "seven_day"))
            };
        }

        private static void Save(ClaudeResult sample)
        {
            using (var mutex = new Mutex(false, @"Local\UsageBar.ClaudeStatusline"))
            {
                bool acquired;
                try
                {
                    acquired = mutex.WaitOne(TimeSpan.FromSeconds(2));
                }
                catch (AbandonedMutexException)
                {
                    acquired = true;
                }

                if (!acquired)
                    throw new IOException("Timed out waiting for the Claude usage cache.");

                try
                {
                    var cached = ReadCache();
                    var fiveHour = Merge(cached.FiveHour, sample.FiveHour);
                    var sevenDay = Merge(cached.SevenDay, sample.SevenDay);
                    if (fiveHour == cached.FiveHour && sevenDay == cached.SevenDay)
                        return;

                    var next = new Dictionary<string, object>();
                    if (fiveHour != null)
                        next.Add("five_hour", SerializeWindow(fiveHour));
                    if (sevenDay != null)
                        next.Add("seven_day", SerializeWindow(sevenDay));

                    LocalData.Write(CacheFileName, new JavaScriptSerializer().Serialize(next));
                }
                finally
                {
                    mutex.ReleaseMutex();
                }
            }
        }

        private static QuotaWindow Merge(QuotaWindow cached, QuotaWindow sample)
        {
            if (sample == null)
                return cached;

            // The statusline can rerun without a new server sample. Keep the original observation time.
            if (cached != null && (sample.ObservedAt < cached.ObservedAt ||
                (sample.UsedPercent == cached.UsedPercent && sample.ResetsAt == cached.ResetsAt)))
            {
                return cached;
            }

            return sample;
        }

        private static Dictionary<string, object> SerializeWindow(QuotaWindow window)
        {
            var result = new Dictionary<string, object>
            {
                { "used_percentage", window.UsedPercent },
                { "observed_at", window.ObservedAt.ToUniversalTime().ToString("o", CultureInfo.InvariantCulture) }
            };
            if (window.ResetsAt.HasValue)
                result.Add("resets_at", (long)(window.ResetsAt.Value - UnixEpoch).TotalSeconds);

            return result;
        }

        private static QuotaWindow ParseCachedWindow(Dictionary<string, object> window)
        {
            object raw;
            DateTimeOffset observedAt;
            if (window == null || !window.TryGetValue("observed_at", out raw) ||
                !DateTimeOffset.TryParseExact(raw as string, "o", CultureInfo.InvariantCulture,
                    DateTimeStyles.None, out observedAt))
            {
                return null;
            }

            return ParseWindow(window, observedAt);
        }

        private static QuotaWindow ParseWindow(Dictionary<string, object> window, DateTimeOffset observedAt)
        {
            double used;
            if (!TryNumber(window, "used_percentage", out used) || used < 0 || used > 100)
                return null;

            double reset;
            DateTimeOffset? resetsAt = null;
            if (TryNumber(window, "resets_at", out reset) && reset > 0 && reset <= 253402300799 &&
                reset == Math.Truncate(reset))
            {
                resetsAt = UnixEpoch.AddSeconds(reset);
            }

            return new QuotaWindow
            {
                UsedPercent = used,
                ObservedAt = observedAt,
                ResetsAt = resetsAt,
                Source = SourceName
            };
        }

        private static bool TryNumber(Dictionary<string, object> data, string key, out double number)
        {
            number = 0;
            object value;
            if (data == null || !data.TryGetValue(key, out value) ||
                !(value is int || value is long || value is decimal || value is double))
            {
                return false;
            }

            number = Convert.ToDouble(value, CultureInfo.InvariantCulture);
            return !double.IsNaN(number) && !double.IsInfinity(number);
        }

        private static Dictionary<string, object> ParseObject(string json)
        {
            if (string.IsNullOrWhiteSpace(json))
                return null;

            try
            {
                return new JavaScriptSerializer().DeserializeObject(json) as Dictionary<string, object>;
            }
            catch (ArgumentException)
            {
                return null;
            }
            catch (InvalidOperationException)
            {
                return null;
            }
        }

        private static Dictionary<string, object> ObjectAt(Dictionary<string, object> data, string key)
        {
            object value;
            return data != null && data.TryGetValue(key, out value) ? value as Dictionary<string, object> : null;
        }

        private static string FormatStatus(ClaudeResult sample)
        {
            var windows = new List<string>();
            if (sample.FiveHour != null)
                windows.Add(FormatWindow("5h", sample.FiveHour));
            if (sample.SevenDay != null)
                windows.Add(FormatWindow("7d", sample.SevenDay));

            return "Claude " + string.Join(" | ", windows);
        }

        private static string FormatWindow(string name, QuotaWindow window)
        {
            return string.Format(CultureInfo.InvariantCulture, "{0} {1:0.#}% left", name, 100 - window.UsedPercent);
        }
    }
}
