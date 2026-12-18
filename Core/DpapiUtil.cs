using System;
using System.Runtime.InteropServices;
using System.Text;

namespace OrionCE.Core
{
    public static class DpapiUtil
    {
        private const string Pfx = "dpapi:";

        [StructLayout(LayoutKind.Sequential)]
        private struct DataBlob
        {
            public int cbData;
            public IntPtr pbData;
        }

        [DllImport("crypt32.dll", SetLastError = true, CharSet = CharSet.Unicode)]
        [return: MarshalAs(UnmanagedType.Bool)]
        private static extern bool CryptProtectData(
            ref DataBlob pDataIn,
            string? szDataDescr,
            IntPtr pOptionalEntropy,
            IntPtr pvReserved,
            IntPtr pPromptStruct,
            int dwFlags,
            out DataBlob pDataOut);

        [DllImport("crypt32.dll", SetLastError = true, CharSet = CharSet.Unicode)]
        [return: MarshalAs(UnmanagedType.Bool)]
        private static extern bool CryptUnprotectData(
            ref DataBlob pDataIn,
            IntPtr ppszDataDescr,
            IntPtr pOptionalEntropy,
            IntPtr pvReserved,
            IntPtr pPromptStruct,
            int dwFlags,
            out DataBlob pDataOut);

        [DllImport("kernel32.dll")]
        private static extern IntPtr LocalFree(IntPtr hMem);

        public static string Protect(string? plain)
        {
            if (string.IsNullOrEmpty(plain)) return string.Empty;
            if (plain.StartsWith(Pfx, StringComparison.Ordinal)) return plain;

            byte[] raw = Encoding.UTF8.GetBytes(plain);
            var inB = new DataBlob { cbData = raw.Length, pbData = Marshal.AllocHGlobal(raw.Length) };
            var outB = new DataBlob();
            try
            {
                Marshal.Copy(raw, 0, inB.pbData, raw.Length);
                if (!CryptProtectData(ref inB, "OrionCE", IntPtr.Zero, IntPtr.Zero, IntPtr.Zero, 0, out outB))
                    return plain;

                byte[] buf = new byte[outB.cbData];
                Marshal.Copy(outB.pbData, buf, 0, buf.Length);
                return Pfx + Convert.ToBase64String(buf);
            }
            catch
            {
                return plain;
            }
            finally
            {
                if (inB.pbData != IntPtr.Zero) Marshal.FreeHGlobal(inB.pbData);
                if (outB.pbData != IntPtr.Zero) _ = LocalFree(outB.pbData);
            }
        }

        public static string Unprotect(string? rawTxt)
        {
            if (string.IsNullOrEmpty(rawTxt)) return string.Empty;
            if (!rawTxt.StartsWith(Pfx, StringComparison.Ordinal)) return rawTxt;

            byte[] enc;
            try
            {
                enc = Convert.FromBase64String(rawTxt.Substring(Pfx.Length));
            }
            catch
            {
                return string.Empty;
            }

            if (enc.Length == 0) return string.Empty;
            var inB = new DataBlob { cbData = enc.Length, pbData = Marshal.AllocHGlobal(enc.Length) };
            var outB = new DataBlob();
            try
            {
                Marshal.Copy(enc, 0, inB.pbData, enc.Length);
                if (!CryptUnprotectData(ref inB, IntPtr.Zero, IntPtr.Zero, IntPtr.Zero, IntPtr.Zero, 0, out outB))
                    return string.Empty;

                byte[] buf = new byte[outB.cbData];
                Marshal.Copy(outB.pbData, buf, 0, buf.Length);
                return Encoding.UTF8.GetString(buf);
            }
            catch
            {
                return string.Empty;
            }
            finally
            {
                if (inB.pbData != IntPtr.Zero) Marshal.FreeHGlobal(inB.pbData);
                if (outB.pbData != IntPtr.Zero) _ = LocalFree(outB.pbData);
            }
        }
    }
}
