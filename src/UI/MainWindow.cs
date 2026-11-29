using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Drawing;
using System.Drawing.Imaging;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using System.Threading;
using System.Threading.Tasks;
using System.Windows.Forms;

namespace Shiyi
{
    internal sealed class EntryBox : TextBox
    {
        internal Action PastePicture;
        [DllImport("user32")] private static extern IntPtr SendMessage(IntPtr window, int message, IntPtr w, IntPtr l);
        [DllImport("user32")] private static extern bool ShowScrollBar(IntPtr window, int bar, bool show);
        private bool? scrollVisible;
        private void FitScrollBar()
        {
            if (!IsHandleCreated || !Multiline || ClientSize.Height < 1) return;
            int lines = (int)SendMessage(Handle, 0x00ba, IntPtr.Zero, IntPtr.Zero); // EM_GETLINECOUNT includes wrapped lines.
            bool needed = lines > Math.Max(1, (int)(ClientSize.Height / Font.GetHeight(DeviceDpi)));
            if (scrollVisible == needed) return;
            scrollVisible = needed;
            ShowScrollBar(Handle, 1, needed);
        }
        protected override void OnHandleCreated(EventArgs e) { base.OnHandleCreated(e); scrollVisible = null; FitScrollBar(); }
        protected override void OnSizeChanged(EventArgs e) { base.OnSizeChanged(e); FitScrollBar(); }
        protected override void OnTextChanged(EventArgs e) { base.OnTextChanged(e); FitScrollBar(); }
        protected override void WndProc(ref Message m)
        {
            if (m.Msg == 0x0302 && PastePicture != null && Desktop.ClipboardHasPicture())
            {
                PastePicture?.Invoke();
                return;
            }
            base.WndProc(ref m);
        }
    }

