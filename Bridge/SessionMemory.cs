using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.Diagnostics;
using System.IO;
using System.Runtime.InteropServices;
using Microsoft.Win32.SafeHandles;

namespace OrionCE.Bridge;

internal sealed class SessionMemory
{
    private readonly Dictionary<int, long> sizes = new();
    internal long Total { get; private set; }
    internal bool Complete { get; private set; } = true;
    internal long? ForPage(int pid) => sizes.TryGetValue(pid, out var size) ? size : null;

    internal static SessionMemory Read()
    {
        var result = new SessionMemory();
        int root = Environment.ProcessId;
        using var current = Process.GetCurrentProcess();
        result.Add(current);
        using var snap = CreateToolhelp32Snapshot(2, 0);
        var entry = new Entry { Size = (uint)Marshal.SizeOf<Entry>() };
        if (snap.IsInvalid || !Process32FirstW(snap, ref entry))
        {
            result.Complete = false;
            return result;
        }
        // ONLY THE CURRENT HOST AND ITS DIRECT NEBULA CHILDREN BELONG TO THIS SESSION.
        do
        {
            if (entry.Parent != root || entry.Name is not ("OrionCE.exe" or "WebKitWebProcess.exe"
                or "WebKitNetworkProcess.exe" or "WebKitGPUProcess.exe")) continue;
            try
            {
                using var proc = Process.GetProcessById(entry.Id);
                var file = proc.MainModule?.FileName;
                var expected = entry.Name == "OrionCE.exe" ? Environment.ProcessPath :
                    Path.Combine(AppContext.BaseDirectory, "engines", "webkit", entry.Name);
                if (proc.StartTime >= current.StartTime && string.Equals(file, expected, StringComparison.OrdinalIgnoreCase))
                    result.Add(proc);
            }
            catch (Exception ex) when (ex is ArgumentException or InvalidOperationException or Win32Exception)
            {
                result.Complete = false;
            }
        } while (Process32NextW(snap, ref entry));
        return result;
    }

    private void Add(Process proc)
    {
        var counters = new Counters { Size = (uint)Marshal.SizeOf<Counters>() };
        if (!GetProcessMemoryInfo(proc.SafeHandle, ref counters, counters.Size) || counters.PrivateWs == 0)
        {
            Complete = false;
            return;
        }
        if (sizes.TryAdd(proc.Id, counters.PrivateWs)) Total += counters.PrivateWs;
    }

    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
    private struct Entry
    {
        public uint Size, Usage;
        public int Id;
        public nuint Heap;
        public uint Module, Threads;
        public int Parent, Priority, Flags;
        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 260)] public string Name;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct Counters
    {
        public uint Size, Faults;
        public long Peak, Resident, PeakPaged, Paged, PeakNonPaged, NonPaged, PageFile, PeakPageFile;
        public long Commit, PrivateWs, Shared;
    }

    [DllImport("kernel32.dll")] private static extern SafeFileHandle CreateToolhelp32Snapshot(uint flags, uint pid);
    [DllImport("kernel32.dll", ExactSpelling=true)] private static extern bool Process32FirstW(SafeFileHandle snap, ref Entry entry);
    [DllImport("kernel32.dll", ExactSpelling=true)] private static extern bool Process32NextW(SafeFileHandle snap, ref Entry entry);
    [DllImport("psapi.dll")] private static extern bool GetProcessMemoryInfo(SafeProcessHandle proc, ref Counters data, uint size);
}
