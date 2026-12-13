using System;
using System.Collections.Generic;
using System.Drawing;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using System.Threading;
using System.Windows.Forms;
using Shiyi;

internal static partial class DesktopChecks
{
    [DllImport("user32")] private static extern uint GetDpiForWindow(IntPtr handle);
    [DllImport("user32")] private static extern bool GetCaretPos(out Point point);
    private static IEnumerable<Control> Contents(Control container)
    {
        foreach (Control child in container.Controls)
        {
            yield return child;
            foreach (var nested in Contents(child)) yield return nested;
        }
    }
    private static Button ActionButton(Control form, string caption) =>
        Contents(form).OfType<Button>().Single(b => b.Visible && b.Text == caption);
    private static T Field<T>(Control form, string name) where T : Control =>
        Contents(form).OfType<T>().Single(c => c.Visible && c.AccessibleName == name);
    private static Panel SettingsPage(Form form, string caption)
    {
        ActionButton(form, caption).PerformClick();
        Application.DoEvents();
        return Field<Panel>(form, caption);
    }
    private static void OpenSettings(MainWindow main, Action<SettingsWindow> exercise)
    {
        Exception failure = null;
        bool visited = false;
        main.BeginInvoke((Action)(() =>
        {
            var form = Application.OpenForms.OfType<SettingsWindow>().Single();
            try { exercise(form); visited = true; }
            catch (Exception ex) { failure = ex; }
            finally { if (form.DialogResult == DialogResult.None) form.Close(); }
        }));
        ActionButton(main, "设置").PerformClick();
        if (failure != null) System.Runtime.ExceptionServices.ExceptionDispatchInfo.Capture(failure).Throw();
        AssertLayout(visited, "settings did not open from the editor");
    }
    private static bool LayoutItem(Control c) => c.Visible && (c is ButtonBase || c is ComboBox || c is TextBoxBase || c is Label);
    private static Rectangle ScreenBounds(Control c) => c.RectangleToScreen(c.ClientRectangle);
    private static Rectangle VisibleBounds(Control c)
    {
        var rect = ScreenBounds(c);
        for (var parent = c.Parent; parent != null; parent = parent.Parent)
            rect.Intersect(ScreenBounds(parent));
        return rect;
    }
    private static void AssertLayout(bool ok, string detail)
    {
        if (!ok) throw new InvalidOperationException(detail);
    }
    private static void PreviewSettings(Form form, string path, string[] categories, string current)
    {
        Preview(form.Handle, path);
        if (SystemInformation.HighContrast) return;
        using (var bitmap = new Bitmap(path))
        {
            foreach (string name in categories)
            {
                var button = ActionButton(form, name);
                var clearSpace = new Point(button.Width - button.DeviceDpi / 8, button.Height / 2);
                var p = form.PointToClient(button.PointToScreen(clearSpace));
                var pixel = bitmap.GetPixel(p.X, p.Y);
                bool Near(Color color) => Math.Abs(pixel.R - color.R) <= 5 && Math.Abs(pixel.G - color.G) <= 5 && Math.Abs(pixel.B - color.B) <= 5;
                AssertLayout(name == current ? Near(Ui.Selected) : Near(Ui.Binding) || Near(Ui.ResultBand),
                    "stale sidebar paint on " + name + " while viewing " + current);
            }
        }
    }
    private static void Describe(Form form, string stage)
    {
        var items = Contents(form).Where(LayoutItem).ToArray();
        var bounds = items.Select(VisibleBounds).ToArray();
        for (int i = 0; i < items.Length; i++)
        {
            var item = items[i];
            if (item is CommandButton)
                AssertLayout(item.Width >= item.PreferredSize.Width - 2, stage + " button clipped: " + item.Text +
                    " width=" + item.Width + " preferred=" + item.PreferredSize.Width + " available=" + item.Parent.Width);
            if (form is MainWindow || item is CommandButton command && (command.Current || command.Text == "保存" || command.Text == "关闭"))
                AssertLayout(bounds[i].Size == item.ClientSize, stage + " control outside viewport: " + (item.AccessibleName ?? item.Text)
                    + " client=" + ScreenBounds(item) + " visible=" + bounds[i] + " parent=" + ScreenBounds(item.Parent));
            if (item is Label label && !label.AutoEllipsis && label.Text.Length > 0)
                AssertLayout(label.GetPreferredSize(new Size(label.Width, 0)).Height <= label.Height + 1, stage + " label clipped: " + label.Text);
            for (int j = i + 1; j < items.Length; j++)
            {
                var hit = Rectangle.Intersect(bounds[i], bounds[j]);
                AssertLayout(hit.Width <= 1 || hit.Height <= 1, stage + " overlap: " + item.Text + " / " + items[j].Text);
            }
        }
        foreach (var fields in Contents(form).OfType<Fields>().Where(f => f.Visible))
        {
            var rows = fields.Controls.Cast<Control>().Where(c => c.Visible).GroupBy(fields.GetRow).OrderBy(g => g.Key);
            int bottom = 0;
            foreach (var row in rows)
            {
                AssertLayout(row.Min(c => c.Top) >= bottom, stage + " field rows overlap: " + row.Key);
                bottom = row.Max(c => c.Bottom);
            }
        }
        Console.WriteLine($"LAYOUT {stage} dpi={GetDpiForWindow(form.Handle)} client={form.ClientSize} controls={items.Length} overlaps=0");
    }
    private static void ScrollPage(Form form, Panel page, string stage)
    {
        var save = ActionButton(form, "保存");
        var footer = VisibleBounds(save);
        AssertLayout(!page.HorizontalScroll.Visible, stage + " has horizontal overflow");
        if (!page.VerticalScroll.Visible) return;
        page.AutoScrollPosition = new Point(0, page.VerticalScroll.Maximum);
        Application.DoEvents();
        var last = Contents(page).Where(LayoutItem).OrderByDescending(c => ScreenBounds(c).Bottom).First();
        AssertLayout(VisibleBounds(last) == ScreenBounds(last), stage + " last item unreachable: " + last.Text);
        AssertLayout(VisibleBounds(save) == footer && footer.Size == save.ClientSize, stage + " footer moved with content");
        Describe(form, stage + "-bottom");
        page.AutoScrollPosition = Point.Empty;
    }
    internal static int Layout(string root, string desktop, bool logical96)
    {
        DesktopIsolation.VerifyHidden(desktop);
        Application.EnableVisualStyles();
        Application.SetCompatibleTextRenderingDefault(false);
        SetThreadDpiAwarenessContext((IntPtr)(logical96 ? -1 : -4));
        string dest = Path.GetFullPath(Path.Combine(AppDomain.CurrentDomain.BaseDirectory, logical96 ? "../../../../layout-96" : "../../../../layout"));
        Directory.CreateDirectory(dest);
        var store = new Store(root);
        var options = new Options();
        foreach (var action in HotkeyWindow.Actions) options.Hotkeys[action] = "";
        const string original = "The meeting has moved to Thursday morning.\r\nPlease bring the latest drawings.";
        const string translated = "会议已改到周四上午。\r\n请带上最新版图纸。";
        options.Terms.Add(new Term { From = "en", Original = original, To = "zh-CN", Translation = translated });
        var passage = new Term
        {
            From = "en", To = "zh-CN",
            Original = "The riverside path reopens on Saturday. The new footbridge links the library to the old railway station, cutting the walk to ten minutes.\r\n\r\n" +
                "Cyclists can use the lower path. On market days, please leave your bike at the north entrance and walk across the square.",
            Translation = "滨河步道将于周六重新开放。新建的人行桥连接图书馆和老火车站，两地之间的步行时间缩短至十分钟。\r\n\r\n" +
                "骑车的市民可以走下层步道。逢集市开放日，请将自行车停在北门，步行穿过广场。"
        };
        options.Terms.Add(passage);
        store.Save(options);
        using (var signal = new EventWaitHandle(false, EventResetMode.AutoReset))
        using (var app = new DesktopApp(store, signal, false, new LoginStartup(Application.ExecutablePath, root, "layout")))
        {
            var main = Application.OpenForms.OfType<MainWindow>().Single();
            Exception failure = null;
            main.BeginInvoke((Action)(() =>
            {
                try { VerifyLayout(main, store, logical96, dest, original, translated, passage); }
                catch (Exception ex) { failure = ex; }
                finally { app.Quit(); }
            }));
            Application.Run(app);
            if (failure != null) System.Runtime.ExceptionServices.ExceptionDispatchInfo.Capture(failure).Throw();
        }
        return 0;
    }
    private static void CheckCapture(MainWindow main)
    {
        // An inactive desktop has no screen DC. Substitute only the pixel source and exercise the real modal picker.
        int frames = 0, overlays = 0;
        bool hidden = true, select = false;
        var color = Color.FromArgb(33, 93, 168);
        void DrawFrame(Graphics g, Rectangle bounds)
        {
            hidden &= !main.Visible && !IsWindowVisible(main.Handle);
            frames++;
            g.Clear(color);
            main.BeginInvoke((Action)(() =>
            {
                var overlay = Application.OpenForms.OfType<CaptureOverlay>().Single();
                hidden &= !IsWindowVisible(main.Handle);
                overlays++;
                if (select)
                {
                    Desktop.PostMessage(overlay.Handle, 0x0201, (IntPtr)1, (IntPtr)((20 << 16) | 10));
                    Desktop.PostMessage(overlay.Handle, 0x0202, IntPtr.Zero, (IntPtr)((50 << 16) | 60));
                }
                else Desktop.PostMessage(overlay.Handle, 0x0100, (IntPtr)Keys.Escape, (IntPtr)1);
            }));
        }
        main.CopyScreen = DrawFrame;
        try
        {
            ActionButton(main, "截图").PerformClick();
            AssertLayout(main.Visible && Field<Label>(main, "任务状态").Text == "已取消截图" && frames == 1 && overlays == 1 && hidden,
                "button capture should hide before the frame and restore the editor after Escape");
            CloseToTray(main.Handle);
            main.Dispatch("Capture", "快捷键/Capture");
            AssertLayout(!main.Visible && frames == 2 && overlays == 2 && hidden, "capture canceled from tray should stay in tray");
            main.Dispatch("Open", "打开");
            select = true;
            using (var crop = CaptureOverlay.Pick(main, DrawFrame, _ => { }))
                AssertLayout(hidden && crop != null && crop.Size == new Size(50, 30) && crop.GetPixel(20, 10).ToArgb() == color.ToArgb(),
                    "selected pixels must come from the unshaded frame");
            main.Dispatch("Open", "打开");
            Console.WriteLine("CAPTURE button=restored tray=hidden crop=50x30 source=synthetic");
        }
        finally { main.CopyScreen = CaptureOverlay.CopyScreen; }
    }
    private static void VerifyLayout(MainWindow main, Store store, bool logical96, string dest, string original, string translated, Term passage)
    {
        AssertLayout(!logical96 || GetDpiForWindow(main.Handle) == 96, "96 DPI fixture is not at 96 DPI");
        var input = (TextBox)Contents(main).Single(c => c.Name == "SourceText");
        var output = (TextBox)Contents(main).Single(c => c.Name == "TranslatedText");
        var source = Field<LanguageBox>(main, "源语言");
        var target = Field<LanguageBox>(main, "目标语言");
        var submit = ActionButton(main, "翻译");
        var copy = ActionButton(main, "复制译文");
        AssertLayout(!copy.Enabled && input.TextLength == 0 && output.TextLength == 0, "empty editor contains hint text");
        input.Focus();
        var empty = Path.Combine(dest, "empty.png");
        Preview(main.Handle, empty);
        if (!GetCaretPos(out var caret)) throw new InvalidOperationException("missing input caret");
        var origin = main.PointToClient(input.PointToScreen(Point.Empty));
        using (var bitmap = new Bitmap(empty))
        {
            int x = 0;
            while (x < input.Width && !Enumerable.Range(0, input.Font.Height).Any(y =>
                (x < caret.X || x >= caret.X + SystemInformation.CaretWidth) && bitmap.GetPixel(origin.X + x, origin.Y + y).GetBrightness() < 0.7f)) x++;
            Console.WriteLine($"HINT dpi={input.DeviceDpi} caret={caret} firstInk={x} gap={x-caret.X} caretWidth={SystemInformation.CaretWidth}");
            AssertLayout(x > caret.X + SystemInformation.CaretWidth && x < input.Font.Height, "input hint must start just after the caret");
        }
        var speech = Field<Button>(main, "朗读原文");
        if (!SystemInformation.HighContrast)
        {
            // Inspect on the UI thread before the inactive desktop reports a mouse leave.
            using (var buttonImage = new Bitmap(speech.Width, speech.Height))
            {
                int FillAfter(uint message, int key, int point)
                {
                    SendMessageTimeout(speech.Handle, message, (IntPtr)key, (IntPtr)point, 2, 1000, out _);
                    speech.DrawToBitmap(buttonImage, speech.ClientRectangle);
                    return buttonImage.GetPixel(speech.Width / 2, 4).ToArgb();
                }
                int hover = FillAfter(0x0200, 0, 0x000a000a);
                int pressed = FillAfter(0x0100, (int)Keys.Space, 1);
                Desktop.PostMessage(speech.Handle, 0x0101, (IntPtr)Keys.Space, (IntPtr)1);
                Desktop.PostMessage(speech.Handle, 0x02a3, IntPtr.Zero, IntPtr.Zero);
                Checks.Require(hover == Ui.ResultBand.ToArgb() && pressed == Ui.Selected.ToArgb(),
                    $"empty speech button hover and press colors {hover:x8} {pressed:x8}");
                Settle();
            }
        }
        if (!logical96) CheckCapture(main);
        input.Text = original;
        submit.PerformClick();
        Until(() => output.Text == translated, "layout sample translated");
        Preview(main.Handle, Path.Combine(dest, "main.png"));
        Describe(main, "editor");
        AssertLayout(copy.Enabled && source.Resolved == "en" && target.Resolved == "zh-CN"
            && Ui.Id(source) == "auto" && Ui.Id(target) == "pair", "automatic language selection and result");
        var first = main.PointToClient(input.PointToScreen(Point.Empty));
        var second = main.PointToClient(output.PointToScreen(Point.Empty));
        Console.WriteLine($"READING y={first.Y} height={input.ClientSize.Height} window={main.ClientSize.Height} font={input.Font.SizeInPoints:F1}");
        AssertLayout(first.Y == second.Y && input.Height == output.Height && first.Y * 5 <= main.ClientSize.Height,
            "first lines must align in top fifth of editor");
        AssertLayout(input.Height * 5 >= main.ClientSize.Height * 3 && input.Font.SizeInPoints >= 16 && input.Font.Equals(output.Font),
            "editor text area or font too small");
        AssertLayout(source.Width >= source.DeviceDpi * 3 / 2 && target.Width >= target.DeviceDpi * 3 / 2,
            "language selector shrank during DPI scaling");
        input.Text = passage.Original;
        submit.PerformClick();
        Until(() => output.Text == passage.Translation, "translated paragraphs");
        Preview(main.Handle, Path.Combine(dest, "passage.png"));
        main.Size = main.MinimumSize;
        Settle();
        Preview(main.Handle, Path.Combine(dest, "minimum.png"));
        foreach (var editor in new[] { input, output })
        {
            editor.Select(editor.TextLength, 0);
            editor.ScrollToCaret();
            int lastY = editor.GetPositionFromCharIndex(editor.TextLength - 1).Y;
            AssertLayout(lastY >= 0 && lastY < editor.ClientSize.Height, "last line out of reach: " + editor.Name);
        }
        input.Text = original;
        Describe(main, "editor-min");
        bool HasBar() => (GetWindowLong(input.Handle, -16) & 0x200000) != 0;
        AssertLayout(!HasBar(), "short text has a vertical scrollbar");
        input.Text = string.Concat(Enumerable.Repeat("long wrapped lines ", 400));
        AssertLayout(!copy.Enabled && source.Resolved == null && target.Resolved == null, "editing kept the last result");
        AssertLayout(HasBar(), "long wrapped text cannot scroll");
        Preview(main.Handle, Path.Combine(dest, "long.png"));
        input.Text = original;
        AssertLayout(!HasBar(), "vertical scrollbar stayed after shorter text");
        source.Focus();
        source.DroppedDown = true;
        AssertLayout(source.DroppedDown, "source language menu did not open");
        Desktop.PostMessage(source.Handle, 0x0100, (IntPtr)Keys.Down, (IntPtr)1);
        Desktop.PostMessage(source.Handle, 0x0100, (IntPtr)Keys.Enter, (IntPtr)1);
        Until(() => !source.DroppedDown && Ui.Id(source) == "zh-CN", "source selection via keyboard");
        AssertLayout(store.Load().Source == "zh-CN", "source language was not saved");
        Ui.Pick(source, "en");
        Ui.Pick(target, "zh-CN");
        submit.PerformClick();
        Until(() => output.Text == translated, "explicit languages");
        ActionButton(main, "互换").PerformClick();
        AssertLayout(input.Text == translated && output.Text == original && Ui.Id(source) == "zh-CN" && Ui.Id(target) == "en",
            "swap did not reverse texts and selectors");
        ActionButton(main, "互换").PerformClick();
        var record = ActionButton(main, "录音");
        record.Text = "结束录音";
        Preview(main.Handle, Path.Combine(dest, "recording.png"));
        Describe(main, "editor-recording-min");
        record.Text = "录音";
        speech.Text = "停止朗读";
        Describe(main, "editor-speaking-min");
        speech.Text = "朗读";
        OpenSettings(main, form =>
        {
            var normal = form.Size;
            var work = new Rectangle(0, 0, normal.Width, form.MinimumSize.Height + 24);
            Ui.FitWindow(form, work);
            AssertLayout(work.Contains(form.Bounds), "small work area hides part of the settings window");
            var captions = new[] { "翻译", "图像与语音", "术语", "快捷键", "存储与模型" };
            foreach (var size in new[] { normal, form.MinimumSize })
            {
                form.Size = size;
                foreach (string caption in captions)
                {
                    var page = SettingsPage(form, caption);
                    if (caption == "存储与模型")
                        Until(() => Contents(form).OfType<Label>().Any(l => l.Visible && l.Text == "存储用量已更新"), "storage usage shown");
                    string stage = caption + (size == normal ? "" : "-min");
                    Describe(form, stage);
                    if (size == normal) PreviewSettings(form, Path.Combine(dest, stage + ".png"), captions, caption);
                    ScrollPage(form, page, stage);
                }
            }
            var media = SettingsPage(form, "图像与语音");
            Ui.Pick(Field<ComboBox>(media, "识别引擎"), "tesseract");
            Ui.Pick(Field<ComboBox>(media, "转写引擎"), "whisper");
            Ui.Pick(Field<ComboBox>(media, "朗读引擎"), "azure");
            Field<TextBox>(media, "Azure 区域").Text = "eastasia";
            AssertLayout(Contents(media).OfType<Button>().Count(b => b.Visible && b.Text == "浏览") == 4, "local path pickers missing");
            Describe(form, "local-media-min");
            ScrollPage(form, media, "local-media-min");
            Ui.Pick(Field<ComboBox>(media, "朗读引擎"), "http");
            AssertLayout(!Contents(media).Any(c => c.Visible && c.AccessibleName == "Azure 区域"), "inactive Azure fields visible");
            Ui.Pick(Field<ComboBox>(media, "识别引擎"), "http");
            Ui.Pick(Field<ComboBox>(media, "转写引擎"), "http");
            Describe(form, "custom-media-min");
            ScrollPage(form, media, "custom-media-min");
            Ui.Pick(Field<ComboBox>(media, "转写引擎"), "azure");
            AssertLayout(Field<TextBox>(media, "Azure 区域").Text == "eastasia", "switching services lost Azure settings");
            foreach (string name in new[] { "识别引擎", "转写引擎", "朗读引擎" })
                Ui.Pick(Field<ComboBox>(media, name), "windows");
            var translation = SettingsPage(form, "翻译");
            var engine = Field<ComboBox>(translation, "翻译引擎");
            engine.Focus();
            engine.DroppedDown = true;
            AssertLayout(engine.DroppedDown && engine.ItemHeight >= Math.Ceiling(engine.Font.GetHeight(engine.DeviceDpi)),
                "native service list opens with room for its font");
            Desktop.PostMessage(engine.Handle, 0x0100, (IntPtr)Keys.Down, (IntPtr)1);
            Desktop.PostMessage(engine.Handle, 0x0100, (IntPtr)Keys.Enter, (IntPtr)1);
            Until(() => !engine.DroppedDown && Ui.Id(engine) == "libre", "keyboard selects an item in the themed service list");
            Ui.Pick(engine, "llm");
            Describe(form, "llm-min");
            ScrollPage(form, translation, "llm-min");
            form.Size = normal;
            Field<TextBox>(form, "补充指令").Text = "工程图纸中的术语沿用原文。";
            Ui.Pick(engine, "memory");
            Ui.Pick(engine, "llm");
            AssertLayout(Field<TextBox>(form, "补充指令").Text.Contains("工程图纸"), "engine switch lost the prompt draft");
            Describe(form, "llm");
            Preview(form.Handle, Path.Combine(dest, "llm.png"));
            var nav = ActionButton(form, "翻译");
            nav.Focus();
            Desktop.PostMessage(nav.Handle, 0x0100, (IntPtr)Keys.Down, IntPtr.Zero);
            Until(() => media.Visible, "keyboard navigation");
            ActionButton(form, "保存").PerformClick();
            var saved = store.Load();
            AssertLayout(saved.Translator == "llm" && saved.Prompt.Contains("工程图纸"),
                "save did not persist engine and prompt: " + string.Join(" ", Contents(form).OfType<Label>().Where(l => l.Visible).Select(l => l.Text)));
        });
        OpenSettings(main, form =>
        {
            Field<TextBox>(form, "补充指令").Text = "discard draft";
            ActionButton(form, "关闭").PerformClick();
            AssertLayout(store.Load().Prompt.Contains("工程图纸"), "closing settings persisted an unsaved draft");
        });
        Contents(main).OfType<CheckBox>().Single(c => c.Visible && c.Text == "衔接上下文").Checked = true;
        Describe(main, "editor-context-min");
        Preview(main.Handle, Path.Combine(dest, "context.png"));
    }
}
