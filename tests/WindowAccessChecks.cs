using System;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Runtime.InteropServices;
using System.Threading;
using System.Windows.Forms;
using Shiyi;

internal static partial class DesktopChecks
{
    [DllImport("user32")] private static extern bool IsIconic(IntPtr window);
    [DllImport("user32")] private static extern IntPtr MonitorFromWindow(IntPtr window, uint flags);
    [DllImport("user32")] private static extern bool SetWindowPos(IntPtr window, IntPtr after, int x, int y, int width, int height, uint flags);
    [DllImport("user32")] private static extern IntPtr GetActiveWindow();
    [DllImport("user32")] private static extern IntPtr GetWindow(IntPtr window, uint relation);
    [DllImport("user32")] private static extern IntPtr SetActiveWindow(IntPtr window);
    private static bool OnScreen(IntPtr window) => window != IntPtr.Zero && IsWindowVisible(window) && !IsIconic(window) && MonitorFromWindow(window, 0) != IntPtr.Zero;

    private static void MoveOutsideDisplays(IntPtr window)
    {
        var screen = SystemInformation.VirtualScreen;
        if (!SetWindowPos(window, IntPtr.Zero, screen.Right + 1000, screen.Bottom + 1000, 0, 0, 0x15))
            throw new System.ComponentModel.Win32Exception();
        Until(() => MonitorFromWindow(window, 0) == IntPtr.Zero, "fixture window beyond all displays");
    }
    private static void RestoreEditorAndDialogs(IntPtr window, int pid, Action open, string root)
    {
        FindEditor(window, out var input, out var output, out var translate);
        ReplaceInput(input, "sensor");
        Click(translate);
        Until(() => Value(output) == "传感器", "restored editor translates through its real button");
        Desktop.PostMessage(window, 0x0112, (IntPtr)0xf020, IntPtr.Zero); // SC_MINIMIZE
        Until(() => !IsWindowVisible(window), "manual minimize to tray");
        open();
        Until(() => OnScreen(window) && Value(input) == "sensor", "manual minimize then open retains input");
        MoveOutsideDisplays(window);
        open();
        Until(() => OnScreen(window) && IsWindowEnabled(window), "recover offscreen editor");
        string report = Path.Combine(root, "last-window.txt");
        bool Reported(string entry, IntPtr target)
        {
            // An ordinary ReadAllText can deny the UI thread's concurrent diagnostic write.
            try
            {
                using (var file = File.Open(report, FileMode.Open, FileAccess.Read, FileShare.ReadWrite))
                using (var reader = new StreamReader(file))
                    return reader.ReadToEnd().Contains(entry + " hwnd=" + target + " ");
            }
            catch (IOException) { return false; }
        }
        foreach (var pair in new[] { new[] { "设置", "拾译设置" }, new[] { "文件", "打开要翻译的文件" } })
        {
            Click(Captions(window, pair[0]).Single());
            IntPtr dialog = IntPtr.Zero;
            Until(() => (dialog = Dialog(pid, pair[1])) != IntPtr.Zero && !IsWindowEnabled(window), pair[1]);
            try
            {
                if (pair[0] == "设置")
                    Until(() => Reported("设置", dialog), "settings Shown before moving dialog");
                MoveOutsideDisplays(dialog);
                open();
                Until(() => OnScreen(dialog) && IsWindowEnabled(dialog) && !IsWindowEnabled(window), "wake current modal " + pair[1]);
                Until(() => Reported("对话框", dialog), "record the current " + pair[1] + " as the input target");
            }
            catch (TimeoutException)
            {
                Console.WriteLine($"MODAL main={window} dialog={dialog} owner={GetWindow(dialog, 4)} enabledPopup={GetWindow(window, 6)} mainEnabled={IsWindowEnabled(window)} visible={IsWindowVisible(dialog)} enabled={IsWindowEnabled(dialog)} monitor={MonitorFromWindow(dialog, 0)}");
                foreach (var file in new[] { "last-hotkey.txt", "last-window.txt" })
                    if (File.Exists(Path.Combine(root, file))) Console.WriteLine(File.ReadAllText(Path.Combine(root, file)));
                throw;
            }
            Checks.Require(OnScreen(dialog), "open targets existing " + pair[1]);
            Desktop.PostMessage(dialog, 0x0010, IntPtr.Zero, IntPtr.Zero);
            Until(() => IsWindowEnabled(window) && Dialog(pid, pair[1]) == IntPtr.Zero, "dialog closed");
        }
        Checks.Require(OnScreen(window) && Value(input) == "sensor" && Value(output) == "传感器", "same editor remains usable after modal dialogs");
    }
    private static void TrayClicks(Store store, string exe)
    {
        // The private desktop has no Explorer. Deliver shell callbacks to the exact WinForms icon owned by this fixture.
        using (var signal = new EventWaitHandle(false, EventResetMode.AutoReset))
        using (var app = new DesktopApp(store, signal, true, new LoginStartup(exe, store.Root, "acceptance")))
        {
            const BindingFlags fields = BindingFlags.Instance | BindingFlags.NonPublic;
            var icon = (NotifyIcon)typeof(DesktopApp).GetField("tray", fields).GetValue(app);
            var receiver = (NativeWindow)typeof(NotifyIcon).GetField("window", fields).GetValue(icon);
            var id = (IntPtr)(int)typeof(NotifyIcon).GetField("id", fields).GetValue(icon);
            void Mouse(int message) => Desktop.PostMessage(receiver.Handle, 0x0800, id, (IntPtr)message);
            int pid = Process.GetCurrentProcess().Id;
            Mouse(0x201); Mouse(0x202); // single left click
            IntPtr main = IntPtr.Zero;
            Until(() => OnScreen(main = MainWindow(pid)), "single tray click opens editor");
            CloseToTray(main);
            Mouse(0x201); Mouse(0x202); Mouse(0x203); Mouse(0x202); // real double-click sequence
            Until(() => OnScreen(main), "double tray click opens editor");
            Settle();
            Checks.Require(MainWindow(pid) == main && OnScreen(main), "double click reuses same editor");
            CloseToTray(main);
            Mouse(0x204); Mouse(0x205);
            var menu = icon.ContextMenuStrip;
            Until(() => menu.Visible, "right click opens tray menu");
            Checks.Require(!IsWindowVisible(main), "right click keeps the editor in the tray");
            var item = menu.Items.Cast<ToolStripItem>().Single(x => x.Text == "打开拾译");
            var at = item.Bounds;
            var point = (IntPtr)(((at.Top + at.Height / 2) << 16) | (at.Left + at.Width / 2));
            Desktop.PostMessage(menu.Handle, 0x0201, (IntPtr)1, point);
            Desktop.PostMessage(menu.Handle, 0x0202, IntPtr.Zero, point);
            Until(() => OnScreen(main) && !menu.Visible, "tray menu Open activates editor");
            CloseToTray(main);
            using (var origin = new Form())
            {
                origin.Show();
                SetActiveWindow(origin.Handle);
                var editor = (MainWindow)Form.FromHandle(main);
                // Exercise the display step alone to leave the real clipboard and physical keyboard untouched.
                typeof(MainWindow).GetMethod("Present", fields).Invoke(editor, new object[] { false, "选区显示验收" });
                Checks.Require(OnScreen(main) && GetActiveWindow() == origin.Handle, "passive presentation preserves source focus");
            }
        }
    }

