using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using System.Text;
using System.Threading;
using System.Windows.Forms;
using Shiyi;

internal static partial class DesktopChecks
{
    [DllImport("user32")] private static extern bool GetWindowRect(IntPtr window, out System.Drawing.Rectangle rect);
    private static IntPtr[] Captions(IntPtr parent, string caption)
    {
        var hits = new List<IntPtr>();
        EnumChildWindows(parent, (h, unused) =>
        {
            var title = new StringBuilder(160);
            GetWindowText(h, title, title.Capacity);
            if (title.ToString() == caption) hits.Add(h);
            return true;
        }, IntPtr.Zero);
        return hits.OrderBy(h => { GetWindowRect(h, out var rect); return rect.X; }).ToArray();
    }
    private static void Click(IntPtr button) => Desktop.PostMessage(button, 0x00f5, IntPtr.Zero, IntPtr.Zero);
    private static IntPtr Dialog(int pid, string title)
    {
        IntPtr result = IntPtr.Zero;
        EnumWindows((h, p) =>
        {
            GetWindowThreadProcessId(h, out uint owner);
            if (owner != pid || !IsWindowVisible(h)) return true;
            var name = new StringBuilder(96);
            GetWindowText(h, name, name.Capacity);
            if (name.ToString() != title) return true;
            result = h; return false;
        }, IntPtr.Zero);
        return result;
    }
    [DllImport("user32")] private static extern int GetDlgCtrlID(IntPtr control);
    [DllImport("user32")] private static extern bool IsWindowEnabled(IntPtr window);
    private static void StorageTab(IntPtr dialog)
    {
        IntPtr button = IntPtr.Zero;
        Until(() => (button = Captions(dialog, "存储与模型").FirstOrDefault()) != IntPtr.Zero, "settings navigation ready");
        Click(button);
    }
    private static void PickFile(IntPtr dialog, string path)
    {
        var edits = new List<IntPtr>();
        EnumChildWindows(dialog, (h, p) =>
        {
            var kind = new StringBuilder(100);
            GetClassName(h, kind, kind.Capacity);
            if (kind.ToString() == "Edit" && IsWindowVisible(h)) edits.Add(h);
            return true;
        }, IntPtr.Zero);
        var box = edits.OrderByDescending(h => GetDlgCtrlID(h) == 1001).First();
        SendMessage(box, 0x000c, IntPtr.Zero, new StringBuilder(path));
        Desktop.PostMessage(dialog, 0x0111, (IntPtr)1, IntPtr.Zero);
    }
    private static double ButtonLatency(IntPtr button)
    {
        var watch = Stopwatch.StartNew();
        if (SendMessageTimeout(button, 0x00f5, IntPtr.Zero, IntPtr.Zero, 0, 12000, out _) == IntPtr.Zero)
            throw new TimeoutException("Button handler stopped processing messages");
        return watch.Elapsed.TotalMilliseconds;
    }
    internal static int Interaction(string root, string desktop, string exe)
    {
        DesktopIsolation.VerifyHidden(desktop);
        exe = exe ?? Path.GetFullPath(Path.Combine(AppDomain.CurrentDomain.BaseDirectory, "../../../../../dist/Shiyi.exe"));
        var store = new Store(root);
        using (var api = new TestApi())
        {
            var config = new Options { Source = "en", Target = "zh-CN", Translator = "json", Tts = "http", Asr = "http" };
            foreach (string key in HotkeyWindow.Actions) config.Hotkeys[key] = "";
            config.Service("json").Url = api.Url + "interactive";
            config.Service("tts").Url = api.Url + "long-tts";
            config.Service("asr").Url = api.Url + "asr";
            store.Save(config);
            using (var app = new DesktopIsolation.Child(exe, "--data-dir " + OwnedProcess.Quote(root), desktop))
            {
                IntPtr main = IntPtr.Zero;
                Until(() => { main = MainWindow(app.Process.Id); return IsWindowVisible(main); }, "release editor");
                FindEditor(main, out var input, out var output, out var translate);
                var read = Captions(main, "朗读");
                var copy = Captions(main, "复制译文").Single();
                Checks.Require(IsWindowEnabled(read[0]) && IsWindowEnabled(read[1]) && !IsWindowEnabled(copy), "empty editor offers reading guidance and disables copying");
                Click(read[1]);
                Until(() => Captions(main, "翻译后即可朗读译文").Length == 1, "empty output reading guidance");
                Click(read[0]);
                Until(() => Captions(main, "请输入要朗读的原文").Length == 1 && Desktop.FocusedControl(main) == input, "empty input reading guidance and focus");
                ReplaceInput(input, "A sample sentence.");
                Checks.Require(IsWindowEnabled(read[0]) && IsWindowEnabled(read[1]) && !IsWindowEnabled(copy), "typing keeps both reading buttons available");
                Click(translate);
                Until(() => Value(output) == "测试译文", "initial translation");
                Checks.Require(IsWindowEnabled(read[1]) && IsWindowEnabled(copy), "translation offers target reading and copying");
                void Playing() => Until(() => Captions(main, "正在朗读…").Length == 1, "active playback", 7000);
                Click(read[0]);
                Playing();
                var cancel = Captions(main, "取消").Single(IsWindowVisible);
                Thread.Sleep(550);
                double elapsed = ButtonLatency(cancel);
                Console.WriteLine($"AUDIO_UI duration_ms=8000 cancel_handler_ms={elapsed:F1}");
                Checks.Require(elapsed < 300, "cancel button returns promptly during playback");
                Click(read[0]);
                Playing();
                Checks.Require(Captions(main, "停止朗读").Single() == read[0], "active source button offers stop");
                Click(read[0]);
                Until(() => Captions(main, "停止朗读").Length == 0 && Captions(main, "已停止朗读").Length == 1, "same button stopped reading");
                Click(read[1]);
                Playing();
                Desktop.PostMessage(input, 0x0100, (IntPtr)Keys.Escape, IntPtr.Zero);
                Until(() => Captions(main, "已取消").Length == 1 && IsWindowVisible(main), "Escape stopped reading without hiding editor");
                Desktop.PostMessage(input, 0x0100, (IntPtr)Keys.Escape, (IntPtr)(1 << 30));
                Settle(40);
                Checks.Require(IsWindowVisible(main), "holding Escape after cancel keeps the editor visible");
                Click(read[0]);
                Playing();
                double replace = ButtonLatency(translate);
                Until(() => Captions(main, "停止朗读").Length == 0 && Value(output) == "测试译文", "translation replaces playback");
                Checks.Require(replace < 300, "replacement action returns promptly");
                Click(read[0]);
                Playing();
                Click(Captions(main, "设置").Single());
                IntPtr dialog = IntPtr.Zero;
                Until(() => (dialog = Dialog(app.Process.Id, "拾译设置")) != IntPtr.Zero, "settings during audio");
                StorageTab(dialog);
                Until(() => Captions(dialog, "存储用量已更新").Length == 1, "storage scan completes");
                Click(Captions(dialog, "浏览").Single(IsWindowVisible));
                IntPtr filePicker = IntPtr.Zero;
                Until(() => (filePicker = Dialog(app.Process.Id, "选择 Ollama 程序")) != IntPtr.Zero, "local engine program picker");
                PickFile(filePicker, typeof(Checks).Assembly.Location);
                Until(() => !IsWindowVisible(filePicker), "selected program path used by storage page");
                var download = Captions(dialog, "下载模型").Single();
                Click(download);
                Until(() => Captions(dialog, "测试下载　10%").Length == 1, "model response stalled mid-transfer");
                Checks.Require(ButtonLatency(Captions(dialog, "取消操作").Single()) < 300, "model cancel handler returns promptly");
                Until(() => Captions(dialog, "已取消").Length == 1 && IsWindowEnabled(download), "model transfer canceled");
                Click(download);
                Until(() => Captions(dialog, "测试下载　10%").Length == 1, "restarted transfer");
                Click(Captions(dialog, "关闭").Single());
                Until(() => Dialog(app.Process.Id, "拾译设置") == IntPtr.Zero, "closing settings cancels transfer and closes dialog");
                Click(read[0]);
                Playing();
                Click(Captions(main, "互换").Single());
                Until(() => Value(input) == "测试译文" && Captions(main, "停止朗读").Length == 0, "swap supersedes reading");
                Click(Captions(main, "互换").Single());
                Click(read[0]);
                Playing();
                Click(Captions(main, "文件").Single());
                Until(() => (dialog = Dialog(app.Process.Id, "打开要翻译的文件")) != IntPtr.Zero, "file picker during reading", 8000);
                string audioFile = Path.Combine(root, "silent.wav");
                File.WriteAllBytes(audioFile, TestApi.TinyWav(40));
                PickFile(dialog, audioFile);
                Playing();
                Checks.Require(Value(input) == "protocol text" && Value(output) == "测试译文" && Captions(main, "停止朗读").Single() == read[1],
                    "WAV import transcribes, translates and starts interruptible target reading");
                Click(read[1]);
                Until(() => Captions(main, "已停止朗读").Length == 1, "stop automatic voice translation");
                ReplaceInput(input, "delay synthesis");
                Click(read[0]);
                Until(() => api.LastBody.Contains("delay synthesis"), "speech synthesis in flight");
                Click(read[0]);
                Settle(1200);
                Checks.Require(Captions(main, "已停止朗读").Length == 1 && Captions(main, "停止朗读").Length == 0,
                    "stopping during synthesis prevents late playback");
                ReplaceInput(input, "wait for replacement");
                Click(translate);
                Until(() => api.LastBody.Contains("wait for replacement"), "old HTTP operation in flight");
                ButtonLatency(read[1]);
                Checks.Require(Captions(main, "正在翻译…").Length == 1 && IsWindowVisible(cancel), "reading an empty result preserves translation progress");
                ReplaceInput(input, "new request");
                Click(translate);
                Until(() => Value(output) == "测试译文" && api.LastBody.Contains("new request"), "new request completes while previous server is delayed");
                Settle(1150);
                Checks.Require(Value(output) == "测试译文", "late result cannot overwrite current translation");
                ReplaceInput(input, "K");
                Click(read[0]);
                Playing();
                for (int i = 0; i < 40; i++) Desktop.PostMessage(input, 0x0102, (IntPtr)'x', (IntPtr)1);
                Until(() => Value(input) == "K" + new string('x', 40) && Captions(main, "停止朗读").Length == 0, "40 keystrokes accepted while reading is canceled");
                for (int i = 0; i < 20; i++)
                {
                    Click(read[i % 2]);
                    Click(cancel);
                    Click(translate);
                }
                SendMessageTimeout(main, 0, IntPtr.Zero, IntPtr.Zero, 2, 2000, out _);
                Settle(350);
                ReplaceInput(input, "Final text after rapid input.");
                Click(translate);
                Until(() => Value(output) == "测试译文" && api.LastBody.Contains("Final text after rapid input."), "last request after 60 mixed clicks");
                Click(read[0]);
                Playing();
                CloseToTray(main);
                Checks.Require(!IsWindowVisible(main), "close to tray during reading");
                using (var wake = new DesktopIsolation.Child(exe, "--data-dir " + OwnedProcess.Quote(root), desktop))
                    Until(() => wake.Wait(0) && IsWindowVisible(main), "wake after canceled audio");
                Click(read[0]);
                Playing();
                var exiting = Stopwatch.StartNew();
                Desktop.PostMessage(main, 0x0010, IntPtr.Zero, IntPtr.Zero);
                bool closed = app.Wait(2000);
                Console.WriteLine($"EXIT mixed_ms={exiting.Elapsed.TotalMilliseconds:F1} closed={closed} window={MainWindow(app.Process.Id)} visible={IsWindowVisible(main)}");
                if (!closed && File.Exists(Path.Combine(root, "last-error.txt"))) Console.WriteLine(File.ReadAllText(Path.Combine(root, "last-error.txt")));
                Checks.Require(closed && app.ExitCode == 0, "clean exit after mixed input");
            }
        }
        return 0;
    }
}
