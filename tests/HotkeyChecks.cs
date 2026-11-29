using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using System.Text;
using Microsoft.Win32;
using Shiyi;

internal static partial class DesktopChecks
{
    [DllImport("user32", SetLastError = true)] private static extern bool RegisterHotKey(IntPtr window, int id, uint mods, uint key);
    [DllImport("user32")] private static extern bool UnregisterHotKey(IntPtr window, int id);
    private static bool Reserve(string text, int id)
    {
        int packed = HotkeyWindow.MessageKeys(HotkeyWindow.Parse(text));
        return RegisterHotKey(IntPtr.Zero, id, (uint)(packed & 15) | 0x4000, (uint)(packed >> 16));
    }
    private static bool Available(string text)
    {
        if (Reserve(text, 9010))
        {
            UnregisterHotKey(IntPtr.Zero, 9010);
            return true;
        }
        int error = Marshal.GetLastWin32Error();
        if (error != 1409) throw new InvalidOperationException("Probe returned Windows error " + error);
        return false;
    }
    private static IntPtr Listener(int pid)
    {
        var handle = IntPtr.Zero;
        while ((handle = FindWindowEx(new IntPtr(-3), handle, null, "Shiyi.Hotkeys")) != IntPtr.Zero)
        {
            GetWindowThreadProcessId(handle, out uint owner);
            if (owner == pid) return handle;
        }
        return IntPtr.Zero;
    }
    private static void CheckLogin(string exe, string root)
    {
        string path = @"Software\ShiyiAcceptance-" + Guid.NewGuid().ToString("N");
        var login = new LoginStartup(exe, root, "private", path);
        try
        {
            login.Save(true, null);
            using (var key = Registry.CurrentUser.OpenSubKey(path))
                Checks.Require((string)key.GetValue("Shiyi-private") == OwnedProcess.Quote(exe) + " --tray --data-dir " + OwnedProcess.Quote(root),
                    "login command opens the same profile in the tray");
            try { login.Save(false, () => throw new IOException("fixture write failure")); }
            catch (IOException) { }
            Checks.Require(login.Enabled, "failed save restores login setting");
            login.Save(false, null);
            Checks.Require(!login.Enabled, "login setting can be disabled");
        }
        finally { Registry.CurrentUser.DeleteSubKey(path, false); }
    }
    internal static int Hotkeys(string root, string desktop, string exe)
    {
        DesktopIsolation.VerifyHidden(desktop);
        exe = exe ?? Path.GetFullPath(Path.Combine(AppDomain.CurrentDomain.BaseDirectory, "../../../../../dist/Shiyi.exe"));
        var store = new Store(root);
        string profile = "--tray --diagnostics --data-dir " + OwnedProcess.Quote(root);
        string report = Path.Combine(root, "hotkeys-status.txt");
        // Hotkey reservations also compete across desktops in this session. Keep the user's real shortcuts available.
        var occupied = new[] { "Ctrl+Alt+F16", "Ctrl+Alt+F17", "Ctrl+Alt+F19", "Ctrl+Alt+Shift+F19" };
        var holds = new List<int>();
        try
        {
            foreach (string chord in occupied)
            {
                int id = 9000 + holds.Count;
                if (!Reserve(chord, id)) throw new InvalidOperationException("Fixture could not reserve " + chord + " (" + Marshal.GetLastWin32Error() + ")");
                holds.Add(id);
            }
            using (var api = new TestApi())
            {
                var config = new Options { Translator = "json", Source = "en", Target = "zh-CN" };
                config.Hotkeys["Open"] = occupied[0];
                config.Hotkeys["Selection"] = occupied[1];
                config.Hotkeys["Clipboard"] = "Ctrl+Alt+F18";
                config.Hotkeys["Capture"] = occupied[2];
                config.Service("json").Url = api.Url + "custom";
                store.Save(config);
                Dictionary<string, string> effective;
                using (var app = new DesktopIsolation.Child(exe, profile, desktop))
                {
                    Until(() => File.Exists(report) && app.Process.WaitForInputIdle(200), "release registered keys");
                    effective = store.Load().Hotkeys;
                    string result = File.ReadAllText(report);
                    Console.WriteLine(result);
                    Checks.Require(effective["Clipboard"] == config.Hotkeys["Clipboard"] &&
                        effective.Values.Distinct().Count() == 4 && !effective.Values.Intersect(occupied).Any(), "keep available key and relocate three conflicts");
                    Checks.Require(effective.Values.All(k => !Available(k)) && result.Split(new[] { "1409" }, StringSplitOptions.None).Length == 4,
                        "four effective combinations reserved by Windows; reports identify the three collisions");
                    using (var second = new DesktopIsolation.Child(exe, profile, desktop))
                        Checks.Require(second.Wait(3000) && second.ExitCode == 0 && MainWindow(app.Process.Id) == IntPtr.Zero, "duplicate tray launch stays in tray");
                    IntPtr shell = Listener(app.Process.Id), main = IntPtr.Zero;
                    Desktop.PostMessage(shell, 0x0312, (IntPtr)1, (IntPtr)HotkeyWindow.MessageKeys(HotkeyWindow.Parse(effective["Open"])));
                    Until(() => { main = MainWindow(app.Process.Id); return IsWindowVisible(main); }, "assigned key routed to release editor");
                    FindEditor(main, out var input, out var output, out var translate);
                    SendMessage(input, 0x000C, IntPtr.Zero, new StringBuilder("Good morning."));
                    Desktop.PostMessage(translate, 0x00f5, IntPtr.Zero, IntPtr.Zero);
                    Until(() => Value(output) == "测试译文", "released editor translated input");
                    Checks.Require(File.ReadAllText(Path.Combine(root, "last-hotkey.txt")).Contains(effective["Open"]), "received key trace and translated result");
                    app.EndMessageLoop();
                    Checks.Require(app.Wait(3000) && app.ExitCode == 0, "complete exit");
                }
                Checks.Require(effective.Values.All(Available) && occupied.All(k => !Available(k)), "exit releases only the translator's registrations");
                File.Delete(report);
                using (var reopen = new DesktopIsolation.Child(exe, profile, desktop))
                {
                    Until(() => File.Exists(report) && reopen.Process.WaitForInputIdle(200), "reopened tray ready");
                    Checks.Require(!File.ReadAllText(report).Contains("1409") && effective.Values.All(k => !Available(k)), "restart reuses saved combinations");
                }
                using (var listener = new HotkeyWindow())
                {
                    listener.Bind(effective, false, null);
                    var bad = new Dictionary<string, string>(effective) { ["Clipboard"] = effective["Selection"] };
                    try { listener.Bind(bad, false, null); throw new Exception("Duplicate accepted"); }
                    catch (InvalidOperationException) { }
                    var edit = new Dictionary<string, string>(effective) { ["Selection"] = "Ctrl+F20" };
                    try { listener.Bind(edit, false, (keys, adjusted) => throw new IOException("fixture")); }
                    catch (IOException) { }
                    Checks.Require(Available("Ctrl+F20") && effective.Values.All(k => !Available(k)), "invalid settings and failed saves keep previous keys");
                    string routed = "";
                    listener.Trigger += (action, keyboard) => routed = keyboard ? action : "";
                    Desktop.PostMessage(listener.Handle, 0x0312, (IntPtr)2, (IntPtr)HotkeyWindow.MessageKeys(HotkeyWindow.Parse(effective["Selection"])));
                    Until(() => routed == "Selection", "assigned key routes to selection");
                    edit["Selection"] = "";
                    listener.Bind(edit, false, null);
                    Checks.Require(Available(effective["Selection"]) && listener.Assigned("Selection") == "", "explicitly disabled shortcut is released");
                }
            }
            CheckLogin(exe, root);
        }
        finally { foreach (int id in holds) UnregisterHotKey(IntPtr.Zero, id); }
        return 0;
    }
}
