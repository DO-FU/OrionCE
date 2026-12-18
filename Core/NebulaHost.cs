using System;
using System.IO;
using System.Runtime.InteropServices;
using System.Text.Json;

namespace OrionCE.Core
{
    public static class NebulaHost
    {
        [DllImport("shell32.dll", CharSet = CharSet.Unicode, ExactSpelling = true)]
        private static extern int SetCurrentProcessExplicitAppUserModelID(string id);

        [DllImport("kernel32.dll", CharSet = CharSet.Unicode, ExactSpelling = true)]
        private static extern IntPtr LoadLibraryExW(string path, IntPtr file, uint flags);

        [UnmanagedFunctionPointer(CallingConvention.Cdecl)]
        private delegate int ChildMain(
            int argc,
            [MarshalAs(UnmanagedType.LPArray, ArraySubType = UnmanagedType.LPStr, SizeParamIndex = 0)] string[] argv);

        public static bool Start(string[] args)
        {
            // SET EXPLICIT AUMID AND PROPAGATE NEBULA CODEC / GPU-OR-CPU MODE ENVIRONMENT
            _ = SetCurrentProcessExplicitAppUserModelID("OrionCE.Browser");
            if (args.Length == 0 || args[0] != "--nebula-child")
            {
                bool hwAccel = ReadHwAccelPref();
                if (!hwAccel || Array.IndexOf(args, "--cpu") >= 0)
                    Environment.SetEnvironmentVariable("NEBULA_RASTER", "1");
                if (Array.IndexOf(args, "--nebula-native-avc") < 0)
                    Environment.SetEnvironmentVariable("NEBULA_FFMPEG_AVC", "1");

                if (Array.IndexOf(args, "--nebula-avc-only") >= 0)
                    Environment.SetEnvironmentVariable("NEBULA_AVC_ONLY", "1");

                Environment.SetEnvironmentVariable("ORION_NEBULA_HOST", Environment.ProcessId.ToString());
                return false;
            }

            // HANDLE ISOLATED WEBKIT SUBPROCESS ENTRY
            Environment.ExitCode = 2;
            if (args.Length < 7 || args[1] != "-type" || args[3] != "-processIdentifier"
                || args[5] != "-clientIdentifier" || !ulong.TryParse(args[4], out ulong id) || id == 0
                || !ulong.TryParse(args[6], out ulong pipe) || pipe == 0)
                return true;

            string wkPath = Path.Combine(AppContext.BaseDirectory, "engines", "webkit", "WebKit2.dll");
            IntPtr mod = LoadLibraryExW(wkPath, IntPtr.Zero, 0x100 | 0x1000);
            if (mod != IntPtr.Zero && NativeLibrary.TryGetExport(mod, "NebulaRunChild", out IntPtr entry))
            {
                string[] argv = Environment.GetCommandLineArgs();
                Environment.ExitCode = Marshal.GetDelegateForFunctionPointer<ChildMain>(entry)(argv.Length, argv);
            }
            return true;
        }

        private static bool ReadHwAccelPref()
        {
            try
            {
                string cfg = Path.Combine(PortableEnv.DataDir, "orionce_ui.json");
                if (!File.Exists(cfg)) return true;
                using JsonDocument doc = JsonDocument.Parse(File.ReadAllText(cfg));
                if (doc.RootElement.TryGetProperty("HwAccel", out JsonElement el)
                    && el.ValueKind == JsonValueKind.False)
                    return false;
            }
            catch
            {
                // DEFAULT TO GPU ACCELERATION WHEN CONFIG IS UNREADABLE
            }
            return true;
        }
    }
}
