using System;
using System.Collections.Generic;
using System.IO;
using Microsoft.Win32;
using OrionCE.Core;

namespace OrionCE.Services
{
    public static class MediaProbeSvc
    {
        private const string GpuRegKey = @"SYSTEM\CurrentControlSet\Control\Class\{4d36e968-e325-11ce-bfc1-08002be10318}";

        public static string BuildSummary(bool hwAccelOn)
        {
            List<string> gpus = ReadGpuNames();
            string gpuText = gpus.Count > 0 ? string.Join(" / ", gpus) : "Renderizador CPU básico";

            string wkBin = Path.Combine(PortableEnv.BaseDir, "engines", "webkit");
            bool hasFf = File.Exists(Path.Combine(wkBin, "avcodec-63.dll")) && File.Exists(Path.Combine(wkBin, "avutil-61.dll"));
            string decMode = hwAccelOn ? "D3D11VA + Respaldo automático CPU" : "Software CPU multihilo (NEBULA_RASTER)";
            string ffText = hasFf ? "FFmpeg detectado (video). Audio mediante Windows" : "FFmpeg no detectado";

            // CHECK FOR USER-SUPPLIED WIDEVINE CDM DLL PORTABLY OR VIA ENV VAR
            string? wvEnv = Environment.GetEnvironmentVariable("NEBULA_WIDEVINE_CDM_PATH");
            string wvData = Path.Combine(PortableEnv.DataDir, "CDM", "widevinecdm.dll");
            string wvExe = Path.Combine(wkBin, "widevinecdm.dll");
            bool hasWv = (!string.IsNullOrWhiteSpace(wvEnv) && File.Exists(wvEnv)) || File.Exists(wvData) || File.Exists(wvExe);
            string drmText = hasWv
                ? "EME V3: ClearKey + PlayReady (MF) + Widevine ABI (DLL detectada)"
                : "EME V3: ClearKey + PlayReady (MF) | Widevine no detectado";

            return $"GPU: {gpuText}\nMotor vídeo: {ffText}\nDecodificación: {decMode}\nDRM: {drmText}";
        }

        private static List<string> ReadGpuNames()
        {
            var gpus = new List<string>();
            try
            {
                using RegistryKey? baseKey = Registry.LocalMachine.OpenSubKey(GpuRegKey);
                if (baseKey == null) return gpus;

                foreach (string subName in baseKey.GetSubKeyNames())
                {
                    if (subName.Length != 4 || !char.IsDigit(subName[0])) continue;
                    using RegistryKey? sub = baseKey.OpenSubKey(subName);
                    string? desc = sub?.GetValue("DriverDesc") as string;
                    if (!string.IsNullOrWhiteSpace(desc) && !gpus.Contains(desc))
                        gpus.Add(desc.Trim());
                }
            }
            catch
            {
                // IGNORE REGISTRY ACCESS ERRORS
            }
            return gpus;
        }
    }
}