    internal sealed class MainWindow : Form
    {
        private readonly DesktopApp app;
        private readonly EntryBox input = new EntryBox();
        private readonly TextBox output = new EntryBox();
        private readonly ComboBox source = Ui.Combo(), target = Ui.Combo();
        private readonly CheckBox context = new CheckBox { Text = "衔接上下文", AutoSize = true };
        private readonly Label status = Ui.Label("就绪", Ui.Small), provider = Ui.Label("", Ui.Small), srcLabel = Ui.Label("原文"), dstLabel = Ui.Label("译文");
        private readonly Button cancel, record, clearContext;
        private UiOperation active;
        private Button sourceSpeech, targetSpeech, reading;
        private TaskCompletionSource<bool> stopRecord;
        private Conversation session = new Conversation();
        private Result last;
        private bool binding, assigning, passive, presenting, overlay, shuttingDown, settingsOpen;
        private int activeJobs;
        private TaskCompletionSource<bool> idle;
        internal Task WhenIdle => activeJobs == 0 ? Task.CompletedTask :
            (idle ?? (idle = new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously))).Task;
        protected override bool ShowWithoutActivation => passive;
        internal MainWindow(DesktopApp app)
        {
            SuspendLayout();
            this.app = app;
            Text = "拾译";
            Name = "Shiyi.Main";
            Icon = app.Icon;
            StartPosition = FormStartPosition.CenterScreen;
            Font = Ui.Body;
            AutoScaleDimensions = new SizeF(96, 96);
            AutoScaleMode = AutoScaleMode.Dpi;
            ClientSize = new Size(900, 526);
            MinimumSize = new Size(716, 420);
            Load += (s, e) => Ui.FitWindow(this, Screen.FromControl(this).WorkingArea);
            BackColor = Ui.Paper;
            ForeColor = Ui.Ink;
            KeyPreview = true;
            var main = new TableLayoutPanel { Dock = DockStyle.Fill, Margin = Padding.Empty, RowCount = 5, ColumnCount = 1 };
            main.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
            main.RowStyles.Add(new RowStyle(SizeType.AutoSize));
            main.RowStyles.Add(new RowStyle(SizeType.AutoSize));
            main.RowStyles.Add(new RowStyle(SizeType.Percent, 100));
            main.RowStyles.Add(new RowStyle(SizeType.AutoSize));
            main.RowStyles.Add(new RowStyle(SizeType.AutoSize));
            Controls.Add(main);
            var header = Ui.Row();
            Ui.PaperBand(header, app.PaperGrain, DockStyle.Bottom);
            header.Padding = new Padding(20, 10, 14, 10);
            header.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
            header.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));
            var brand = Ui.Flow();
            var mark = new Label { Text = "文", TextAlign = ContentAlignment.MiddleCenter, Font = Ui.Section,
                ForeColor = Ui.Clay, BackColor = Ui.Sheet, Size = new Size(30, 30), Anchor = AnchorStyles.Left, Margin = new Padding(0, 0, 9, 0) };
            mark.Paint += (s, e) => ControlPaint.DrawBorder(e.Graphics, mark.ClientRectangle, Ui.Clay, ButtonBorderStyle.Solid);
            var name = Ui.Label("拾译", Ui.Title);
            name.Margin = Padding.Empty;
            brand.Controls.Add(mark);
            brand.Controls.Add(name);
            header.Controls.Add(brand, 0, 0);
            var account = Ui.Flow();
            provider.ForeColor = Ui.Muted;
            provider.Margin = new Padding(0, 0, 12, 0);
            provider.AccessibleName = "当前翻译引擎";
            account.Controls.Add(provider);
            account.Controls.Add(Ui.Button("设置", Settings, glyph: "\uE713"));
            header.Controls.Add(account, 1, 0);
            main.Controls.Add(header, 0, 0);
            var language = Ui.Row();
            language.Margin = new Padding(20, 12, 14, 10);
            language.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
            language.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));
            var selectors = Ui.Flow();
            source.Width = 119;
            target.Width = 125;
            source.AccessibleName = "源语言";
            target.AccessibleName = "目标语言";
            selectors.Controls.Add(Ui.Label("源语言", Ui.Small));
            selectors.Controls.Add(source);
            var swap = Ui.Button("互换", Swap, glyph: "\uE8AB", tone: ButtonTone.Quiet);
            swap.Margin = new Padding(7, 0, 10, 0);
            selectors.Controls.Add(swap);
            selectors.Controls.Add(Ui.Label("目标语言", Ui.Small));
            selectors.Controls.Add(target);
            language.Controls.Add(selectors, 0, 0);
            var history = Ui.Flow();
            context.Anchor = AnchorStyles.Left;
            context.Font = Ui.Small;
            clearContext = Ui.Button("清空前文", () => { session = new Conversation(); Status("已清空本次会话前文"); });
            history.Controls.Add(context);
            history.Controls.Add(clearContext);
            language.Controls.Add(history, 1, 0);
            main.Controls.Add(language, 0, 1);
            var panes = Ui.Row();
            panes.AutoSize = false;
            panes.Margin = new Padding(20, 0, 20, 0);
            panes.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 50));
            panes.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 50));
            panes.Controls.Add(Pane(true), 0, 0);
            panes.Controls.Add(Pane(false), 1, 0);
            main.Controls.Add(panes, 0, 2);
            var actions = Ui.Row();
            actions.Margin = new Padding(20, 12, 14, 0);
            actions.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
            actions.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));
            var tools = Ui.Flow();
            tools.Controls.Add(Ui.Button("粘贴翻译", ClipboardAction, glyph: "\uE77F"));
            tools.Controls.Add(Ui.Button("截图", () => CaptureRegion("主窗口/Capture"), glyph: "\uE722"));
            tools.Controls.Add(Ui.Button("打开文件", OpenFile, glyph: "\uE8E5"));
            record = Ui.Button("录音", Record, glyph: "\uE720");
            tools.Controls.Add(record);
            actions.Controls.Add(tools, 0, 0);
            var primary = Ui.Flow();
            cancel = Ui.Button("取消", () => { Cancel(); Status("已取消"); });
            cancel.Enabled = false;
            primary.Controls.Add(cancel);
            primary.Controls.Add(Ui.Button("翻译  Ctrl+Enter", TranslateInput, true, "\uE72A"));
            actions.Controls.Add(primary, 1, 0);
            main.Controls.Add(actions, 0, 3);
            status.AutoSize = true;
            status.Anchor = AnchorStyles.Left | AnchorStyles.Right;
            status.Margin = new Padding(21, 4, 20, 9);
            status.ForeColor = Ui.Muted;
            status.AutoEllipsis = true;
            status.AccessibleName = "任务状态";
            main.Controls.Add(status, 0, 4);
            source.SelectedIndexChanged += (s, e) => ChangeLanguage();
            target.SelectedIndexChanged += (s, e) => ChangeLanguage();
            context.CheckedChanged += (s, e) => ChangeLanguage();
            input.PastePicture = ClipboardAction;
            input.TextChanged += (s, e) => { if (!assigning) { Cancel(); last = null; output.Clear(); srcLabel.Text = "原文"; dstLabel.Text = "译文"; Status("就绪"); } };
            foreach (Control control in new Control[] { this, input, output })
            {
                control.AllowDrop = true;
                control.DragEnter += (s, e) => { if (e.Data.GetDataPresent(DataFormats.FileDrop) || e.Data.GetDataPresent(DataFormats.UnicodeText) || e.Data.GetDataPresent(DataFormats.Bitmap)) e.Effect = DragDropEffects.Copy; };
                control.DragDrop += (s, e) =>
                {
                    if (e.Data.GetData(DataFormats.FileDrop) is string[] files && files.Length > 0)
                        HandleFile(files[0]);
                    else if (e.Data.GetData(DataFormats.Bitmap) is Image img)
                        TranslateBitmap(new Bitmap(img));
                    else if (e.Data.GetData(DataFormats.UnicodeText) is string text)
                        TextAction(text);
                };
            }
            FormClosing += (s, e) =>
            {
                shuttingDown = true;
                Cancel();
            };
            Resize += (s, e) => { if (!presenting && WindowState == FormWindowState.Minimized) ToTray(); };
            ApplyOptions();
            ResumeLayout(true);
        }
        private Control Pane(bool left)
        {
            var frame = new Panel
            {
                Dock = DockStyle.Fill, Padding = new Padding(1), BackColor = Ui.Line,
                Margin = left ? new Padding(0, 0, 6, 0) : new Padding(6, 0, 0, 0)
            };
            var panel = new TableLayoutPanel
            {
                BackColor = left ? Ui.Sheet : Ui.ResultSheet,
                Dock = DockStyle.Fill,
                Padding = Padding.Empty,
                ColumnCount = 1,
                RowCount = 2,
                Margin = Padding.Empty
            };
            frame.Controls.Add(panel);
            panel.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
            panel.RowStyles.Add(new RowStyle(SizeType.AutoSize));
            panel.RowStyles.Add(new RowStyle(SizeType.Percent, 100));
            var head = Ui.Row();
            head.BackColor = left ? Ui.SourceBand : Ui.ResultBand;
            Ui.AddRule(head, DockStyle.Bottom);
            head.Padding = new Padding(13, 5, 4, 5);
            head.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
            head.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));
            var title = left ? srcLabel : dstLabel;
            title.Font = Ui.Section;
            title.ForeColor = left ? Ui.Ink : Ui.Accent;
            title.AutoSize = true;
            title.Anchor = AnchorStyles.Left | AnchorStyles.Right;
            title.AutoEllipsis = true;
            title.Margin = Padding.Empty;
            head.Controls.Add(title, 0, 0);
            var buttons = Ui.Flow();
            if (!left)
                buttons.Controls.Add(Ui.Button("复制", CopyOutput, glyph: "\uE8C8", tone: ButtonTone.Quiet));
            var speech = Ui.Button("朗读", () => Speak(left), glyph: "\uE767", tone: ButtonTone.Quiet);
            if (left) sourceSpeech = speech; else targetSpeech = speech;
            buttons.Controls.Add(speech);
            head.Controls.Add(buttons, 1, 0);
            panel.Controls.Add(head, 0, 0);
            TextBox box = left ? (TextBox)input : output;
            box.Multiline = true;
            box.AcceptsReturn = true;
            box.ReadOnly = !left;
            box.MaxLength = 0;
            box.BorderStyle = BorderStyle.None;
            box.Dock = DockStyle.Fill;
            box.Font = Ui.Editor;
            box.ForeColor = Ui.Ink;
            box.BackColor = panel.BackColor;
            box.ScrollBars = ScrollBars.Vertical;
            box.Margin = new Padding(15, 13, 6, 13);
            box.Name = left ? "SourceText" : "TranslatedText";
            box.AccessibleName = left ? "原文输入" : "译文结果";
            panel.Controls.Add(box, 0, 1);
            return frame;
        }
        internal void Status(string text)
        {
            if (!shuttingDown && !IsDisposed)
                status.Text = text;
        }
        private void TryUi(Action action)
        {
            try
            {
                action();
            }
            catch (Exception ex) { Status(ex.Message); }
        }
        private void ApplyOptions()
        {
            binding = true;
            try
            {
                source.Items.Clear();
                target.Items.Clear();
                source.Items.Add(new Choice("auto", "自动识别"));
                target.Items.Add(new Choice("pair", "中英互译"));
                foreach (string id in Languages.Names.Keys.Concat(Languages.Extras(app.Options.ExtraLanguages)).Concat(new[] { app.Options.Source, app.Options.Target })
                    .Where(s => s != "auto" && s != "pair").Distinct(StringComparer.OrdinalIgnoreCase))
                {
                    source.Items.Add(new Choice(id, Languages.Name(id)));
                    target.Items.Add(new Choice(id, Languages.Name(id)));
                }
                Ui.Pick(source, app.Options.Source);
                Ui.Pick(target, app.Options.Target);
                context.Visible = app.Options.HasContext;
                context.Checked = app.Options.UseContext && app.Options.HasContext;
                clearContext.Visible = context.Checked;
                provider.Text = Ui.TranslationChoices.First(x => x.Id == app.Options.Translator).Label;
            }
            finally { binding = false; }
        }
        private void ChangeLanguage()
        {
            if (binding)
                return;
            Cancel();
            var options = app.Options.Copy();
            options.Source = Ui.Id(source);
            options.Target = Ui.Id(target);
            if (options.HasContext)
                options.UseContext = context.Checked;
            TryUi(() => app.Save(options));
            session = new Conversation();
            last = null;
            output.Clear();
            srcLabel.Text = "原文";
            dstLabel.Text = "译文";
            ApplyOptions();
        }
        private void Swap()
        {
            string from = last?.From ?? (app.Options.Source == "auto" ? (input.TextLength == 0 ? "zh-CN" : Languages.Detect(input.Text)) : app.Options.Source);
            string to = last?.To ?? (app.Options.Target == "pair" ? (Languages.Base(from) == "zh" ? "en" : "zh-CN") : app.Options.Target);
            string old = input.Text, translated = output.Text;
            Cancel();
            TryUi(() =>
            {
                var o = app.Options.Copy();
                o.Source = to;
                o.Target = from;
                app.Save(o);
                ApplyOptions();
                session = new Conversation();
                if (translated.Length > 0)
                {
                    SetInput(translated);
                    output.Text = old;
                    last = new Result { From = to, To = from, Text = old };
                    srcLabel.Text = "原文 · " + Languages.Name(to);
                    dstLabel.Text = "译文 · " + Languages.Name(from);
                }
                else
                    last = null;
                Status("已交换语言方向");
            });
        }
        private void Present(bool focus = true, string entry = "主窗口")
        {
            presenting = true;
            passive = !focus;
            try
            {
                if (WindowState == FormWindowState.Minimized) WindowState = FormWindowState.Normal;
                if (!Visible) Show();
                Desktop.PresentWindow(Handle, focus);
                if (focus && !input.Focused) input.Focus();
            }
            finally { passive = false; presenting = false; }
            app.WindowPresented(entry, Handle);
        }
        internal void Dispatch(string action, string entry)
        {
            if (shuttingDown) return;
            if (IsHandleCreated && !Desktop.IsWindowEnabled(Handle))
            {
                var dialog = Desktop.EnabledDialog(Handle);
                if (dialog != IntPtr.Zero) Desktop.PresentWindow(dialog, true);
                app.WindowPresented(entry + " 对话框", dialog);
                return;
            }
            if (action == "Selection")
            {
                IntPtr origin = Desktop.GetForegroundWindow();
                IntPtr focus = Desktop.FocusedControl(origin);
                Present(false, entry);
                _ = Run("正在读取选区…", async (o, t) =>
                {
                    string phase = "读取选区";
                    try
                    {
                        string text = await Desktop.Selected(origin, focus, t.Worker);
                        t.Request.ThrowIfCancellationRequested();
                        Present();
                        SetInput(text);
                        phase = "翻译";
                        app.TraceHotkey("Selection", "已读取选区，正在翻译");
                        await Translate(o, t);
                        app.TraceHotkey("Selection", "选区译文已显示");
                    }
                    catch (Exception ex) when (!t.Request.IsCancellationRequested)
                    {
                        if (phase == "读取选区") Present();
                        app.TraceHotkey("Selection", phase + "失败 " + ex.GetType().Name);
                        throw;
                    }
                });
            }
            else if (action == "Capture")
                CaptureRegion(entry);
            else
            {
                Present(true, entry);
                if (action == "Clipboard")
                    ClipboardAction();
                if (action == "Settings" || action == "Hotkeys")
                    Settings(action == "Hotkeys", entry);
            }
        }
        private void SetInput(string value)
        {
            assigning = true;
            try
            {
                input.Text = value;
                output.Clear();
                last = null;
                srcLabel.Text = "原文";
                dstLabel.Text = "译文";
            }
            finally { assigning = false; }
        }
        private void Cancel()
        {
            var old = active;
            active = null;
            old?.Cancel();
            stopRecord = null;
            SetReading(null);
            if (record != null)
                record.Text = "录音";
            if (cancel != null)
                cancel.Enabled = false;
            if (old != null) Status("已取消");
        }
        private void SetReading(Button button)
        {
            if (reading == button) return;
            if (reading != null) reading.Text = "朗读";
            reading = button;
            if (reading != null) reading.Text = "停止朗读";
        }
        private async Task Run(string phase, Func<Options, UiOperation, Task> action, Button speech = null)
        {
            Cancel();
            var mine = new UiOperation();
            active = mine;
            SetReading(speech);
            activeJobs++;
            cancel.Enabled = true;
            Status(phase);
            try
            {
                var options = app.Options;
                var snapshot = await Task.Run(options.Copy, mine.Worker);
                mine.Request.ThrowIfCancellationRequested();
                await action(snapshot, mine);
            }
            catch (Exception) when (mine.Request.IsCancellationRequested) { if (active == mine) Status("已取消"); }
            catch (Exception ex) { if (active == mine) Status(ex.Message); }
            finally
            {
                if (active == mine)
                {
                    active = null;
                    stopRecord = null;
                    if (!shuttingDown)
                    {
                        SetReading(null);
                        cancel.Enabled = false;
                        record.Text = "录音";
                    }
                }
                await mine.Finish(app.Store);
                activeJobs--;
                if (activeJobs == 0) { idle?.TrySetResult(true); idle = null; }
            }
        }
        private async Task Translate(Options o, UiOperation job)
        {
            string text = input.Text;
            var scope = session;
            Status("正在翻译…");
            var sw = Stopwatch.StartNew();
            var result = await Task.Run(() => app.Translator.Translate(text, o, scope, job.Worker, job.Request), job.Worker);
            job.Request.ThrowIfCancellationRequested();
            last = result;
            output.Text = result.Text;
            srcLabel.Text = "原文 · " + Languages.Name(result.From);
            dstLabel.Text = "译文 · " + Languages.Name(result.To);
            Status($"翻译完成　{sw.Elapsed.TotalSeconds:F2} 秒");
        }
        private void TranslateInput() => _ = Run("正在翻译…", Translate);
        private void CopyOutput()
        {
            string text = output.Text;
            if (text.Length == 0) return;
            _ = Run("正在复制译文…", async (o, job) =>
            {
                await Desktop.ClipboardTask(() => { Clipboard.SetText(text); return true; }, job.Worker);
                job.Request.ThrowIfCancellationRequested();
                Status("译文已复制");
            });
        }
        private void TextAction(string text)
        {
            SetInput(text);
            TranslateInput();
        }
        private void ClipboardAction() => _ = Run("正在读取剪贴板…", async (o, t) =>
        {
            using (var content = await Desktop.ClipboardTask(Desktop.ReadClipboard, t.Worker))
            {
                t.Request.ThrowIfCancellationRequested();
                if (content.FilePath != null)
                {
                    HandleFile(content.FilePath);
                    return;
                }
                if (content.Picture != null)
                {
                    await RecognizeBitmap(content.Picture, o, t);
                    return;
                }
                if (string.IsNullOrWhiteSpace(content.Text))
                {
                    Status("剪贴板中没有可翻译的文字或图片");
                    return;
                }
                SetInput(content.Text);
                await Translate(o, t);
            }
        });
        private async void TranslateBitmap(Bitmap image)
        {
            using (image)
                await Run("正在识别图片…", (o, t) => RecognizeBitmap(image, o, t));
        }
        private async Task RecognizeBitmap(Bitmap image, Options o, UiOperation t)
        {
            Status("正在识别图片…");
            using (var stream = new MemoryStream())
            {
                string text = await Task.Run(async () =>
                {
                    bool native = o.Ocr == "windows";
                    image.Save(stream, native ? ImageFormat.Bmp : ImageFormat.Png);
                    stream.Position = 0;
                    return await app.Media.Ocr(stream, native ? "image.bmp" : "image.png", o, t.Worker);
                }, t.Worker);
                t.Request.ThrowIfCancellationRequested();
                SetInput(text);
                await Translate(o, t);
            }
        }
        private void CaptureRegion(string entry)
        {
            if (overlay)
                return;
            Cancel();
            bool restore = Visible;
            overlay = true;
            Hide();
            try
            {
                var image = CaptureOverlay.Pick(this, window => app.WindowPresented(entry, window));
                if (image != null)
                {
                    Present();
                    TranslateBitmap(image);
                }
                else if (restore)
                {
                    Present();
                    Status("已取消截图");
                }
            }
            catch (Exception ex) { Present(); Status(ex.Message); }
            finally { overlay = false; }
        }
        private void OpenFile()
        {
            Cancel();
            using (var pick = new OpenFileDialog { Title = "打开要翻译的文件", Filter = "可翻译的文件|*.txt;*.srt;*.docx;*.png;*.jpg;*.jpeg;*.bmp;*.tif;*.tiff;*.wav|所有文件|*.*" })
                if (pick.ShowDialog(this) == DialogResult.OK)
                    HandleFile(pick.FileName);
        }
        private void HandleFile(string path)
        {
            string ext = Path.GetExtension(path).ToLowerInvariant();
            if (new[] { ".txt", ".srt", ".docx" }.Contains(ext))
            {
                using (var save = new SaveFileDialog
                {
                    Title = "另存译文",
                    Filter = ext.Substring(1).ToUpperInvariant() + " 文件|*" + ext,
                    FileName = Path.GetFileNameWithoutExtension(path) + ".译文" + ext,
                    InitialDirectory = Path.GetDirectoryName(path),
                    OverwritePrompt = true
                })
                {
                    if (save.ShowDialog(this) != DialogResult.OK)
                        return;
                    string targetPath = save.FileName;
                    _ = Run("正在打开文件…", async (o, t) =>
                    {
                        var progress = t.Progress(s => { if (active == t) Status(s); });
                        await Task.Run(() => app.Documents.Translate(path, targetPath, o, progress, t.Worker, t.Request), t.Worker);
                        t.Request.ThrowIfCancellationRequested();
                        Status("译文已保存至 " + targetPath);
                    });
                }
                return;
            }
            if (ext == ".wav")
            {
                _ = Run("正在转写音频…", async (o, t) =>
                {
                    using (var f = await Task.Run(() => File.OpenRead(path), t.Worker))
                        await Voice(f, o, t);
                });
                return;
            }
            if (!new[] { ".png", ".jpg", ".jpeg", ".bmp", ".tif", ".tiff" }.Contains(ext))
            {
                Status("支持 TXT、SRT、DOCX、WAV 和常见图片文件");
                return;
            }
            _ = Run("正在识别图片…", async (o, t) =>
            {
                string text = await Task.Run(async () => { using (var f = File.OpenRead(path)) return await app.Media.Ocr(f, Path.GetFileName(path), o, t.Worker); }, t.Worker);
                t.Request.ThrowIfCancellationRequested();
                SetInput(text);
                await Translate(o, t);
            });
        }
        private void Record()
        {
            if (stopRecord != null)
            {
                stopRecord.TrySetResult(true);
                return;
            }
            var stop = new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);
            _ = Run("正在打开麦克风…", async (o, t) =>
            {
                using (var audio = await MediaServices.Record(stop.Task, t.Worker, () => { if (active == t) { record.Text = "结束录音"; Status("录音中 · 点击「结束录音」开始翻译"); } }))
                    await Voice(audio, o, t);
            });
            if (active != null) stopRecord = stop;
        }
        private async Task Voice(Stream wav, Options o, UiOperation t)
        {
            t.Request.ThrowIfCancellationRequested();
            stopRecord = null;
            record.Text = "录音";
            Status("正在转写音频…");
            string text = await Task.Run(() => app.Media.Transcribe(wav, "recording.wav", o, t.Worker), t.Worker);
            t.Request.ThrowIfCancellationRequested();
            SetInput(text);
            await Translate(o, t);
            if (o.SpeakAfterVoice)
            {
                t.Request.ThrowIfCancellationRequested();
                SetReading(targetSpeech);
                await ReadOut(output.Text, last.To, o, t);
            }
        }
        private async Task ReadOut(string text, string lang, Options o, UiOperation t)
        {
            Status("正在合成语音…");
            var wav = await Task.Run(() => app.Media.Synthesize(text, lang ?? Languages.Detect(text), o, t.Worker), t.Worker);
            t.Request.ThrowIfCancellationRequested();
            Status("正在准备播放…");
            IProgress<bool> playing = new Progress<bool>(_ => { if (active == t) Status("正在朗读…"); });
            await MediaServices.Play(wav, t.Worker, () => playing.Report(true));
            t.Request.ThrowIfCancellationRequested();
            Status("朗读完成");
        }
        private void Speak(bool left)
        {
            var button = left ? sourceSpeech : targetSpeech;
            if (button == reading)
            {
                Cancel();
                Status("已停止朗读");
                return;
            }
            string text = left ? input.Text : output.Text;
            if (string.IsNullOrWhiteSpace(text))
                return;
            _ = Run("正在合成语音…", (o, t) => ReadOut(text, left ? (last?.From ?? (o.Source == "auto" ? null : o.Source)) : last?.To, o, t), button);
        }
        private void Settings() => Settings(false, "主窗口/Settings");
        private void Settings(bool openHotkeys, string entry)
        {
            if (settingsOpen)
                return;
            Cancel();
            _ = app.Models.StopAsync();
            settingsOpen = true;
            try
            {
                using (var dialog = new SettingsWindow(app, () => activeJobs == 0, openHotkeys))
                {
                    dialog.Shown += (s, e) => app.WindowPresented(entry + " 设置", dialog.Handle);
                    if (dialog.ShowDialog(this) == DialogResult.OK)
                    {
                        ApplyOptions();
                        session = new Conversation();
                        Status(string.IsNullOrEmpty(dialog.SaveNotice) ? "设置已保存" : dialog.SaveNotice);
                    }
                }
            }
            finally { settingsOpen = false; }
        }
        private void ToTray()
        {
            Cancel();
            Hide();
            _ = app.Models.StopAsync();
        }
        protected override void WndProc(ref Message message)
        {
            // Handle the title-bar command at its origin. Canceling FormClosing carries UserClosing into later WM_CLOSE messages.
            if (message.Msg == 0x0112 && (message.WParam.ToInt64() & 0xfff0) == 0xf060 && !shuttingDown)
            {
                ToTray();
                return;
            }
            base.WndProc(ref message);
        }
        internal void Shutdown()
        {
            shuttingDown = true;
            Cancel();
            Close();
        }
        protected override bool ProcessCmdKey(ref Message msg, Keys key)
        {
            if ((msg.LParam.ToInt64() & (1L << 30)) != 0 &&
                (key == Keys.Escape || key == (Keys.Control | Keys.Enter) || key == (Keys.Control | Keys.O) || key == (Keys.Control | Keys.Oemcomma)))
                return true;
            if (key == (Keys.Control | Keys.Enter))
            {
                TranslateInput();
                return true;
            }
            if (key == Keys.Escape)
            {
                if (active != null)
                {
                    Cancel();
                    Status("已取消");
                }
                else
                    ToTray();
                return true;
            }
            if (key == (Keys.Control | Keys.O))
            {
                OpenFile();
                return true;
            }
            if (key == (Keys.Control | Keys.Oemcomma))
            {
                Settings();
                return true;
            }
            if (key == (Keys.Control | Keys.Q))
            {
                app.Quit();
                return true;
            }
            return base.ProcessCmdKey(ref msg, key);
        }
    }
}
