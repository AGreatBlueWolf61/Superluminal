using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Linq;
using System.Runtime.InteropServices;
using System.Runtime.Versioning;
using NAudio.CoreAudioApi;

namespace Superluminal.Audio;

public enum AudioSourceMode { System, OnlyApplication, ExcludeApplication }

public sealed record AudioApplication(int ProcessId, DateTime StartTimeUtc, string Name, bool HasAudioSession)
{
    public override string ToString() => $"{Name} (PID {ProcessId})" + (HasAudioSession ? " — audio session" : "");
}

[SupportedOSPlatform("windows")]
public static class WindowsAudioApplications
{
    // Electron/browser audio often comes from a child process. Resolve sibling
    // renderers to the same executable's root so WASAPI can capture its tree.
    public static AudioApplication[] List()
    {
        var snapshot = ReadProcessTree();
        var audioRoots = new HashSet<int>();
        using (var devices = new MMDeviceEnumerator())
        using (var endpoints = devices.EnumerateAudioEndPoints(DataFlow.Render, DeviceState.Active))
        {
            foreach (var endpoint in endpoints)
            {
                using (endpoint)
                {
                    try
                    {
                        var sessions = endpoint.AudioSessionManager.Sessions;
                        for (int i = 0; i < sessions.Count; i++)
                        {
                            using var session = sessions[i];
                            if (!session.IsSystemSoundsSession && session.GetProcessID != 0)
                                audioRoots.Add(Root((int)session.GetProcessID, snapshot));
                        }
                    }
                    catch { /* A device may disappear during refresh. */ }
                }
            }
        }

        using var current = Process.GetCurrentProcess();
        int sessionId = current.SessionId;
        var apps = new List<AudioApplication>();
        foreach (var process in Process.GetProcesses())
        {
            using (process)
            {
                try
                {
                    int id = process.Id;
                    if (id == current.Id || process.SessionId != sessionId || Root(id, snapshot) != id)
                        continue;
                    string name = process.ProcessName;
                    bool hasAudio = audioRoots.Contains(id);
                    apps.Add(new AudioApplication(id, process.StartTime.ToUniversalTime(), name, hasAudio));
                }
                catch { /* Processes can exit or deny access during enumeration. */ }
            }
        }
        return apps.OrderByDescending(a => a.HasAudioSession)
            .ThenBy(a => a.Name, StringComparer.OrdinalIgnoreCase)
            .ThenBy(a => a.ProcessId).ToArray();
    }

    private static int Root(int id, Dictionary<int, (int Parent, string Name)> tree)
    {
        // Bound traversal even if a process ID was reused during enumeration.
        for (int n = 0; n < 64 && tree.TryGetValue(id, out var child); n++)
        {
            if (child.Parent == id || !tree.TryGetValue(child.Parent, out var parent) ||
                !string.Equals(child.Name, parent.Name, StringComparison.OrdinalIgnoreCase)) break;
            id = child.Parent;
        }
        return id;
    }

    private static Dictionary<int, (int Parent, string Name)> ReadProcessTree()
    {
        var tree = new Dictionary<int, (int, string)>();
        IntPtr handle = CreateToolhelp32Snapshot(2, 0); // TH32CS_SNAPPROCESS
        if (handle == new IntPtr(-1))
            throw new InvalidOperationException("Could not enumerate Windows process trees.");
        try
        {
            var entry = new ProcessEntry { Size = (uint)Marshal.SizeOf<ProcessEntry>() };
            if (Process32FirstW(handle, ref entry))
            do
            {
                tree[(int)entry.ProcessId] = ((int)entry.ParentProcessId, entry.Executable);
                entry.Size = (uint)Marshal.SizeOf<ProcessEntry>();
            } while (Process32NextW(handle, ref entry));
            return tree;
        }
        finally { CloseHandle(handle); }
    }

    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
    private struct ProcessEntry
    {
        public uint Size, Usage, ProcessId;
        public UIntPtr DefaultHeapId;
        public uint ModuleId, Threads, ParentProcessId;
        public int BasePriority;
        public uint Flags;
        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 260)]
        public string Executable;
    }

    [DllImport("kernel32.dll", SetLastError = true)]
    private static extern IntPtr CreateToolhelp32Snapshot(uint flags, uint processId);
    [DllImport("kernel32.dll", CharSet = CharSet.Unicode, ExactSpelling = true, SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool Process32FirstW(IntPtr snapshot, ref ProcessEntry entry);
    [DllImport("kernel32.dll", CharSet = CharSet.Unicode, ExactSpelling = true, SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool Process32NextW(IntPtr snapshot, ref ProcessEntry entry);
    [DllImport("kernel32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool CloseHandle(IntPtr handle);
}
