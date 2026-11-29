using System;
using System.ComponentModel;
using System.Diagnostics;
using System.IO;
using System.Runtime.InteropServices;
using System.Text;
using Shiyi;

internal static class DesktopIsolation
{
    [DllImport("user32", SetLastError = true)] private static extern IntPtr OpenInputDesktop(uint flags, bool inherit, uint access);
    [DllImport("user32", CharSet = CharSet.Unicode, SetLastError = true)] private static extern IntPtr CreateDesktop(string name, IntPtr device, IntPtr mode, uint flags, uint access, IntPtr security);
    [DllImport("user32")] private static extern bool CloseDesktop(IntPtr desktop);
    [DllImport("user32")] private static extern IntPtr GetThreadDesktop(uint thread);
    [DllImport("user32", CharSet = CharSet.Unicode, SetLastError = true)] private static extern bool GetUserObjectInformation(IntPtr obj, int kind, StringBuilder buffer, int bytes, out int required);
    [DllImport("kernel32")] private static extern uint GetCurrentThreadId();
    [DllImport("kernel32")] private static extern bool CloseHandle(IntPtr handle);
    [DllImport("kernel32")] private static extern uint WaitForSingleObject(IntPtr handle, uint milliseconds);
    [DllImport("kernel32", SetLastError = true)] private static extern bool GetExitCodeProcess(IntPtr handle, out int code);
    [DllImport("user32")] private static extern bool PostThreadMessage(int thread, uint message, IntPtr w, IntPtr l);

    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
    private struct Startup
    {
        public int Size;
        public string Reserved, Desktop, Title;
        public int X, Y, Width, Height, Columns, Rows, Fill, Flags;
        public short Show, ReservedBytes;
        public IntPtr ReservedData, StdIn, StdOut, StdErr;
    }
    [StructLayout(LayoutKind.Sequential)]
    private struct ProcessInfo
    {
        public IntPtr Process, Thread; public int ProcessId, ThreadId;
    }

    [DllImport("kernel32", SetLastError = true, CharSet = CharSet.Unicode)]
    private static extern bool CreateProcess(string exe, StringBuilder command, IntPtr processSecurity, IntPtr threadSecurity,
        bool inherit, uint flags, IntPtr environment, string cwd, ref Startup info, out ProcessInfo process);

    internal sealed class Child : IDisposable
    {
        private readonly IntPtr handle;
        private readonly int threadId;
        internal readonly Process Process;
        internal Child(string exe, string arguments, string desktop, short? startupShow = null)
        {
            var command = new StringBuilder(OwnedProcess.Quote(exe) + " " + arguments);
            var startup = new Startup { Size = Marshal.SizeOf(typeof(Startup)), Desktop = @"winsta0\" + desktop };
            if (startupShow.HasValue)
            {
                startup.Flags = 1; // STARTF_USESHOWWINDOW, as supplied by a launcher.
                startup.Show = startupShow.Value;
            }
            if (!CreateProcess(exe, command, IntPtr.Zero, IntPtr.Zero, false, 0x08000000, IntPtr.Zero, null, ref startup, out var info))
                throw new Win32Exception();
            CloseHandle(info.Thread);
            handle = info.Process;
            threadId = info.ThreadId;
            Process = Process.GetProcessById(info.ProcessId);
        }
        internal bool Wait(uint milliseconds) => WaitForSingleObject(handle, milliseconds) == 0;
        internal int ExitCode => GetExitCodeProcess(handle, out int result) ? result : throw new Win32Exception();
        internal void EndMessageLoop() => PostThreadMessage(threadId, 0x0012, IntPtr.Zero, IntPtr.Zero);
        public void Dispose()
        {
            if (!Wait(0))
            {
                EndMessageLoop();
                if (!Wait(1500))
                {
                    Process.Kill();
                    Wait(2500);
                }
            }
            CloseHandle(handle);
            Process.Dispose();
        }
    }
    private static string Name(IntPtr desktop)
    {
        var value = new StringBuilder(256);
        if (!GetUserObjectInformation(desktop, 2, value, value.Capacity * 2, out _))
            throw new Win32Exception();
        return value.ToString();
    }
    internal static void VerifyHidden(string expected)
    {
        var input = OpenInputDesktop(0, false, 1);
        if (input == IntPtr.Zero)
            throw new Win32Exception();
        try
        {
            if (!expected.StartsWith("ShiyiAcceptance-", StringComparison.Ordinal) ||
                !string.Equals(Name(GetThreadDesktop(GetCurrentThreadId())), expected, StringComparison.OrdinalIgnoreCase) ||
                string.Equals(Name(input), expected, StringComparison.OrdinalIgnoreCase))
                throw new InvalidOperationException("Window checks require a dedicated, inactive desktop.");
        }
        finally { CloseDesktop(input); }
    }
    internal static int Run(string folder, string childCommand = "--window-child", string executable = null)
    {
        string name = "ShiyiAcceptance-" + Guid.NewGuid().ToString("N");
        IntPtr desktop = CreateDesktop(name, IntPtr.Zero, IntPtr.Zero, 0, 0x00ff, IntPtr.Zero);
        if (desktop == IntPtr.Zero)
            throw new Win32Exception();
        try
        {
            string report = Path.Combine(folder, "windows.log");
            string args = childCommand + " " + name + " --report " + OwnedProcess.Quote(report);
            if (executable != null) args += " --exe " + OwnedProcess.Quote(executable);
            using (var child = new Child(typeof(DesktopIsolation).Assembly.Location, args, name))
            {
                if (!child.Wait(60000))
                    throw new TimeoutException("Hidden desktop check timed out.");
                if (File.Exists(report))
                    Console.Write(File.ReadAllText(report));
                return child.ExitCode;
            }
        }
        finally { CloseDesktop(desktop); }
    }
}
