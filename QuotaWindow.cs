using System;
using System.Collections.Generic;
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

        // Time left until the reset: whole days from two days out, then hours, then minutes.
        // Null when no reset time is known or it has already passed.
        public string ResetCountdown(DateTimeOffset now)
        {
            if (!ResetsAt.HasValue || HasReset(now)) return null;
            TimeSpan left = ResetsAt.Value - now;
            if (left.TotalHours >= 48) return ((int)left.TotalDays).ToString(CultureInfo.InvariantCulture) + "d";
            if (left.TotalHours >= 1) return ((int)left.TotalHours).ToString(CultureInfo.InvariantCulture) + "h";
            return Math.Max(1, (int)left.TotalMinutes).ToString(CultureInfo.InvariantCulture) + "m";
        }
    }

    internal static class LocalData
    {
        public static string DirectoryPath
        {
            get { return Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "UsageBar"); }
        }

        // Claude Desktop is a packaged app. When its Code sessions or scheduled tasks write under AppData, Windows
        // redirects the file into the package's private folder, and apps started outside Claude can't see it at the
        // usual path. Reads check those copies too and use the newest. Writes always go to the usual folder.
        internal static List<string> SearchDirectories()
        {
            var directories = new List<string> { DirectoryPath };
            try
            {
                string packages = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "Packages");
                foreach (string package in Directory.GetDirectories(packages, "Claude_*"))
                    directories.Add(Path.Combine(package, "LocalCache", "Local", "UsageBar"));
            }
            catch (IOException) { }
            catch (UnauthorizedAccessException) { }
            return directories;
        }

        public static string Read(string fileName)
        {
            DateTime writtenUtc;
            return Read(fileName, out writtenUtc);
        }

        public static string Read(string fileName, out DateTime writtenUtc)
        {
            return ReadNewest(SearchDirectories(), fileName, out writtenUtc);
        }

        internal static string ReadNewest(IEnumerable<string> directories, string fileName, out DateTime writtenUtc)
        {
            writtenUtc = DateTime.MinValue;
            string newest = null;
            foreach (string directory in directories)
            {
                var info = new FileInfo(Path.Combine(directory, fileName));
                if (!info.Exists || (newest != null && info.LastWriteTimeUtc <= writtenUtc)) continue;
                newest = info.FullName;
                writtenUtc = info.LastWriteTimeUtc;
            }
            if (newest == null) return null;
            try
            {
                using (var file = new FileStream(newest, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete))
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
