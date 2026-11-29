using System;
using System.Collections.Generic;
using System.Linq;
using System.Runtime.InteropServices;
using System.Windows.Forms;

namespace Shiyi
{
    internal sealed class HotkeyWindow : NativeWindow, IDisposable
    {
        [DllImport("user32", SetLastError = true)] private static extern bool RegisterHotKey(IntPtr hwnd, int id, uint modifiers, uint key);
        [DllImport("user32")] private static extern bool UnregisterHotKey(IntPtr hwnd, int id);
        internal static readonly string[] Actions = { "Open", "Selection", "Clipboard", "Capture" };
        internal static readonly string[] Labels = { "打开窗口", "翻译选区", "翻译剪贴板", "截图翻译" };
        internal const uint Wake = 0x8000 + 19;
        private const int AlreadyRegistered = 1409;
        private const Keys ThreeModifiers = Keys.Control | Keys.Alt | Keys.Shift;
        private static readonly Keys[] FunctionKeys = { Keys.F8, Keys.F9, Keys.F10, Keys.F11, Keys.F7, Keys.F6, Keys.F5, Keys.F4, Keys.F3, Keys.F2, Keys.F1 };
        private Dictionary<int, Binding> bound = new Dictionary<int, Binding>();
        internal event Action<string, bool> Trigger;
        internal string Notice { get; private set; } = "";
        internal string Report { get; private set; } = "";
        private sealed class Binding
        {
            internal int Index, Id;
            internal Keys Chord;
        }
        internal HotkeyWindow()
        {
            CreateHandle(new CreateParams { Caption = "Shiyi.Hotkeys", Parent = new IntPtr(-3) });
        }
        internal static Keys Parse(string text)
        {
            var chord = (Keys)new KeysConverter().ConvertFromInvariantString(text.Trim());
            var key = chord & Keys.KeyCode;
            if (Modifiers(chord) == 0 || key == Keys.None || key > (Keys)255 ||
                key == Keys.ControlKey || key == Keys.Menu || key == Keys.ShiftKey || key == Keys.LWin || key == Keys.RWin ||
                (key >= Keys.LShiftKey && key <= Keys.RMenu))
                throw new ArgumentException("请输入带修饰键的组合，例如 Ctrl+Alt+S。");
            return chord;
        }
        private static uint Modifiers(Keys chord) =>
            ((chord & Keys.Alt) != 0 ? 1u : 0) | ((chord & Keys.Control) != 0 ? 2u : 0) | ((chord & Keys.Shift) != 0 ? 4u : 0);
        internal static int MessageKeys(Keys chord) => ((int)(chord & Keys.KeyCode) << 16) | (int)Modifiers(chord);
        private static string Display(Keys chord) =>
            ((chord & Keys.Control) != 0 ? "Ctrl+" : "") + ((chord & Keys.Alt) != 0 ? "Alt+" : "") +
            ((chord & Keys.Shift) != 0 ? "Shift+" : "") + new KeysConverter().ConvertToInvariantString(chord & Keys.KeyCode);
        internal string Assigned(string action)
        {
            var binding = bound.Values.FirstOrDefault(b => Actions[b.Index] == action);
            return binding == null ? "" : Display(binding.Chord);
        }
        private static IEnumerable<Keys> Alternatives(Keys requested, int index)
        {
            yield return ThreeModifiers | (requested & Keys.KeyCode);
            for (int i = 0; i < FunctionKeys.Length; i++)
                yield return ThreeModifiers | FunctionKeys[(index + i) % FunctionKeys.Length];
        }
        // Reserve new keys while the previous set is still live. Only publish the new routes after saving succeeds.
        internal void Bind(Dictionary<string, string> requested, bool startup, Action<Dictionary<string, string>, bool> save)
        {
            var next = new Dictionary<int, Binding>();
            var acquired = new List<int>();
            var effective = new Dictionary<string, string>(requested);
            var preferred = new HashSet<Keys>();
            var chords = new Keys[Actions.Length];
            var details = new string[Actions.Length];
            var problems = new List<string>();
            var notices = new List<string>();
            bool changed = false;
            for (int i = 0; i < Actions.Length; i++)
            {
                if (!requested.TryGetValue(Actions[i], out var value) || string.IsNullOrWhiteSpace(value))
                {
                    details[i] = "已停用";
                    continue;
                }
                try
                {
                    var chord = Parse(value);
                    if (!preferred.Add(chord))
                        throw new ArgumentException("与前一项重复");
                    chords[i] = chord;
                }
                catch (Exception ex) when (ex is ArgumentException || ex is FormatException || ex is NotSupportedException)
                {
                    details[i] = value + " 未启用，格式无效或与其他项重复";
                    problems.Add(Labels[i] + " " + details[i]);
                }
            }
            Binding Acquire(int index, Keys chord, out int error)
            {
                error = 0;
                var existing = bound.Values.FirstOrDefault(b => b.Chord == chord);
                int id = existing?.Id ?? index + 1;
                if (existing == null)
                {
                    while (bound.ContainsKey(id) || next.ContainsKey(id)) id++;
                    if (!RegisterHotKey(Handle, id, Modifiers(chord) | 0x4000, (uint)(chord & Keys.KeyCode)))
                    {
                        error = Marshal.GetLastWin32Error();
                        return null;
                    }
                    acquired.Add(id);
                }
                return new Binding { Index = index, Id = id, Chord = chord };
            }
            try
            {
                for (int i = 0; i < Actions.Length; i++)
                {
                    if (chords[i] == Keys.None) continue;
                    var binding = Acquire(i, chords[i], out int error);
                    if (binding == null && error == AlreadyRegistered)
                    {
                        foreach (var candidate in Alternatives(chords[i], i).Distinct())
                        {
                            if (preferred.Contains(candidate) || next.Values.Any(b => b.Chord == candidate)) continue;
                            binding = Acquire(i, candidate, out error);
                            if (binding != null || error != AlreadyRegistered) break;
                        }
                    }
                    string original = requested[Actions[i]];
                    if (binding == null)
                    {
                        details[i] = original + " 未启用，Windows 错误 " + error;
                        problems.Add(Labels[i] + " " + details[i]);
                        continue;
                    }
                    next.Add(binding.Id, binding);
                    details[i] = Display(binding.Chord);
                    if (binding.Chord != chords[i])
                    {
                        effective[Actions[i]] = details[i];
                        changed = true;
                        notices.Add(Labels[i] + "已改用 " + details[i]);
                        details[i] += "（" + original + " 已被占用，Windows 1409）";
                    }
                }
                if (!startup && problems.Count > 0)
                    throw new InvalidOperationException(string.Join("，", problems));
                save?.Invoke(effective, changed);
            }
            catch
            {
                foreach (int id in acquired) UnregisterHotKey(Handle, id);
                throw;
            }
            foreach (int id in bound.Keys.Where(id => !next.ContainsKey(id)))
                UnregisterHotKey(Handle, id);
            bound = next;
            Notice = string.Join("，", notices.Concat(problems));
            Report = string.Join(Environment.NewLine, Labels.Select((label, i) => label + "　" + details[i]));
        }
        protected override void WndProc(ref Message m)
        {
            if (m.Msg == 0x0312 && bound.TryGetValue(m.WParam.ToInt32(), out var binding) &&
                (m.LParam.ToInt64() & 0xffff000fL) == MessageKeys(binding.Chord))
                Trigger?.Invoke(Actions[binding.Index], true);
            else if (m.Msg == Wake)
                Trigger?.Invoke("Open", false);
            else
                base.WndProc(ref m);
        }
        public void Dispose()
        {
            foreach (int id in bound.Keys) UnregisterHotKey(Handle, id);
            DestroyHandle();
        }
    }
}
