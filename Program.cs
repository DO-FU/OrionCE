using System;
using System.IO;
using System.Threading;
using OrionCE.Bridge;
using OrionCE.Core;

namespace OrionCE
{
    public static class Program
    {
        internal static void Log(string msg)
        {
            try
            {
                string logPath = Path.Combine(PortableEnv.DataDir, "startup.log");
                File.AppendAllText(logPath, $"[{DateTime.Now:HH:mm:ss.fff}] {msg}{Environment.NewLine}");
            }
            catch
            {
                // IGNORE LOG WRITE FAILURES
            }
        }

        [STAThread]
        public static void Main(string[] args)
        {
            // WEBKIT CHILDREN INHERIT THE PROFILE AND REQUIRE MTA FOR DIRECTX.
            if (args.Length > 0 && args[0] == "--nebula-child")
            {
                var child = new Thread(() => NebulaHost.Start(args));
                child.SetApartmentState(ApartmentState.MTA);
                child.Start();
                child.Join();
                return;
            }
            PortableEnv.Init();
            NebulaHost.Start(args);

            // ACCEPT OPTIONAL --PROFILE <ID> AND STARTUP URL FOR CLI LAUNCH AND QA
            long reqProf = 0;
            string? startUrl = null;
            for (int i = 0; i < args.Length; i++)
            {
                string arg = args[i];
                if (string.Equals(arg, "--profile", StringComparison.OrdinalIgnoreCase) && i + 1 < args.Length)
                {
                    if (long.TryParse(args[i + 1], out long parsed) && parsed > 0)
                        reqProf = parsed;
                    i++;
                }
                else if (!arg.StartsWith("--") && startUrl == null)
                {
                    startUrl = arg;
                }
            }
            App.StartupUrl = startUrl;

            Services.Diagnostics.Record(Services.Incident.Started);
            System.Threading.Tasks.TaskScheduler.UnobservedTaskException += (_, e) =>
                Services.Diagnostics.Record(Services.Incident.TaskError, e.Exception.GetBaseException());
            AppDomain.CurrentDomain.UnhandledException += (_, exArgs) =>
            {
                Services.Diagnostics.Record(Services.Incident.Fatal, exArgs.ExceptionObject as Exception);
            };

            try
            {
                Log("MAIN START");
                NativeApi.Init();
                NativeApi.SetupLogging();

                App.StartupProfId = NativeApi.ResolveStartupProfile(reqProf);
                Log($"PROFILE RESOLVED: {App.StartupProfId}");

                var app = new App();
                app.InitializeComponent();
                Log("WPF INITIALIZED");
                _ = app.Run();
            }
            catch (Exception ex)
            {
                Log($"MAIN FATAL: {ex.HResult:X8}");
                throw;
            }
        }
    }
}
