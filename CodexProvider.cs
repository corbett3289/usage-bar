using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.Diagnostics;
using System.IO;
using System.Text;
using System.Threading.Tasks;
using System.Web.Script.Serialization;

namespace UsageBar
{
    internal sealed class CodexResult
    {
        public QuotaWindow FiveHour;
        public QuotaWindow SevenDay;
        public string Status;
    }

    internal static class CodexProvider
    {
        private const int RequestTimeoutMillis = 12000;
        private const string Unavailable = "Codex usage unavailable";
        private static readonly DateTimeOffset UnixEpoch = new DateTimeOffset(1970, 1, 1, 0, 0, 0, TimeSpan.Zero);
        private static volatile string desktopExecutable;

        public static CodexResult Read()
        {
            try
            {
                string executable = FindExecutable();
                if (executable == null)
                {
                    return new CodexResult { Status = "Codex CLI not found" };
                }

                using (Process process = StartHidden(executable, "app-server --listen stdio://"))
                {
                    try
                    {
                        Stopwatch elapsed = Stopwatch.StartNew();
                        process.StandardInput.WriteLine("{\"id\":0,\"method\":\"initialize\",\"params\":{\"clientInfo\":{\"name\":\"usage_bar\",\"title\":\"Usage Bar\",\"version\":\"0.1.0\"}}}");
                        IDictionary<string, object> initialization = ReadResponse(process, 0, elapsed);
                        if (ReadObject(initialization, "result") == null)
                        {
                            return new CodexResult { Status = Unavailable };
                        }

                        process.StandardInput.WriteLine("{\"method\":\"initialized\",\"params\":{}}");
                        process.StandardInput.WriteLine("{\"id\":1,\"method\":\"account/rateLimits/read\",\"params\":{\"excludeResetCreditDetails\":true}}");
                        IDictionary<string, object> response = ReadResponse(process, 1, elapsed);
                        IDictionary<string, object> error = ReadObject(response, "error");
                        double? errorCode = ReadNumber(error, "code");
                        if (!IsAuthenticationError(error) && (errorCode == -32600 || errorCode == -32602))
                        {
                            // Older app servers accept this request without parameters.
                            process.StandardInput.WriteLine("{\"id\":2,\"method\":\"account/rateLimits/read\"}");
                            response = ReadResponse(process, 2, elapsed);
                        }

                        return ParseRateLimits(response, DateTimeOffset.UtcNow);
                    }
                    finally
                    {
                        StopChild(process);
                    }
                }
            }
            catch (TimeoutException)
            {
                return new CodexResult { Status = "Codex usage request timed out" };
            }
            catch (Win32Exception)
            {
                return new CodexResult { Status = "Could not start the Codex CLI" };
            }
            catch (IOException)
            {
                return new CodexResult { Status = Unavailable };
            }
            catch (AggregateException)
            {
                return new CodexResult { Status = Unavailable };
            }
            catch (InvalidOperationException)
            {
                return new CodexResult { Status = Unavailable };
            }
        }

        private static CodexResult ParseRateLimits(IDictionary<string, object> response, DateTimeOffset observedAt)
        {
            IDictionary<string, object> error = ReadObject(response, "error");
            if (error != null)
            {
                return new CodexResult { Status = IsAuthenticationError(error) ? "Sign in to Codex" : Unavailable };
            }

            IDictionary<string, object> result = ReadObject(response, "result");
            IDictionary<string, object> core = ReadObject(ReadObject(result, "rateLimitsByLimitId"), "codex");
            if (core == null)
            {
                IDictionary<string, object> legacy = ReadObject(result, "rateLimits");
                object limitId = ReadValue(legacy, "limitId");
                if (limitId == null || string.Equals(limitId as string, "codex", StringComparison.OrdinalIgnoreCase))
                {
                    core = legacy;
                }
            }
            if (core == null)
            {
                return new CodexResult { Status = Unavailable };
            }

            var usage = new CodexResult();
            foreach (string name in new[] { "primary", "secondary" })
            {
                IDictionary<string, object> window = ReadObject(core, name);
                double? duration = ReadNumber(window, "windowDurationMins");
                double? usedPercent = ReadNumber(window, "usedPercent");
                if (!usedPercent.HasValue || (duration != 300 && duration != 10080))
                {
                    continue;
                }

                var quota = new QuotaWindow
                {
                    UsedPercent = Math.Max(0, Math.Min(100, usedPercent.Value)),
                    ObservedAt = observedAt,
                    ResetsAt = ReadResetTime(window),
                    Source = "Codex"
                };
                if (duration == 300 && usage.FiveHour == null)
                {
                    usage.FiveHour = quota;
                }
                if (duration == 10080 && usage.SevenDay == null)
                {
                    usage.SevenDay = quota;
                }
            }

            return usage;
        }

