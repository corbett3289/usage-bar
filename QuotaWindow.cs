using System;
using System.Globalization;
using System.IO;
using System.Text;

namespace UsageBar
{
    internal sealed class QuotaWindow
    {
        public double UsedPercent;
        public DateTimeOffset ObservedAt;
        public DateTimeOffset? ResetsAt;
        public string Source;

        public static QuotaWindow Latest(QuotaWindow first, QuotaWindow second)
        {
            if (first == null) return second;
            if (second == null) return first;
            return first.ObservedAt > second.ObservedAt ? first : second;
        }

        public static QuotaWindow Latest(QuotaWindow first, QuotaWindow second, QuotaWindow third)
        {
            return Latest(Latest(first, second), third);
        }

        public bool HasReset(DateTimeOffset now)
        {
            return ResetsAt.HasValue && ResetsAt.Value <= now;
        }

        public string Remaining(DateTimeOffset now, bool stale)
        {
            if (HasReset(now)) return "\u2014";
            var percent = (int)Math.Round(100 - UsedPercent, MidpointRounding.AwayFromZero);
            return (stale ? "~" : "") + percent.ToString(CultureInfo.InvariantCulture) + "%";
        }
    }

    internal static class LocalData
    {
        public static string DirectoryPath
        {
            get { return Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "UsageBar"); }
        }

        public static string Read(string fileName)
        {
            try
            {
                using (var file = new FileStream(Path.Combine(DirectoryPath, fileName), FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete))
                using (var reader = new StreamReader(file, Encoding.UTF8))
                {
                    return file.Length <= 65536 ? reader.ReadToEnd() : null;
                }
            }
            catch (FileNotFoundException) { return null; }
            catch (DirectoryNotFoundException) { return null; }
        }

        public static void Write(string fileName, string json)
        {
            Directory.CreateDirectory(DirectoryPath);
            string destination = Path.Combine(DirectoryPath, fileName);
            string stagingPath = destination + "." + Guid.NewGuid().ToString("N") + ".tmp";
            try
            {
                File.WriteAllText(stagingPath, json, new UTF8Encoding(false));
                if (File.Exists(destination)) File.Replace(stagingPath, destination, null);
                else File.Move(stagingPath, destination);
            }
            finally
            {
                if (File.Exists(stagingPath)) File.Delete(stagingPath);
            }
        }
    }
}
