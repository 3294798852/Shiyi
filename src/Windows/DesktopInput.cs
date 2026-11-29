using System;
using System.Diagnostics;
using System.Drawing;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using System.Threading;
using System.Threading.Tasks;
using System.Windows.Automation;
using System.Windows.Forms;

namespace Shiyi
{
    internal static class Desktop
    {
        [DllImport("user32")] internal static extern IntPtr GetForegroundWindow();
        [DllImport("user32")] internal static extern bool AllowSetForegroundWindow(int id);
        [DllImport("user32")] internal static extern bool IsWindowVisible(IntPtr window);
        [DllImport("user32")] internal static extern bool IsWindowEnabled(IntPtr window);
        [DllImport("user32")] internal static extern bool IsIconic(IntPtr window);
        [DllImport("user32")] internal static extern IntPtr MonitorFromWindow(IntPtr window, uint flags);
        [DllImport("user32")] private static extern bool ShowWindow(IntPtr window, int command);
        [DllImport("user32")] private static extern bool SetForegroundWindow(IntPtr window);
        [DllImport("user32")] private static extern bool SetWindowPos(IntPtr window, IntPtr after, int x, int y, int cx, int cy, uint flags);
        [StructLayout(LayoutKind.Sequential)]
        private struct WindowRect { internal int Left, Top, Right, Bottom; }
        [DllImport("user32")] private static extern bool GetWindowRect(IntPtr window, out WindowRect bounds);
        [DllImport("user32")] private static extern int GetWindowLong(IntPtr window, int index);
        [DllImport("user32")] private static extern IntPtr GetWindow(IntPtr window, uint relation);
        private delegate bool WindowCallback(IntPtr window, IntPtr unused);
        [DllImport("user32")] private static extern bool EnumThreadWindows(uint thread, WindowCallback callback, IntPtr unused);
        internal static IntPtr EnabledDialog(IntPtr owner)
        {
            IntPtr dialog = IntPtr.Zero;
            EnumThreadWindows(GetWindowThreadProcessId(owner, out _), (window, unused) =>
            {
                if (window == owner || !IsWindowVisible(window) || !IsWindowEnabled(window)) return true;
                for (var parent = GetWindow(window, 4); parent != IntPtr.Zero; parent = GetWindow(parent, 4)) // GW_OWNER
                    if (parent == owner) { dialog = window; return false; }
                return true;
            }, IntPtr.Zero);
            return dialog;
        }
        internal static void PresentWindow(IntPtr window, bool focus)
        {
            // The launcher's first-show hint can override Form.Show() while Form.Visible is already true.
            if (IsIconic(window)) ShowWindow(window, focus ? 9 : 4); // SW_RESTORE / SW_SHOWNOACTIVATE
            else if (!IsWindowVisible(window)) ShowWindow(window, focus ? 5 : 8); // SW_SHOW / SW_SHOWNA
            const int captionStyle = 0x00c00000;
            if ((GetWindowLong(window, -16) & captionStyle) == captionStyle && GetWindowRect(window, out var rect))
            {
                var bounds = Rectangle.FromLTRB(rect.Left, rect.Top, rect.Right, rect.Bottom);
                var caption = new Rectangle(bounds.Location, new Size(bounds.Width, Math.Min(bounds.Height, SystemInformation.CaptionHeight)));
                var area = Screen.FromRectangle(caption).WorkingArea;
                var reachable = Rectangle.Intersect(caption, area);
                if (reachable.Width < caption.Height || reachable.Height < Math.Max(1, caption.Height / 2))
                    SetWindowPos(window, IntPtr.Zero, area.Left + Math.Max(0, (area.Width - bounds.Width) / 2),
                        area.Top + Math.Max(0, (area.Height - bounds.Height) / 2), 0, 0, 0x15); // NOSIZE | NOZORDER | NOACTIVATE
            }
            if (focus && GetForegroundWindow() != window) SetForegroundWindow(window);
        }
        [DllImport("user32")] internal static extern bool PostMessage(IntPtr hwnd, uint message, IntPtr wParam, IntPtr lParam);
        [DllImport("user32")] private static extern short GetAsyncKeyState(int key);
        [DllImport("user32")] private static extern uint GetClipboardSequenceNumber();
        [DllImport("user32")] private static extern bool IsClipboardFormatAvailable(uint format);
        [DllImport("user32", CharSet = CharSet.Unicode)] private static extern uint RegisterClipboardFormat(string format);
        private static readonly uint pngFormat = RegisterClipboardFormat("PNG");
        [DllImport("user32")] private static extern IntPtr GetClipboardOwner();
        [DllImport("user32")] private static extern bool OpenClipboard(IntPtr owner);
        [DllImport("user32")] private static extern bool CloseClipboard();
        [DllImport("user32")] private static extern IntPtr GetClipboardData(uint format);
        [DllImport("kernel32")] private static extern IntPtr GlobalLock(IntPtr memory);
        [DllImport("kernel32")] private static extern bool GlobalUnlock(IntPtr memory);
        [DllImport("user32")] private static extern uint GetWindowThreadProcessId(IntPtr hwnd, out uint pid);
        [StructLayout(LayoutKind.Sequential)]
        private struct GuiInfo
        {
            public int Size, Flags;
            public IntPtr Active, Focus, Capture, Menu, Move, Caret;
            public int Left, Top, Right, Bottom;
        }
        [DllImport("user32")] private static extern bool GetGUIThreadInfo(uint thread, ref GuiInfo info);
        internal static IntPtr FocusedControl(IntPtr window)
        {
            var info = new GuiInfo { Size = Marshal.SizeOf(typeof(GuiInfo)) };
            return GetGUIThreadInfo(GetWindowThreadProcessId(window, out _), ref info) ? info.Focus : IntPtr.Zero;
        }
        [DllImport("user32", SetLastError = true)] private static extern uint SendInput(uint count, Input[] inputs, int size);

