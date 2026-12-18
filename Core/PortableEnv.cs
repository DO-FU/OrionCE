using System;
using System.IO;
using System.Runtime.InteropServices;

namespace OrionCE.Core
{
    public static class PortableEnv
    {
        [DllImport("ucrtbase.dll", CharSet = CharSet.Unicode, CallingConvention = CallingConvention.Cdecl)]
        private static extern int _wputenv_s(string name, string value);

        public static string WindowsLocalData { get; private set; } = string.Empty;
        public static string BaseDir { get; private set; } = string.Empty;
        public static string DataDir { get; private set; } = string.Empty;
        public static string ProfDir { get; private set; } = string.Empty;
        public static string CacheDir { get; private set; } = string.Empty;
        public static string ExtDir { get; private set; } = string.Empty;
        public static string DownDir { get; private set; } = string.Empty;

        public static void Init()
        {
            // STORE USER DATA UNDER %LOCALAPPDATA%\ORIONCE OR LOCAL PORTABLEDATA WHEN MARKER EXISTS
            string appDir = AppContext.BaseDirectory;
            string localRoot = Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData);
            WindowsLocalData = localRoot;
            string dataDir = Path.Combine(localRoot, "OrionCE");
            if (File.Exists(Path.Combine(appDir, "portable.flag")))
            {
                dataDir = Path.Combine(appDir, "PortableData");
            }
            #if MEDIA_QA
            dataDir = Path.Combine(appDir, "MediaTestProfile");
#endif
            string profDir = Path.Combine(dataDir, "Profiles");
            string cacheDir = Path.Combine(dataDir, "Cache");
            string extDir = Path.Combine(dataDir, "Extensions");
            string winDownloads = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), "Downloads");
            bool isPortable = File.Exists(Path.Combine(appDir, "portable.flag"));
            string dlDir = isPortable ? Path.Combine(dataDir, "Downloads") : winDownloads;

            Directory.CreateDirectory(dataDir);
            Directory.CreateDirectory(profDir);
            Directory.CreateDirectory(cacheDir);
            Directory.CreateDirectory(extDir);
            Directory.CreateDirectory(dlDir);

            Environment.SetEnvironmentVariable("LOCALAPPDATA", dataDir);
            _ = _wputenv_s("LOCALAPPDATA", dataDir);

            BaseDir = appDir;
            DataDir = dataDir;
            ProfDir = profDir;
            CacheDir = cacheDir;
            ExtDir = extDir;
            DownDir = dlDir;
        }
    }
}
