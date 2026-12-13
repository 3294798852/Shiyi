using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Drawing;
using System.Drawing.Imaging;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using System.Text;
using System.Threading;
using System.Windows.Forms;
using Shiyi;

internal static partial class DesktopChecks
{
    private delegate bool WindowCallback(IntPtr window, IntPtr parameter);
    private delegate void EventCallback(IntPtr hook, uint kind, IntPtr window, int obj, int child, uint thread, uint time);
    [DllImport("user32")] private static extern bool EnumWindows(WindowCallback handler, IntPtr parameter);
    [DllImport("user32")] private static extern bool EnumChildWindows(IntPtr parent, WindowCallback handler, IntPtr parameter);
    [DllImport("user32")] private static extern uint GetWindowThreadProcessId(IntPtr h, out uint pid);
    [DllImport("user32", CharSet = CharSet.Unicode)] private static extern IntPtr FindWindowEx(IntPtr parent, IntPtr after, string className, string title);
    [DllImport("user32", CharSet = CharSet.Unicode)] private static extern int GetWindowText(IntPtr h, StringBuilder value, int size);
    [DllImport("user32", CharSet = CharSet.Unicode)] private static extern int GetClassName(IntPtr h, StringBuilder value, int size);
    [DllImport("user32")] private static extern int GetWindowLong(IntPtr h, int kind);
    [DllImport("user32")] private static extern bool IsWindowVisible(IntPtr h);
    [DllImport("user32", CharSet = CharSet.Unicode)] private static extern IntPtr SendMessage(IntPtr h, uint msg, IntPtr w, StringBuilder l);
    [DllImport("user32", SetLastError = true)] private static extern IntPtr SendMessageTimeout(IntPtr h, uint msg, IntPtr w, IntPtr l, uint flags, uint timeout, out IntPtr result);
    [DllImport("user32")] private static extern IntPtr SetWinEventHook(uint first, uint last, IntPtr module, EventCallback handler, int process, int thread, uint flags);
    [DllImport("user32")] private static extern bool UnhookWinEvent(IntPtr hook);
    [DllImport("user32")] private static extern bool GetClientRect(IntPtr window, out Rectangle rect);
    [DllImport("user32")] private static extern bool PrintWindow(IntPtr window, IntPtr dc, uint flags);
    [DllImport("user32", SetLastError = true)] private static extern IntPtr SetThreadDpiAwarenessContext(IntPtr context);
    [DllImport("user32")] private static extern IntPtr GetWindowDpiAwarenessContext(IntPtr window);