        [StructLayout(LayoutKind.Sequential)]
        private struct Mouse
        {
            public int X, Y; public uint Data, Flags, Time; public UIntPtr Extra;
        }
        [StructLayout(LayoutKind.Sequential)]
        private struct Keyboard
        {
            public ushort Key, Scan; public uint Flags, Time; public UIntPtr Extra;
        }
        [StructLayout(LayoutKind.Explicit)]
        private struct InputData
        {
            [FieldOffset(0)] public Mouse Mouse; [FieldOffset(0)] public Keyboard Keyboard;
        }
        [StructLayout(LayoutKind.Sequential)]
        private struct Input
        {
            public uint Type; public InputData Data;
        }
        private static Input Key(ushort key, bool up) => new Input { Type = 1, Data = new InputData { Keyboard = new Keyboard { Key = key, Flags = up ? 2u : 0u } } };

        private static string ReadAutomation(IntPtr origin, IntPtr focus)
        {
            if (GetForegroundWindow() != origin)
                return "";
            try
            {
                string Read(AutomationElement element)
                {
                    if (element == null)
                        return "";
                    if (element.Current.IsPassword)
                        throw new InvalidOperationException("密码框不提供可翻译选区。");
                    if (!element.TryGetCurrentPattern(TextPattern.Pattern, out var pattern) || ((TextPattern)pattern).SupportedTextSelection == SupportedTextSelection.None)
                        return "";
                    return string.Join(Environment.NewLine, ((TextPattern)pattern).GetSelection().Select(r => r.GetText(-1))).Trim();
                }
                string selected = focus != IntPtr.Zero ? Read(AutomationElement.FromHandle(focus)) : "";
                if (selected.Length == 0)
                    selected = Read(AutomationElement.FocusedElement);
                return GetForegroundWindow() == origin ? selected : "";
            }
            catch (ElementNotAvailableException) { }
            catch (COMException) { }
            return "";
        }
        internal static DataObject Snapshot()
        {
            var data = Clipboard.GetDataObject();
            var snapshot = new DataObject();
            if (data == null)
                return snapshot;
            try
            {
                foreach (string format in data.GetFormats(false))
                {
                    object value = data.GetData(format, false);
                    if (value is MemoryStream stream)
                        value = new MemoryStream(stream.ToArray());
                    else if (value is Image image)
                        value = new Bitmap(image);
                    else if (!(value is string || value is string[] || value is byte[] || value is System.Collections.Specialized.StringCollection))
                        throw new InvalidOperationException("此应用需复制取词，当前剪贴板含专用格式。请复制选区后使用剪贴板翻译。");
                    snapshot.SetData(format, false, value);
                }
                return snapshot;
            }
            catch { ReleaseSnapshot(snapshot); throw; }
        }
        internal static void ReleaseSnapshot(DataObject saved)
        {
            foreach (var format in saved.GetFormats(false))
                (saved.GetData(format, false) as IDisposable)?.Dispose();
        }
        private static readonly SemaphoreSlim copyInProgress = new SemaphoreSlim(1, 1);
        internal static string SelectionTracePath;
        private static Task<T> OnSta<T>(Func<T> action)
        {
            var done = new TaskCompletionSource<T>(TaskCreationOptions.RunContinuationsAsynchronously);
            var thread = new Thread(() =>
            {
                try
                {
                    done.TrySetResult(action());
                }
                catch (Exception ex) { done.TrySetException(ex); }
            })
            {
                IsBackground = true,
                Name = "Shiyi clipboard"
            };
            thread.SetApartmentState(ApartmentState.STA);
            thread.Start();
            return done.Task;
        }
        internal static async Task<string> Selected(IntPtr origin, IntPtr focus, CancellationToken token)
        {
            if (origin == IntPtr.Zero)
                throw new InvalidOperationException("未找到选区所在窗口，请在原应用选中文字后重试。");
            string value = await Task.Run(() => ReadAutomation(origin, focus), token);
            token.ThrowIfCancellationRequested();
            if (!string.IsNullOrWhiteSpace(value))
                return value;
            return await ClipboardTask(() => CopySelection(origin, token), token).ConfigureAwait(false);
        }
        internal static async Task<T> ClipboardTask<T>(Func<T> action, CancellationToken token)
        {
            await copyInProgress.WaitAsync(token).ConfigureAwait(false);
            try
            {
                return await OnSta(() => { token.ThrowIfCancellationRequested(); return action(); }).ConfigureAwait(false);
            }
            finally { copyInProgress.Release(); }
        }
        private static string CopySelection(IntPtr origin, CancellationToken token)
        {
            var timer = Stopwatch.StartNew();
            while (new[] { 16, 17, 18, 91, 92 }.Any(k => (GetAsyncKeyState(k) & 0x8000) != 0))
            {
                if (timer.ElapsedMilliseconds > 2500)
                    throw new InvalidOperationException("请松开快捷键后重试。");
                token.ThrowIfCancellationRequested();
                Thread.Sleep(12);
            }
            IntPtr current = GetForegroundWindow();
            if (current != origin)
            {
                GetWindowThreadProcessId(origin, out uint originalPid);
                GetWindowThreadProcessId(current, out uint currentPid);
                if (SelectionTracePath != null)
                    File.WriteAllText(SelectionTracePath, $"focusChanged=True sameProcess={currentPid == originalPid} editorActive={currentPid == Process.GetCurrentProcess().Id} origin={origin} foreground={current}");
                throw new InvalidOperationException("前台窗口已切换，请重新选中文字。");
            }
            uint before = GetClipboardSequenceNumber();
            var saved = Snapshot();
            uint observed = before, readSequence = before, sourcePid;
            GetWindowThreadProcessId(origin, out sourcePid);
            try
            {
                if (before != GetClipboardSequenceNumber())
                    throw new InvalidOperationException("剪贴板正在更新，请再次取词。");
                token.ThrowIfCancellationRequested();
                var keys = new[] { Key(17, false), Key(67, false), Key(67, true), Key(17, true) };
                if (SendInput(4, keys, Marshal.SizeOf(typeof(Input))) != 4)
                    throw new InvalidOperationException("来源窗口未接受复制操作。");
                timer.Restart();
                while (timer.ElapsedMilliseconds < 1000)
                {
                    Thread.Sleep(12);
                    uint sequence = GetClipboardSequenceNumber();
                    if (sequence == before || sequence != observed)
                    {
                        observed = sequence;
                        continue;
                    }
                    if (!OpenClipboard(IntPtr.Zero))
                        continue;
                    try
                    {
                        GetWindowThreadProcessId(GetClipboardOwner(), out uint owner);
                        if (owner != sourcePid || GetClipboardSequenceNumber() != sequence)
                            continue;
                        IntPtr memory = GetClipboardData(13); // CF_UNICODETEXT may be rendered on first access.
                        readSequence = GetClipboardSequenceNumber();
                        if (memory == IntPtr.Zero)
                            continue;
                        IntPtr ptr = GlobalLock(memory);
                        if (ptr == IntPtr.Zero)
                            continue;
                        try
                        {
                            string value = Marshal.PtrToStringUni(ptr);
                            token.ThrowIfCancellationRequested();
                            if (string.IsNullOrWhiteSpace(value))
                                throw new InvalidOperationException("选区中没有文字。");
                            return value;
                        }
                        finally { GlobalUnlock(memory); }
                    }
                    finally { CloseClipboard(); }
                }
                throw new InvalidOperationException("未读取到此窗口的新选区。");
            }
            finally
            {
                uint atRestore = GetClipboardSequenceNumber();
                GetWindowThreadProcessId(GetClipboardOwner(), out uint owner);
                bool restore = readSequence != before && atRestore == readSequence && owner == sourcePid;
                try
                {
                    if (restore)
                    {
                        if (saved.GetFormats(false).Length == 0)
                            Clipboard.Clear();
                        else
                            Clipboard.SetDataObject(saved, true, 3, 20);
                    }
                    if (SelectionTracePath != null)
                        File.WriteAllText(SelectionTracePath, $"before={before} copy={observed} read={readSequence} restore={atRestore} restored={restore} ownerMatched={owner == sourcePid}");
                }
                finally { ReleaseSnapshot(saved); }
            }
        }
        internal static bool ClipboardHasPicture()
        {
            return IsClipboardFormatAvailable(2) || IsClipboardFormatAvailable(8) || IsClipboardFormatAvailable(17)
                || IsClipboardFormatAvailable(15) || IsClipboardFormatAvailable(pngFormat);
        }
        internal sealed class ClipboardContent : IDisposable
        {
            internal string FilePath, Text;
            internal Bitmap Picture;
            public void Dispose() => Picture?.Dispose();
        }
        internal static ClipboardContent ReadClipboard()
        {
            var data = Clipboard.GetDataObject();
            if (data == null) return new ClipboardContent();
            if (data.GetDataPresent(DataFormats.FileDrop) && data.GetData(DataFormats.FileDrop) is string[] paths && paths.Length > 0)
                return new ClipboardContent { FilePath = paths[0] };
            if (data.GetDataPresent("PNG") && data.GetData("PNG") is Stream stream)
            {
                if (stream.CanSeek)
                    stream.Position = 0;
                using (var image = Image.FromStream(stream))
                    return new ClipboardContent { Picture = new Bitmap(image) };
            }
            if (data.GetDataPresent(DataFormats.Bitmap) && data.GetData(DataFormats.Bitmap) is Bitmap bitmap)
                return new ClipboardContent { Picture = new Bitmap(bitmap) };
            return new ClipboardContent { Text = data.GetData(DataFormats.UnicodeText) as string };
        }
    }

}
