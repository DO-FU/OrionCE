using System;
using System.IO;
using System.Linq;
using OrionCE.Core;

namespace OrionCE.Services
{
    internal enum Incident
    {
        Started, DispatcherError, Fatal, TaskError, ImportStarted, ImportCompleted,
        ImportError, ProfileMissing, CsvCompleted, InvalidCsv, CoreError, EngineError, WebProcessExit, NavigationError, ImportPartial, PreviewError
    }

    internal static class Diagnostics
    {
        private static readonly object Gate = new();
        private static string LogFile => Path.Combine(PortableEnv.DataDir, "diagnostics.log");

        internal static void Record(Incident kind, Exception? error = null, int? nativeCode = null)
        {
            try
            {
                lock (Gate)
                {
                    if (File.Exists(LogFile) && new FileInfo(LogFile).Length > 128 * 1024)
                        File.WriteAllLines(LogFile, File.ReadLines(LogFile).TakeLast(500).ToArray());
                    // Never serialize messages, stack arguments, paths or page content.
                    string code = (nativeCode ?? error?.HResult)?.ToString("X8") ?? "-";
                    File.AppendAllText(LogFile, $"{DateTime.UtcNow:O} {kind} {code}{Environment.NewLine}");
                }
            }
            catch (Exception) { /* Diagnostics must never interrupt browsing. */ }
        }

        internal static string Report()
        {
            lock (Gate)
            {
                var lines = File.Exists(LogFile) ? File.ReadLines(LogFile).Where(line =>
                {
                    string[] parts = line.Split(' ');
                    return parts.Length == 3 && DateTime.TryParseExact(parts[0], "O", null,
                        System.Globalization.DateTimeStyles.RoundtripKind, out _)
                        && Enum.IsDefined(typeof(Incident), parts[1])
                        && (parts[2] == "-" || (parts[2].Length == 8 && parts[2].All(Uri.IsHexDigit)));
                }).TakeLast(500).ToArray() : Array.Empty<string>();
                return $"OrionCE {typeof(App).Assembly.GetName().Version} · Windows {Environment.OSVersion.Version} · .NET {Environment.Version}\n"
                    + $"WPF Tier {System.Windows.Media.RenderCapability.Tier >> 16} · NEBULA_RASTER={(Environment.GetEnvironmentVariable("NEBULA_RASTER") == "1" ? 1 : 0)}\n"
                    + "UTC · Evento · Código hexadecimal\n" + string.Join(Environment.NewLine, lines);
            }
        }

        internal static void Clear()
        {
            lock (Gate) File.Delete(LogFile);
        }
    }
}
