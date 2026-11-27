using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Text;
using System.Web.Script.Serialization;

namespace UsageBar
{
    internal sealed class AgentCounts
    {
        public bool ClaudeAvailable;
        public int ClaudeSessions;
        public int ClaudeSubagents;
        public bool CodexAvailable;
        public int Codex;

        public int Claude
        {
            get { return ClaudeSessions + ClaudeSubagents; }
        }
    }

    // Estimates how many agents are working right now from files the agents already write. It installs no hooks
    // and never runs inside Claude Code or Codex, so it cannot slow them down.
    //  - Claude Code keeps one registry file per running session in ~/.claude/sessions/<pid>.json with a
    //    "busy" or "idle" status. Busy sessions count, plus their subagent transcripts written recently.
    //  - Codex appends to ~/.codex/sessions/**/rollout-*.jsonl while a thread works. Recently written rollouts count.
    internal static class AgentActivity
    {
        internal static readonly TimeSpan SubagentWindow = TimeSpan.FromSeconds(90);
        internal static readonly TimeSpan CodexWindow = TimeSpan.FromSeconds(120);
        private const int MaxRegistryBytes = 65536;

        // Session names of background checks that should not count as working agents.
        private static readonly string[] IgnoredSessionNames = { "Usage Bar: Claude usage check" };

        public static AgentCounts Read()
        {
            string home = Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);
            return Read(Path.Combine(home, ".claude"), Path.Combine(home, ".codex", "sessions"), DateTime.UtcNow, IsLiveProcess);
        }

        internal static AgentCounts Read(string claudeRoot, string codexSessions, DateTime nowUtc, Func<int, long, bool> isLive)
        {
            var counts = new AgentCounts();
            CountClaude(claudeRoot, nowUtc, isLive, counts);
            CountCodex(codexSessions, nowUtc, counts);
            return counts;
        }

        private static void CountClaude(string claudeRoot, DateTime nowUtc, Func<int, long, bool> isLive, AgentCounts counts)
        {
            string registry = Path.Combine(claudeRoot, "sessions");
            try
            {
                if (!Directory.Exists(registry)) return;
                var serializer = new JavaScriptSerializer();
                int sessions = 0;
                int subagents = 0;
                foreach (string file in Directory.EnumerateFiles(registry, "*.json"))
                {
                    int pid;
                    if (!int.TryParse(Path.GetFileNameWithoutExtension(file), NumberStyles.None, CultureInfo.InvariantCulture, out pid)) continue;

                    IDictionary<string, object> entry = ReadObject(file, serializer);
                    if (entry == null || !string.Equals(Text(entry, "status"), "busy", StringComparison.OrdinalIgnoreCase)) continue;
                    if (Array.IndexOf(IgnoredSessionNames, Text(entry, "name")) >= 0) continue;
                    if (!isLive(pid, Number(entry, "procStart"))) continue;

                    sessions++;
                    subagents += CountSubagents(claudeRoot, Text(entry, "sessionId"), Text(entry, "cwd"), nowUtc);
                }

                counts.ClaudeSessions = sessions;
                counts.ClaudeSubagents = subagents;
                counts.ClaudeAvailable = true;
            }
            catch (IOException) { }
            catch (UnauthorizedAccessException) { }
        }

        private static int CountSubagents(string claudeRoot, string sessionId, string cwd, DateTime nowUtc)
        {
            if (string.IsNullOrEmpty(sessionId) || sessionId.IndexOfAny(Path.GetInvalidFileNameChars()) >= 0) return 0;

            string projects = Path.Combine(claudeRoot, "projects");
            string project = string.IsNullOrEmpty(cwd) ? null : Path.Combine(projects, ProjectFolder(cwd));
            string subagents = null;
            if (project != null && Directory.Exists(project))
            {
                subagents = Path.Combine(project, sessionId, "subagents");
            }
            else if (Directory.Exists(projects))
            {
                // Very long working folders get a shortened project folder name. Look for the session instead.
                foreach (string candidate in Directory.EnumerateDirectories(projects))
                {
                    string path = Path.Combine(candidate, sessionId, "subagents");
                    if (Directory.Exists(path))
                    {
                        subagents = path;
                        break;
                    }
                }
            }
            if (subagents == null || !Directory.Exists(subagents)) return 0;

            int count = 0;
            foreach (FileInfo transcript in new DirectoryInfo(subagents).EnumerateFiles("*.jsonl"))
            {
                if (nowUtc - transcript.LastWriteTimeUtc <= SubagentWindow) count++;
            }
            return count;
        }

        // Claude Code names a project folder after its working folder, with every other character replaced by '-'.
        internal static string ProjectFolder(string cwd)
        {
            var name = new StringBuilder(cwd.Length);
            foreach (char c in cwd)
            {
                name.Append((c >= 'A' && c <= 'Z') || (c >= 'a' && c <= 'z') || (c >= '0' && c <= '9') ? c : '-');
            }
            return name.ToString();
        }

        private static void CountCodex(string codexSessions, DateTime nowUtc, AgentCounts counts)
        {
            try
            {
                if (!Directory.Exists(codexSessions)) return;
                int working = 0;
                foreach (FileInfo rollout in new DirectoryInfo(codexSessions).EnumerateFiles("rollout-*.jsonl", SearchOption.AllDirectories))
                {
                    if (nowUtc - rollout.LastWriteTimeUtc <= CodexWindow) working++;
                }
                counts.Codex = working;
                counts.CodexAvailable = true;
            }
            catch (IOException) { }
            catch (UnauthorizedAccessException) { }
        }

        // The registry stores the process creation time as a FILETIME, which guards against a reused process ID.
        private static bool IsLiveProcess(int pid, long procStart)
        {
            try
            {
                using (Process process = Process.GetProcessById(pid))
                {
                    if (process.HasExited) return false;
                    if (procStart <= 0) return true;
                    long started = process.StartTime.ToUniversalTime().ToFileTimeUtc();
                    return Math.Abs(started - procStart) < 2 * TimeSpan.TicksPerSecond;
                }
            }
            catch (ArgumentException) { return false; }
            catch (InvalidOperationException) { return false; }
            catch (Win32Exception) { return true; }
        }

        private static IDictionary<string, object> ReadObject(string path, JavaScriptSerializer serializer)
        {
            try
            {
                using (var file = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete))
                using (var reader = new StreamReader(file, Encoding.UTF8))
                {
                    if (file.Length > MaxRegistryBytes) return null;
                    return serializer.DeserializeObject(reader.ReadToEnd()) as IDictionary<string, object>;
                }
            }
            catch (IOException) { return null; }
            catch (UnauthorizedAccessException) { return null; }
            catch (ArgumentException) { return null; }
            catch (InvalidOperationException) { return null; }
        }

        private static string Text(IDictionary<string, object> values, string key)
        {
            object value;
            return values.TryGetValue(key, out value) ? value as string : null;
        }

        private static long Number(IDictionary<string, object> values, string key)
        {
            object value;
            if (!values.TryGetValue(key, out value) || value == null) return 0;
            if (value is int || value is long) return Convert.ToInt64(value, CultureInfo.InvariantCulture);
            long parsed;
            return value is string && long.TryParse((string)value, NumberStyles.None, CultureInfo.InvariantCulture, out parsed) ? parsed : 0;
        }
    }
}