    private static IntPtr MainWindow(int pid)
    {
        IntPtr found = IntPtr.Zero;
        EnumWindows((h, unused) =>
        {
            GetWindowThreadProcessId(h, out uint owner);
            if (owner != pid)
                return true;
            var title = new StringBuilder(128);
            GetWindowText(h, title, title.Capacity);
            if (title.ToString() != "拾译")
                return true;
            found = h;
            return false;
        }, IntPtr.Zero);
        return found;
    }
    private static void Until(Func<bool> condition, string name, int limit = 4500)
    {
        var clock = Stopwatch.StartNew();
        while (!condition())
        {
            Application.DoEvents();
            Thread.Sleep(3);
            if (clock.ElapsedMilliseconds >= limit && !condition())
                throw new TimeoutException(name);
        }
    }
    private static void Settle(int milliseconds = 80)
    {
        var clock = Stopwatch.StartNew();
        Until(() => clock.ElapsedMilliseconds >= milliseconds, "message delivery", milliseconds + 2000);
        Application.DoEvents();
    }
    private static string Value(IntPtr control)
    {
        var text = new StringBuilder(2048);
        SendMessage(control, 0x000D, (IntPtr)text.Capacity, text);
        return text.ToString();
    }
    private static void ReplaceInput(IntPtr input, string text)
    {
        // WM_SETTEXT skips EN_CHANGE on a multiline EDIT. Replace the selection as an edit.
        SendMessageTimeout(input, 0x00b1, IntPtr.Zero, (IntPtr)(-1), 2, 1000, out _); // EM_SETSEL
        SendMessage(input, 0x00c2, IntPtr.Zero, new StringBuilder(text)); // EM_REPLACESEL
    }
    private static void FindEditor(IntPtr main, out IntPtr input, out IntPtr output, out IntPtr translate)
    {
        IntPtr source = IntPtr.Zero, result = IntPtr.Zero, button = IntPtr.Zero;
        EnumChildWindows(main, (h, unused) =>
        {
            var type = new StringBuilder(128);
            GetClassName(h, type, type.Capacity);
            if (type.ToString().IndexOf(".EDIT.", StringComparison.OrdinalIgnoreCase) >= 0)
            {
                if ((GetWindowLong(h, -16) & 0x800) != 0)
                    result = h;
                else
                    source = h;
            }
            if (type.ToString().IndexOf(".BUTTON.", StringComparison.OrdinalIgnoreCase) >= 0 && Value(h) == "翻译")
                button = h;
            return true;
        }, IntPtr.Zero);
        if (source == IntPtr.Zero || result == IntPtr.Zero || button == IntPtr.Zero)
            throw new InvalidOperationException("Editor controls unavailable");
        input = source;
        output = result;
        translate = button;
    }
    private static void Preview(IntPtr window, string file = null)
    {
        var previous = SetThreadDpiAwarenessContext(GetWindowDpiAwarenessContext(window));
        if (previous == IntPtr.Zero)
            throw new System.ComponentModel.Win32Exception();
        try
        {
            if (!GetClientRect(window, out var bounds))
                throw new System.ComponentModel.Win32Exception();
            using (var image = new Bitmap(bounds.Width, bounds.Height))
            {
                using (var graphics = Graphics.FromImage(image))
                {
                    var dc = graphics.GetHdc();
                    try
                    {
                        if (!PrintWindow(window, dc, 3))
                            throw new InvalidOperationException("Cannot capture the private editor window.");
                    }
                    finally { graphics.ReleaseHdc(dc); }
                }
                image.Save(file ?? Path.GetFullPath(Path.Combine(AppDomain.CurrentDomain.BaseDirectory, "../../../../preview-main.png")), ImageFormat.Png);
            }
        }
        finally { SetThreadDpiAwarenessContext(previous); }
    }
    private static void CloseToTray(IntPtr window)
    {
        // The title-bar close button sends SC_CLOSE. A direct WM_CLOSE has a different WinForms close reason.
        if (SendMessageTimeout(window, 0x0112, (IntPtr)0xf060, IntPtr.Zero, 2, 3000, out _) == IntPtr.Zero)
            throw new System.ComponentModel.Win32Exception();
        Until(() => !IsWindowVisible(window), "title-bar close returns to tray");
    }
    internal static int Run(string root, string desktop, string exe)
    {
        DesktopIsolation.VerifyHidden(desktop);
        Console.WriteLine("PASS verified inactive window desktop");
        var store = new Store(root);
        var options = new Options { Translator = "json", Source = "en", Target = "zh-CN" };
        options.Hotkeys["Open"] = "Ctrl+F13";
        options.Hotkeys["Selection"] = options.Hotkeys["Clipboard"] = options.Hotkeys["Capture"] = "";
        exe = exe ?? Path.GetFullPath(Path.Combine(AppDomain.CurrentDomain.BaseDirectory, "../../../../../dist/Shiyi.exe"));
        string profile = "--data-dir " + OwnedProcess.Quote(root);
        double displayP95 = 0;
        using (var api = new TestApi())
        {
            options.Service("json").Url = api.Url + "custom";
            store.Save(options);
            using (var app = new DesktopIsolation.Child(exe, profile + " --tray", desktop))
            {
                var process = app.Process;
                IntPtr shell = IntPtr.Zero;
                Until(() =>
                {
                    shell = FindWindowEx(new IntPtr(-3), IntPtr.Zero, null, "Shiyi.Hotkeys");
                    GetWindowThreadProcessId(shell, out uint pid);
                    return pid == process.Id;
                }, "release tray ready");
                Checks.Require(process.WaitForInputIdle(6000) && MainWindow(process.Id) == IntPtr.Zero, "tray startup ready without a visible editor");
                Settle(350);
                process.Refresh();
                double tray = process.WorkingSet64 / 1048576.0;
                var cpu = process.TotalProcessorTime;
                var idle = Stopwatch.StartNew();
                Thread.Sleep(10000);
                process.Refresh();
                double idlePercent = (process.TotalProcessorTime - cpu).TotalMilliseconds / idle.Elapsed.TotalMilliseconds * 100;
                Console.WriteLine($"IDLE working_set_MiB={tray:F1} cpu_single_core_pct={idlePercent:F3}");
                Checks.Require(tray <= 65 && idlePercent <= 1, "idle tray budget");
                var events = new List<KeyValuePair<IntPtr, uint>>();
                var showTicks = new Dictionary<IntPtr, uint>();
                EventCallback observe = (hook, kind, hwnd, obj, child, tid, time) =>
                {
                    if (obj == 0 && child == 0)
                    {
                        events.Add(new KeyValuePair<IntPtr, uint>(hwnd, kind));
                        if (kind == 0x8002) showTicks[hwnd] = time;
                    }
                };
                var hookHandle = SetWinEventHook(0x8002, 0x8003, IntPtr.Zero, observe, process.Id, 0, 0);
                if (hookHandle == IntPtr.Zero)
                    throw new System.ComponentModel.Win32Exception();
                try
                {
                    void Open() => Desktop.PostMessage(shell, 0x0312, (IntPtr)1, (IntPtr)((int)Keys.F13 << 16 | 2));
                    var first = Stopwatch.StartNew();
                    Open();
                    IntPtr window = IntPtr.Zero;
                    Until(() => { window = MainWindow(process.Id); return IsWindowVisible(window); }, "editor shown");
                    Console.WriteLine($"FIRST_TRAY_OPEN ms={first.Elapsed.TotalMilliseconds:F1}");
                    FindEditor(window, out var input, out var output, out var translate);
                    Settle();
                    uint[] Changes() => events.Where(e => e.Key == window).Select(e => e.Value).ToArray();
                    Checks.Require(Changes().SequenceEqual(new uint[] { 0x8002 }), "one open command: one show, zero hides");
                    events.Clear();
                    Open();
                    Settle();
                    Checks.Require(Changes().Length == 0 && IsWindowVisible(window), "open while visible: zero shows and zero hides");
                    ReplaceInput(input, "Good morning.");
                    var translateTime = Stopwatch.StartNew();
                    Desktop.PostMessage(translate, 0x00f5, IntPtr.Zero, IntPtr.Zero);
                    Until(() => Value(output) == "测试译文", "translation via release editor");
                    Checks.Require(api.LastBody.Contains("Good morning.") && Changes().Length == 0, "translation leaves the same window visible");
                    Console.WriteLine($"LOCAL_HTTP_EDITOR result_ms={translateTime.Elapsed.TotalMilliseconds:F1}");
                    Preview(window);
                    var times = new List<double>();
                    for (int i = 0; i < 20; i++)
                    {
                        CloseToTray(window);
                        Settle(40);
                        showTicks.Remove(window);
                        uint sent = unchecked((uint)Environment.TickCount);
                        Open();
                        Until(() => showTicks.ContainsKey(window) && IsWindowVisible(window), "warm show event");
                        times.Add(unchecked(showTicks[window] - sent));
                        Settle(120);
                    }
                    times.Sort();
                    Console.WriteLine($"WINDOW_DISPATCH n=20 p50_ms={times[9]:F1} p95_ms={times[18]:F1} max_ms={times[19]:F1}");
                    displayP95 = times[18];
                    CloseToTray(window);
                    Thread.Sleep(10000);
                    process.Refresh();
                    Console.WriteLine($"TEXT_USED_TRAY after_s=10 working_set_MiB={process.WorkingSet64 / 1048576.0:F1} private_MiB={process.PrivateMemorySize64 / 1048576.0:F1}");
                    using (var second = new DesktopIsolation.Child(exe, profile, desktop))
                    {
                        Until(() => second.Wait(0) && IsWindowVisible(window), "second launch wakes existing editor");
                        Checks.Require(second.ExitCode == 0, "single-instance activation");
                    }
                }
                finally { UnhookWinEvent(hookHandle); GC.KeepAlive(observe); }
                var exit = Stopwatch.StartNew();
                app.EndMessageLoop();
                Checks.Require(app.Wait(2000) && app.ExitCode == 0, "release message loop and resources disposed");
                Console.WriteLine($"EXIT ms={exit.Elapsed.TotalMilliseconds:F1}");
            }
            var start = Stopwatch.StartNew();
            using (var normal = new DesktopIsolation.Child(exe, profile, desktop))
            {
                IntPtr main = IntPtr.Zero;
                Until(() => { main = MainWindow(normal.Process.Id); return IsWindowVisible(main); }, "process start");
                FindEditor(main, out _, out _, out _);
                Console.WriteLine($"PROCESS_START ready_ms={start.Elapsed.TotalMilliseconds:F1}");
                Checks.Require(start.ElapsedMilliseconds <= 1200, "process startup with warm filesystem cache");
                Desktop.PostMessage(main, 0x0010, IntPtr.Zero, IntPtr.Zero);
                Checks.Require(normal.Wait(2000) && normal.ExitCode == 0, "external close releases the tray process");
            }
            Checks.Require(!Directory.EnumerateFiles(store.Work).Any(), "scratch empty after shutdown");
            Checks.Require(displayP95 <= 150, "warm display budget");
        }
        return 0;
    }
}