    internal static int WindowAccess(string root, string desktop, string exe)
    {
        DesktopIsolation.VerifyHidden(desktop);
        exe = exe ?? Path.GetFullPath(Path.Combine(AppDomain.CurrentDomain.BaseDirectory, "../../../../../dist/Shiyi.exe"));
        var store = new Store(root);
        var options = new Options { Source = "en", Target = "zh-CN" };
        options.Terms.Add(new Term { From = "en", Original = "sensor", To = "zh-CN", Translation = "传感器" });
        foreach (var action in HotkeyWindow.Actions) options.Hotkeys[action] = "";
        options.Hotkeys["Open"] = "Ctrl+F21";
        store.Save(options);
        string profile = "--diagnostics --data-dir " + OwnedProcess.Quote(root);
        bool passed = true;
        foreach (short? start in new short?[] { null, 0, 2, 3 })
        using (var app = new DesktopIsolation.Child(exe, profile + " --tray", desktop, start))
        {
            IntPtr listener = IntPtr.Zero;
            Until(() => (listener = Listener(app.Process.Id)) != IntPtr.Zero && app.Process.WaitForInputIdle(100), "tray ready");
            void Open() => Desktop.PostMessage(listener, 0x0312, (IntPtr)1, (IntPtr)HotkeyWindow.MessageKeys(HotkeyWindow.Parse("Ctrl+F21")));
            Open();
            IntPtr window = IntPtr.Zero;
            Until(() => (window = MainWindow(app.Process.Id)) != IntPtr.Zero, "created editor");
            SendMessageTimeout(window, 0, IntPtr.Zero, IntPtr.Zero, 2, 1500, out _);
            Settle(100);
            bool first = OnScreen(window);
            Open();
            Settle(120);
            bool repeat = OnScreen(window);
            using (var second = new DesktopIsolation.Child(exe, profile, desktop))
                Until(() => second.Wait(0), "secondary process signaled owner");
            Settle(100);
            bool wake = OnScreen(window);
            Console.WriteLine($"OPEN startup={(start.HasValue ? start.ToString() : "default")} first={first} repeat={repeat} second_launch={wake} visible={IsWindowVisible(window)} iconic={IsIconic(window)} enabled={IsWindowEnabled(window)}");
            passed &= first && repeat && wake;
            if (start == 0 && first && repeat && wake) RestoreEditorAndDialogs(window, app.Process.Id, Open, root);
        }
        Checks.Require(passed, "first open, repeated opens and second launch show the editor for every launcher mode");
        using (var direct = new DesktopIsolation.Child(exe, profile, desktop, 0))
        {
            IntPtr window = IntPtr.Zero;
            Until(() => OnScreen(window = MainWindow(direct.Process.Id)), "direct launch with hidden startup hint");
            Checks.Require(IsWindowEnabled(window), "direct launch shows an interactive editor");
        }
        TrayClicks(store, exe);
        return 0;
    }
}