        private static DateTimeOffset? ReadResetTime(IDictionary<string, object> window)
        {
            double? seconds = ReadNumber(window, "resetsAt");
            if (!seconds.HasValue || seconds <= 0 || seconds > 253402300799d || seconds != Math.Truncate(seconds.Value))
            {
                return null;
            }
            return UnixEpoch.AddSeconds(seconds.Value);
        }

        private static IDictionary<string, object> ReadResponse(Process process, int id, Stopwatch elapsed)
        {
            var serializer = new JavaScriptSerializer();
            while (elapsed.ElapsedMilliseconds < RequestTimeoutMillis)
            {
                Task<string> nextLine = process.StandardOutput.ReadLineAsync();
                int remaining = RequestTimeoutMillis - (int)elapsed.ElapsedMilliseconds;
                if (remaining <= 0 || !nextLine.Wait(remaining))
                {
                    break;
                }
                string line = nextLine.Result;
                if (line == null)
                {
                    throw new EndOfStreamException();
                }

                IDictionary<string, object> message = DecodeObject(line, serializer);
                if (ReadNumber(message, "id") == id)
                {
                    return message;
                }
            }
            throw new TimeoutException();
        }

        private static IDictionary<string, object> DecodeObject(string json, JavaScriptSerializer serializer)
        {
            if (string.IsNullOrWhiteSpace(json))
            {
                return null;
            }
            try
            {
                return serializer.DeserializeObject(json) as IDictionary<string, object>;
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

        private static bool IsAuthenticationError(IDictionary<string, object> error)
        {
            string message = ReadValue(error, "message") as string;
            return message != null && (message.IndexOf("authentication required", StringComparison.OrdinalIgnoreCase) >= 0
                || message.IndexOf("unauthorized", StringComparison.OrdinalIgnoreCase) >= 0);
        }

        private static IDictionary<string, object> ReadObject(IDictionary<string, object> values, string name)
        {
            return ReadValue(values, name) as IDictionary<string, object>;
        }

        private static object ReadValue(IDictionary<string, object> values, string name)
        {
            object value;
            return values != null && values.TryGetValue(name, out value) ? value : null;
        }

        private static double? ReadNumber(IDictionary<string, object> values, string name)
        {
            object value = ReadValue(values, name);
            if (!(value is int || value is long || value is decimal || value is double))
            {
                return null;
            }
            double number = Convert.ToDouble(value);
            return double.IsNaN(number) || double.IsInfinity(number) ? (double?)null : number;
        }

        private static string FindExecutable()
        {
            string searchPath = Environment.GetEnvironmentVariable("PATH") ?? string.Empty;
            foreach (string entry in searchPath.Split(Path.PathSeparator))
            {
                string directory = entry.Trim().Trim('"');
                if (directory.Length > 0 && Path.IsPathRooted(directory))
                {
                    string candidate = Path.Combine(directory, "codex.exe");
                    if (File.Exists(candidate))
                    {
                        return candidate;
                    }
                }
            }

            if (File.Exists(desktopExecutable))
            {
                return desktopExecutable;
            }

            string powershell = Path.Combine(Environment.SystemDirectory, @"WindowsPowerShell\v1.0\powershell.exe");
            using (Process process = StartHidden(powershell, "-NoProfile -NonInteractive -Command \"Get-AppxPackage -Name OpenAI.Codex | Select-Object -First 1 -ExpandProperty InstallLocation\""))
            {
                try
                {
                    Task<string> output = process.StandardOutput.ReadToEndAsync();
                    if (output.Wait(4000))
                    {
                        string installLocation = output.Result.Trim();
                        if (installLocation.Length > 0 && Path.IsPathRooted(installLocation))
                        {
                            string candidate = Path.Combine(installLocation, @"app\resources\codex.exe");
                            if (File.Exists(candidate))
                            {
                                desktopExecutable = candidate;
                                return candidate;
                            }
                        }
                    }
                }
                finally
                {
                    StopChild(process);
                }
            }
            return null;
        }

        private static Process StartHidden(string executable, string arguments)
        {
            var process = new Process
            {
                StartInfo = new ProcessStartInfo(executable, arguments)
                {
                    UseShellExecute = false,
                    CreateNoWindow = true,
                    RedirectStandardInput = true,
                    RedirectStandardOutput = true,
                    RedirectStandardError = true,
                    StandardOutputEncoding = Encoding.UTF8
                }
            };

            try
            {
                process.Start();
                process.ErrorDataReceived += delegate { };
                process.BeginErrorReadLine();
                process.StandardInput.AutoFlush = true;
                return process;
            }
            catch
            {
                StopChild(process);
                process.Dispose();
                throw;
            }
        }

        private static void StopChild(Process process)
        {
            try
            {
                process.StandardInput.Close();
            }
            catch (IOException) { }
            catch (InvalidOperationException) { }

            try
            {
                if (!process.WaitForExit(500))
                {
                    process.Kill();
                }
            }
            catch (InvalidOperationException) { }
            catch (Win32Exception) { }
        }
    }
}
