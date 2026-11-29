using System;
using System.IO;
using System.Linq;
using System.Security.Cryptography;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using System.Windows.Forms;
using System.Drawing;
using System.Runtime.CompilerServices;

[assembly: InternalsVisibleTo("Checks")]

namespace Shiyi
{
    internal static class Program
    {
        [STAThread]
        private static void Main(string[] args)
        {
            Application.EnableVisualStyles();
            Application.SetCompatibleTextRenderingDefault(false);
            int at = Array.IndexOf(args, "--data-dir");
            string defaultRoot = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "Shiyi");
            string root = at >= 0 && at + 1 < args.Length ? args[at + 1] : defaultRoot;
            string phase = "启动";
            try
            {
                string tag;
                using (var hash = SHA256.Create())
                    tag = BitConverter.ToString(hash.ComputeHash(Encoding.UTF8.GetBytes(Path.GetFullPath(root).ToUpperInvariant())), 0, 12);
                string customRoot = string.Equals(Path.GetFullPath(root), defaultRoot, StringComparison.OrdinalIgnoreCase) ? null : Path.GetFullPath(root);
                var login = new LoginStartup(Application.ExecutablePath, customRoot, tag);
                if (args.Contains("--enable-startup")) login.Save(true, null);
                using (var signal = new EventWaitHandle(false, EventResetMode.AutoReset, @"Local\Shiyi-" + tag, out var first))
                {
                    if (!first)
                    {
                        if (!args.Contains("--tray"))
                        {
                            Desktop.AllowSetForegroundWindow(-1);
                            signal.Set();
                        }
                        return;
                    }
                    if (args.Contains("--diagnostics"))
                        Desktop.SelectionTracePath = Path.Combine(root, "last-selection.txt");
                    using (var app = new DesktopApp(new Store(root), signal, args.Contains("--tray"), login))
                    {
                        phase = "运行";
                        Application.Run(app);
                        phase = "关闭";
                    }
                }
            }
            catch (Exception ex)
            {
                string detail = ex.Message;
                try
                {
                    if (Directory.Exists(root))
                    {
                        var path = Path.Combine(root, "last-error.txt");
                        File.WriteAllText(path, DateTimeOffset.Now.ToString("O") + " " + phase + " " + ex.GetType().FullName + Environment.NewLine + ex.StackTrace);
                        detail += Environment.NewLine + "诊断记录：" + path;
                    }
                }
                catch (IOException) { }
                catch (UnauthorizedAccessException) { }
                MessageBox.Show(detail, "拾译 · " + phase + "异常", MessageBoxButtons.OK, MessageBoxIcon.Error);
            }
        }
    }

    internal sealed class DesktopApp : ApplicationContext
    {
        internal readonly Store Store;
        internal Options Options;
        internal readonly Translator Translator;
        internal readonly MediaServices Media;
        internal readonly DocumentTranslation Documents;
        internal readonly LocalModels Models;
        internal readonly HotkeyWindow Keys;
        internal readonly LoginStartup Login;
        internal readonly Icon Icon;
        private Bitmap paperGrain;
        internal Bitmap PaperGrain => paperGrain ?? (paperGrain = Ui.CreatePaperGrain());
        private readonly Transport net;
        private readonly NotifyIcon tray;
        private readonly ToolStripMenuItem shortcuts;
        private readonly RegisteredWaitHandle wait;
        private MainWindow editor;
        private string startupMessage;
        private bool exiting, disposed;
        internal DesktopApp(Store store, EventWaitHandle signal, bool trayOnly, LoginStartup login)
        {
            Store = store;
            Login = login;
            Options = store.Load();
            net = new Transport();
            Models = new LocalModels(net, store);
            Translator = new Translator(net, Models);
            Media = new MediaServices(net, store);
            Documents = new DocumentTranslation(store, Translator);
            Icon = Icon.ExtractAssociatedIcon(typeof(DesktopApp).Assembly.Location);
            Keys = new HotkeyWindow();
            Keys.Trigger += (action, keyboard) =>
            {
                if (keyboard) TraceHotkey(action, "收到 WM_HOTKEY");
                Dispatch(action, keyboard ? "快捷键" : "再次启动");
            };
            string saveError = "";
            Keys.Bind(Options.Hotkeys, true, (effective, changed) =>
            {
                if (!changed) return;
                Options.Hotkeys = effective;
                try { Store.Save(Options); }
                catch (Exception ex) when (ex is IOException || ex is UnauthorizedAccessException)
                { saveError = "本次快捷键已生效，写入设置失败：" + ex.Message; }
            });
            startupMessage = string.Join("。", new[] { Keys.Notice, saveError }.Where(s => s.Length > 0));
            var menu = new ContextMenuStrip();
            menu.Items.Add("打开拾译", null, (s, e) => Dispatch("Open")).Tag = "Open";
            menu.Items.Add("翻译剪贴板", null, (s, e) => Dispatch("Clipboard")).Tag = "Clipboard";
            menu.Items.Add("截图翻译", null, (s, e) => Dispatch("Capture")).Tag = "Capture";
            shortcuts = new ToolStripMenuItem("查看快捷键", null, (s, e) => Dispatch("Hotkeys"));
            menu.Items.Add(shortcuts);
            menu.Items.Add("设置", null, (s, e) => Dispatch("Settings"));
            menu.Items.Add(new ToolStripSeparator());
            menu.Items.Add("退出拾译", null, (s, e) => Quit());
            tray = new NotifyIcon { Icon = Icon, Text = "拾译 · 快捷翻译", ContextMenuStrip = menu, Visible = true };
            ShowBindings();
            tray.MouseClick += (s, e) => { if (e.Button == MouseButtons.Left) Dispatch("Open", "托盘左键"); };
            IntPtr handle = Keys.Handle;
            wait = ThreadPool.RegisterWaitForSingleObject(signal, (s, t) => Desktop.PostMessage(handle, HotkeyWindow.Wake, IntPtr.Zero, IntPtr.Zero), null, Timeout.Infinite, false);
            if (!trayOnly)
                Dispatch("Open", "启动");
            else if (startupMessage != "")
                tray.ShowBalloonTip(4500, "拾译快捷键", startupMessage, ToolTipIcon.Info);
        }
        private void ShowBindings()
        {
            var selection = Keys.Assigned("Selection");
            tray.Text = selection == "" ? "拾译 · 选区快捷键未启用" : "拾译 · 翻译选区 " + selection;
            shortcuts.ShortcutKeyDisplayString = selection == "" ? "" : "选区 " + selection;
            foreach (var item in tray.ContextMenuStrip.Items.OfType<ToolStripMenuItem>())
                if (item.Tag is string action) item.ShortcutKeyDisplayString = Keys.Assigned(action);
            Store.Diagnostic("hotkeys-status.txt", Application.ProductVersion + Environment.NewLine + Keys.Report);
        }
        internal void TraceHotkey(string action, string stage)
        {
            if (Desktop.SelectionTracePath != null)
                Store.Diagnostic("last-hotkey.txt", action + "　" + Keys.Assigned(action) + "　" + stage);
        }
        internal void WindowPresented(string entry, IntPtr target)
        {
            bool visible = Desktop.IsWindowVisible(target), minimized = Desktop.IsIconic(target);
            bool onDisplay = target != IntPtr.Zero && Desktop.MonitorFromWindow(target, 0) != IntPtr.Zero;
            bool shown = visible && !minimized && onDisplay;
            if (Desktop.SelectionTracePath != null || !shown)
                Store.Diagnostic("last-window.txt", $"{Application.ProductVersion} {entry} hwnd={target} visible={visible} minimized={minimized} onDisplay={onDisplay} enabled={Desktop.IsWindowEnabled(target)} foreground={target != IntPtr.Zero && Desktop.GetForegroundWindow() == target}");
            if (!shown)
                tray.ShowBalloonTip(3500, "拾译", "窗口未能显示，请查看数据目录中的 last-window.txt。", ToolTipIcon.Warning);
        }
        private void Dispatch(string action, string source = "托盘菜单")
        {
            if (exiting)
                return;
            if (editor == null)
            {
                editor = new MainWindow(this);
                editor.FormClosed += (s, e) => Quit(false);
            }
            editor.Dispatch(action, source + "/" + action);
            if (startupMessage != "")
            {
                editor.Status(startupMessage);
                startupMessage = "";
            }
        }
        internal string Save(Options options, bool? startAtLogin = null)
        {
            bool keysChanged = HotkeyWindow.Actions.Any(k => !Options.Hotkeys.TryGetValue(k, out var old) || !options.Hotkeys.TryGetValue(k, out var next) || old != next);
            void Persist()
            {
                if (startAtLogin.HasValue) Login.Save(startAtLogin.Value, () => Store.Save(options));
                else Store.Save(options);
            }
            if (keysChanged)
            {
                var original = options.Hotkeys;
                Keys.Bind(original, false, (effective, changed) =>
                {
                    options.Hotkeys = effective;
                    try { Persist(); }
                    catch { options.Hotkeys = original; throw; }
                });
                ShowBindings();
            }
            else Persist();
            Options = options;
            return keysChanged ? Keys.Notice : "";
        }
        internal void Quit() => Quit(true);
        private async void Quit(bool closeEditor)
        {
            if (exiting)
                return;
            exiting = true;
            if (closeEditor) editor?.Shutdown();
            try
            {
                var idle = editor?.WhenIdle ?? Task.CompletedTask;
                await Models.StopAsync();
                // Give canceled writers time to close their streams. A blocked external clipboard owner must not retain the tray.
                if (!idle.IsCompleted && await Task.WhenAny(idle, Task.Delay(1500)) != idle)
                    Store.Diagnostic("last-error.txt", "退出时仍有外部操作未返回，未提交的导出由下次启动回收。");
            }
            catch (Exception ex) { Store.Diagnostic("last-error.txt", "释放本机模型：" + ex.GetType().FullName + Environment.NewLine + ex.StackTrace); }
            finally { ExitThread(); }
        }
        protected override void Dispose(bool disposing)
        {
            if (disposing && !disposed)
            {
                disposed = true;
                wait.Unregister(null);
                editor?.Dispose();
                tray.Visible = false;
                tray.ContextMenuStrip.Dispose();
                tray.Dispose();
                Keys.Dispose();
                Models.Dispose();
                net.Dispose();
                Icon.Dispose();
                paperGrain?.Dispose();
            }
            base.Dispose(disposing);
        }
    }
}
