// QA-only stand-in. It never calls an installer or opens an audio device.
// Exit 73 distinguishes an observed invocation from an ordinary successful exit.
using System;
using System.IO;
using System.Runtime.InteropServices;

internal static class CableProbe
{
    [StructLayout(LayoutKind.Sequential)]
    private struct StartupInfo
    {
        public uint Size;
        public IntPtr Reserved, Desktop, Title;
        public uint X, Y, Width, Height, Cols, Rows, Fill, Flags;
        public ushort Show, ReservedSize;
        public IntPtr ReservedData, Input, Output, Error;
    }

    [DllImport("kernel32.dll", EntryPoint = "GetStartupInfoW")]
    private static extern void GetStartupInfo(out StartupInfo value);

    private static int Main(string[] args)
    {
        if (args.Length != 2 || args[0] != "-i" || args[1] != "-h") return 11;
        StartupInfo info;
        GetStartupInfo(out info);
        if ((info.Flags & 1) == 0 || info.Show != 0) return 12;
        foreach (var file in new[] { "VBCABLE_Setup_x64.exe", "vbMmeCable64_win10.inf",
                  "vbaudio_cable64_win10.cat", "vbaudio_cable64_win10.sys" })
            if (!File.Exists(Path.Combine(Environment.CurrentDirectory, file))) return 13;
        return 73;
    }
}
