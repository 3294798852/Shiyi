using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Drawing;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using System.Windows.Forms;
using System.Speech.Recognition;
using Windows.Media.Ocr;
using Windows.Media.SpeechSynthesis;

namespace Shiyi
{
    internal sealed class Fields : TableLayoutPanel
    {
        internal Fields()
        {
            Dock = DockStyle.Top;
            AutoSize = true;
            AutoSizeMode = AutoSizeMode.GrowAndShrink;
            ColumnCount = 2;
            RowCount = 0;
            ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 31));
            ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 69));
            Padding = Padding.Empty;
            Margin = Padding.Empty;
        }
        internal Fields Group(string title)
        {
            var group = new Fields { BackColor = Ui.Sheet, Padding = new Padding(15, 10, 15, 10), Margin = new Padding(0, 0, 0, 12) };
            Ui.AddRule(group, DockStyle.Bottom);
            var heading = Ui.Label(title, Ui.Section);
            heading.ForeColor = Ui.Accent;
            heading.Margin = new Padding(0, 1, 0, 5);
            group.Wide(heading);
            Wide(group);
            return group;
        }
        internal void Add(string label, Control input, Button browse = null)
        {
            int row = RowCount++;
            RowStyles.Add(new RowStyle(SizeType.AutoSize));
            var name = Ui.Label(label, Ui.Body);
            name.Margin = new Padding(0, 7, 10, 7);
            name.Anchor = AnchorStyles.Left | AnchorStyles.Right;
            if (string.IsNullOrEmpty(input.AccessibleName)) input.AccessibleName = label;
            if (input is TextBox box) input = new FieldFrame(box);
            if (browse != null)
            {
                var line = Ui.Row();
                line.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
                line.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));
                input.Margin = Padding.Empty;
                browse.Margin = new Padding(6, 0, 0, 0);
                line.Controls.Add(input, 0, 0);
                line.Controls.Add(browse, 1, 0);
                input = line;
            }
            input.Margin = new Padding(0, 5, 0, 5);
            Controls.Add(name, 0, row);
            Controls.Add(input, 1, row);
        }
        internal void Wide(Control control)
        {
            int row = RowCount++;
            RowStyles.Add(new RowStyle(SizeType.AutoSize));
            Controls.Add(control, 0, row);
            SetColumnSpan(control, 2);
        }
        internal void ClearRows()
        {
            foreach (var child in Controls.Cast<Control>().ToArray())
                child.Dispose();
            RowStyles.Clear();
            RowCount = 0;
        }
    }

    internal sealed class FieldFrame : Panel
    {
        private readonly TextBox box;
        internal FieldFrame(TextBox box)
        {
            this.box = box;
            BackColor = box.ReadOnly ? Ui.SourceBand : Ui.Sheet;
            box.BackColor = BackColor;
            box.ForeColor = box.ReadOnly ? Ui.Muted : Ui.Ink;
            box.BorderStyle = BorderStyle.None;
            box.Dock = DockStyle.None;
            box.Margin = Padding.Empty;
            Anchor = AnchorStyles.Left | AnchorStyles.Right;
            AutoSize = true;
            AutoSizeMode = AutoSizeMode.GrowAndShrink;
            DoubleBuffered = true;
            Controls.Add(box);
            box.GotFocus += (s, e) => Invalidate();
            box.LostFocus += (s, e) => Invalidate();
            MouseDown += (s, e) => box.Focus();
        }
        private int Space(int value) => (int)Math.Round(value * DeviceDpi / 96.0);
        public override Size GetPreferredSize(Size proposedSize) => box == null ? Size.Empty :
            new Size(Space(70), (box.Multiline ? box.Font.Height * 4 : box.PreferredHeight) + Space(12));
        protected override void OnLayout(LayoutEventArgs e)
        {
            base.OnLayout(e);
            if (box == null) return;
            int y = box.Multiline ? Space(6) : Math.Max(0, (Height - box.PreferredHeight) / 2);
            box.SetBounds(Space(9), y, Math.Max(1, Width - 2 * Space(9)), Math.Max(1, Height - 2 * y));
        }
        protected override void OnPaint(PaintEventArgs e)
        {
            base.OnPaint(e);
            ControlPaint.DrawBorder(e.Graphics, ClientRectangle, box.Focused ? Ui.Accent : Ui.ControlLine, ButtonBorderStyle.Solid);
            if (box.Focused)
                using (var brush = new SolidBrush(Ui.Accent))
                    e.Graphics.FillRectangle(brush, 0, Height - Space(2), Width, Space(2));
        }
    }

    internal sealed class SettingsWindow : Form
    {
        private readonly DesktopApp app;
        private readonly Options draft;
        private readonly Func<bool> idle;
        private readonly TableLayoutPanel navigation = new TableLayoutPanel { ColumnCount = 1, RowCount = 0, Dock = DockStyle.Top, AutoSize = true };
        private readonly Panel pages = new Panel { Dock = DockStyle.Fill, Margin = Padding.Empty };
        private readonly Dictionary<Control, CommandButton> categories = new Dictionary<Control, CommandButton>();
        private readonly Label pageTitle = Ui.Label("", Ui.Title);
        private readonly Label status = Ui.Label("", Ui.Small);
        private readonly DataGridView terms = new DataGridView();
        private readonly Label storage = Ui.Label("", Ui.Small), models = Ui.Label("", Ui.Small);
        private Button save, download, remove, stop, clean;
        private Control selectedPage, translationPage, storagePage, hotkeyPage;
        private readonly CheckBox startAtLogin = new CheckBox { Text = "登录 Windows 时在托盘启动拾译", AutoSize = true };
        internal string SaveNotice { get; private set; }
        private UiOperation operation;
        private bool changingStorage, closeAfterOperation;
        internal SettingsWindow(DesktopApp app, Func<bool> idle, bool openHotkeys = false)
        {
            SuspendLayout();
            this.app = app;
            draft = app.Options.Copy();
            this.idle = idle;
            Text = "拾译设置";
            Icon = app.Icon;
            StartPosition = FormStartPosition.CenterParent;
            MinimizeBox = false;
            ShowInTaskbar = false;
            Font = Ui.Body;
            AutoScaleDimensions = new SizeF(96, 96);
            AutoScaleMode = AutoScaleMode.Dpi;
            ClientSize = new Size(824, 568);
            MinimumSize = new Size(654, 430);
            Load += (s, e) => Ui.FitWindow(this, Screen.FromControl(Owner ?? this).WorkingArea);
            BackColor = Ui.Paper;
            ForeColor = Ui.Ink;
            var shell = Ui.Row();
            shell.AutoSize = false;
            shell.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute, 152));
            shell.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
            Controls.Add(shell);
            var rail = new Panel { Dock = DockStyle.Fill, Padding = new Padding(10, 13, 10, 0), Margin = Padding.Empty };
            Ui.PaperBand(rail, app.PaperGrain, DockStyle.Right);
            navigation.BackgroundImage = app.PaperGrain;
            navigation.BackgroundImageLayout = ImageLayout.Tile;
            var railTitle = Ui.Label("设置", Ui.Title);
            railTitle.Margin = new Padding(9, 2, 0, 16);
            navigation.Controls.Add(railTitle, 0, navigation.RowCount++);
            rail.Controls.Add(navigation);
            shell.Controls.Add(rail, 0, 0);
            var layout = new TableLayoutPanel { Dock = DockStyle.Fill, Margin = Padding.Empty, ColumnCount = 1, RowCount = 3 };
            layout.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
            layout.RowStyles.Add(new RowStyle(SizeType.AutoSize));
            layout.RowStyles.Add(new RowStyle(SizeType.Percent, 100));
            layout.RowStyles.Add(new RowStyle(SizeType.AutoSize));
            pageTitle.Margin = new Padding(22, 15, 18, 11);
            layout.Controls.Add(pageTitle, 0, 0);
            layout.Controls.Add(pages, 0, 1);
            shell.Controls.Add(layout, 1, 0);
            TranslationTab();
            MediaTab();
            TermsTab();
            HotkeyTab();
            StorageTab();
            var footer = Ui.Row();
            footer.BackColor = Ui.Sheet;
            Ui.AddRule(footer, DockStyle.Top);
            footer.Padding = new Padding(16, 9, 9, 9);
            footer.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
            footer.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));
            status.Anchor = AnchorStyles.Left | AnchorStyles.Right;
            status.ForeColor = Ui.Muted;
            status.AutoEllipsis = true;
            footer.Controls.Add(status, 0, 0);
            var buttons = Ui.Flow();
            stop = Ui.Button("取消操作", StopOperation);
            stop.Enabled = false;
            stop.Visible = false;
            buttons.Controls.Add(stop);
            var back = Ui.Button("关闭", Close);
            buttons.Controls.Add(back);
            CancelButton = back;
            save = Ui.Button("保存", Save, true);
            buttons.Controls.Add(save);
            footer.Controls.Add(buttons, 1, 0);
            layout.Controls.Add(footer, 0, 2);
            ShowPage(openHotkeys ? hotkeyPage : translationPage);
            FormClosing += (s, e) =>
            {
                StopOperation();
                if (changingStorage) { e.Cancel = true; closeAfterOperation = true; }
            };
            ResumeLayout(true);
        }
        private Panel AddPage(string title, string glyph, bool scroll = true)
        {
            var page = new Panel { Dock = DockStyle.Fill, AutoScroll = scroll, Visible = false, Padding = new Padding(20, 0, 20, 8), Margin = Padding.Empty, AccessibleName = title };
            pages.Controls.Add(page);
            var button = Ui.Button(title, () => ShowPage(page), glyph: glyph, tone: ButtonTone.Navigation);
            button.Dock = DockStyle.Top;
            button.Margin = new Padding(0, 2, 0, 2);
            navigation.RowStyles.Add(new RowStyle(SizeType.AutoSize));
            navigation.Controls.Add(button, 0, navigation.RowCount++);
            categories.Add(page, button);
            return page;
        }
        private void ShowPage(Control page)
        {
            if (selectedPage == page) return;
            if (!changingStorage) { operation?.Cancel(); status.Text = ""; }
            if (selectedPage != null) { selectedPage.Visible = false; categories[selectedPage].Current = false; }
            selectedPage = page;
            categories[page].Current = true;
            pageTitle.Text = categories[page].Text;
            page.Visible = true;
            if (page == storagePage) RefreshStorage();
        }
        private Fields Page(string title, string glyph, out Control view)
        {
            var page = AddPage(title, glyph);
            view = page;
            var fields = new Fields();
            page.Controls.Add(fields);
            return fields;
        }
        private static TextBox TextField(string value, Action<string> changed, bool multiline = false, bool secret = false)
        {
            var box = new TextBox
            {
                Text = value ?? "",
                Multiline = multiline,
                Font = Ui.Body,
                UseSystemPasswordChar = secret,
                ScrollBars = multiline ? ScrollBars.Vertical : ScrollBars.None
            };
            box.TextChanged += (s, e) => changed(box.Text);
            return box;
        }
        private static ComboBox Select(Choice[] choices, string id, Action<string> changed)
        {
            var combo = Ui.Combo();
            combo.Items.AddRange(choices);
            Ui.Pick(combo, id);
            combo.SelectedIndexChanged += (s, e) => changed(Ui.Id(combo));
            return combo;
        }
        private void PathField(Fields fields, string label, string value, Action<string> changed, string filter)
        {
            var box = TextField(value, s => changed(s.Trim()));
            var browse = Ui.Button("浏览", () =>
            {
                if (filter == null)
                {
                    using (var pick = new FolderBrowserDialog { Description = label, SelectedPath = box.Text })
                        if (pick.ShowDialog(this) == DialogResult.OK) box.Text = pick.SelectedPath;
                }
                else
                {
                    using (var pick = new OpenFileDialog { Title = "选择 " + label, Filter = filter, RestoreDirectory = true })
                        if (pick.ShowDialog(this) == DialogResult.OK) box.Text = pick.FileName;
                }
            });
            browse.AccessibleName = "浏览" + label;
            fields.Add(label, box, browse);
        }
        private const string ProgramFilter = "应用程序 (*.exe)|*.exe|所有文件|*.*";
        private static void Note(Fields panel, string text)
        {
            var note = Ui.Label(text, Ui.Small);
            note.Anchor = AnchorStyles.Left | AnchorStyles.Right;
            note.ForeColor = Ui.Muted;
            note.Margin = new Padding(0, 4, 0, 4);
            panel.Wide(note);
        }
        private void ConnectionFields(Fields fields, string id, bool hasModel)
        {
            var api = draft.Service(id);
            string Authority(string address) => Uri.TryCreate(address, UriKind.Absolute, out var uri) ? uri.GetLeftPart(UriPartial.Authority) : "";
            string originalAuthority = Authority(api.Url);
            var secret = TextField(api.Key(), api.SetKey, secret: true);
            fields.Add("接口完整地址", TextField(api.Url, s =>
            {
                api.Url = s.Trim();
                string next = Authority(api.Url);
                if (next.Length > 0 && !string.Equals(originalAuthority, next, StringComparison.OrdinalIgnoreCase))
                {
                    if (secret.TextLength > 0)
                    {
                        secret.Clear();
                        status.Text = "服务地址已更换，请填写该服务的密钥。";
                    }
                    originalAuthority = next;
                }
            }));
            if (hasModel)
                fields.Add("模型名称", TextField(api.Model, s => api.Model = s.Trim()));
            fields.Add(id == "libre" ? "API Key" : "Bearer 密钥", secret);
        }
        private void TranslationTab()
        {
            var page = Page("翻译", "\uE775", out translationPage);
            var fields = page.Group("翻译服务");
            var detail = new Fields();
            void RefreshDetail()
            {
                detail.SuspendLayout();
                detail.ClearRows();
                switch (draft.Translator)
                {
                    case "memory":
                        Note(detail, "免密公共服务。待译文本发送至 MyMemory，匿名日额度由服务方管理。");
                        break;
                    case "libre":
                        ConnectionFields(detail, "libre", false);
                        break;
                    case "json":
                        ConnectionFields(detail, "json", false);
                        Note(detail, "POST JSON 发送 text、source、target、terms、context，服务返回 translation 字符串。");
                        break;
                    case "llm":
                        ConnectionFields(detail, "llm", true);
                        break;
                    case "ollama":
                        Note(detail, "在「存储与模型」选定本机模型并下载。首次推理需要加载权重。");
                        break;
                }
                if (draft.Translator == "llm" || draft.Translator == "ollama")
                {
                    var preset = TextField(Translator.Prompt, s => { }, true);
                    preset.ReadOnly = true;
                    detail.Add("内置翻译指令", preset);
                    detail.Add("补充指令", TextField(draft.Prompt, s => draft.Prompt = s, true));
                }
                detail.ResumeLayout(true);
            }
            fields.Add("翻译引擎", Select(Ui.TranslationChoices, draft.Translator, id => { draft.Translator = id; RefreshDetail(); }));
            fields.Wide(detail);
            RefreshDetail();
            var languages = page.Group("语言列表");
            languages.Add("附加语言代码", TextField(draft.ExtraLanguages, s => draft.ExtraLanguages = s));
            Note(languages, "多个代码以空格分隔，例如 sv fi ms。新增语言须由所选引擎支持。");
        }
        private void MediaTab()
        {
            var page = Page("图像与语音", "\uE720", out _);
            var image = page.Group("图片识别");
            var speech = page.Group("语音转文字");
            var reading = page.Group("语音朗读");
            var cloudSettings = page.Group("Azure Speech 连接");
            var system = page.Group("系统语言资源");
            var ocrFields = new Fields();
            var asrFields = new Fields();
            var ttsFields = new Fields();
            void OcrFields()
            {
                ocrFields.SuspendLayout();
                ocrFields.ClearRows();
                if (draft.Ocr == "http")
                    ConnectionFields(ocrFields, "ocr", false);
                if (draft.Ocr == "tesseract")
                {
                    PathField(ocrFields, "Tesseract 程序", draft.TesseractExe, s => draft.TesseractExe = s, ProgramFilter);
                    PathField(ocrFields, "tessdata 目录", draft.TesseractData, s => draft.TesseractData = s, null);
                    ocrFields.Add("识别语言组合", TextField(draft.TesseractLanguage, s => draft.TesseractLanguage = s.Trim()));
                }
                else
                    ocrFields.Add("OCR 语言代码", TextField(draft.OcrLanguage, s => draft.OcrLanguage = s.Trim()));
                ocrFields.ResumeLayout(true);
            }
            void AsrFields()
            {
                asrFields.SuspendLayout();
                asrFields.ClearRows();
                if (draft.Asr == "http")
                    ConnectionFields(asrFields, "asr", true);
                if (draft.Asr == "whisper")
                {
                    PathField(asrFields, "Whisper 程序", draft.WhisperExe, s => draft.WhisperExe = s, ProgramFilter);
                    PathField(asrFields, "模型文件", draft.WhisperModel, s => draft.WhisperModel = s, "模型文件 (*.bin)|*.bin|所有文件|*.*");
                }
                asrFields.Add("口语语言代码", TextField(draft.SpeechLanguage, s => draft.SpeechLanguage = s.Trim()));
                asrFields.ResumeLayout(true);
                cloudSettings.Visible = draft.Asr == "azure" || draft.Tts == "azure";
            }
            void TtsFields()
            {
                ttsFields.SuspendLayout();
                ttsFields.ClearRows();
                if (draft.Tts == "http")
                {
                    ConnectionFields(ttsFields, "tts", true);
                    ttsFields.Add("声音标识", TextField(draft.TtsVoice, s => draft.TtsVoice = s.Trim()));
                }
                ttsFields.ResumeLayout(true);
                ttsFields.Visible = draft.Tts == "http";
                cloudSettings.Visible = draft.Asr == "azure" || draft.Tts == "azure";
            }
            var windows = new Choice("windows", "Windows · 系统语言包");
            var cloud = new Choice("azure", "Azure Speech · 可用 F0 资源");
            image.Add("识别引擎", Select(new[] { windows, new Choice("tesseract", "本机 Tesseract"), new Choice("http", "自定义 OCR 接口") }, draft.Ocr, id => { draft.Ocr = id; OcrFields(); }));
            image.Wide(ocrFields);
            OcrFields();
            speech.Add("转写引擎", Select(new[] { windows, new Choice("whisper", "本机 whisper.cpp"), new Choice("http", "兼容转写接口"), cloud }, draft.Asr, id => { draft.Asr = id; AsrFields(); }));
            speech.Wide(asrFields);
            AsrFields();
            reading.Add("朗读引擎", Select(new[] { windows, new Choice("http", "兼容语音合成接口"), cloud }, draft.Tts, id => { draft.Tts = id; TtsFields(); }));
            reading.Wide(ttsFields);
            TtsFields();
            var auto = new CheckBox { Text = "语音翻译完成后朗读译文", Checked = draft.SpeakAfterVoice, AutoSize = true };
            auto.CheckedChanged += (s, e) => draft.SpeakAfterVoice = auto.Checked;
            reading.Wide(auto);
            cloudSettings.Add("Azure 区域", TextField(draft.AzureRegion, s => draft.AzureRegion = s.Trim()));
            var azure = draft.Service("azure");
            cloudSettings.Add("Azure 资源密钥", TextField(azure.Key(), azure.SetKey, secret: true));
            var actions = Ui.Flow();
            actions.Controls.Add(Ui.Button("查看已装语言能力", Capabilities));
            actions.Controls.Add(Ui.Button("Windows 语言设置", () =>
            {
                try { Process.Start("ms-settings:regionlanguage")?.Dispose(); }
                catch (System.ComponentModel.Win32Exception ex) { status.Text = ex.Message; }
            }));
            system.Wide(actions);
            Note(image, "OCR 填 auto 可跟随源语言。");
            Note(speech, "口语语言留空时，Windows 和 Azure 使用指定源语言或系统语言，Whisper 可自动识别。");
        }
        private void Capabilities()
        {
            _ = RunOperation("正在读取语言能力…", false, async job =>
            {
                string text = await Task.Run(() => "OCR　" + string.Join(", ", OcrEngine.AvailableRecognizerLanguages.Select(x => x.LanguageTag))
                    + "\n\n识别　" + string.Join(", ", SpeechRecognitionEngine.InstalledRecognizers().Select(x => x.Culture.Name))
                    + "\n\n朗读　" + string.Join(", ", SpeechSynthesizer.AllVoices.Select(x => x.Language).Distinct()), job.Worker);
                job.Request.ThrowIfCancellationRequested();
                MessageBox.Show(this, text, "已安装的 Windows 语言能力");
                return "已读取语言能力";
            });
        }
        private void TermsTab()
        {
            var page = AddPage("术语", "\uE82D", false);
            var table = new TableLayoutPanel { ColumnCount = 1, RowCount = 2, Dock = DockStyle.Fill, BackColor = Ui.Sheet, Padding = new Padding(12) };
            table.RowStyles.Add(new RowStyle(SizeType.AutoSize));
            table.RowStyles.Add(new RowStyle(SizeType.Percent, 100));
            table.Controls.Add(Ui.Label("每行双向生效。语种填 en、zh-CN 等代码；选中整行按 Delete 删除。", Ui.Small), 0, 0);
            terms.Dock = DockStyle.Fill;
            terms.BackgroundColor = Ui.Sheet;
            terms.BorderStyle = BorderStyle.None;
            terms.EnableHeadersVisualStyles = false;
            terms.ColumnHeadersDefaultCellStyle.BackColor = Ui.ResultBand;
            terms.ColumnHeadersDefaultCellStyle.ForeColor = Ui.Accent;
            terms.ColumnHeadersDefaultCellStyle.Font = Ui.Strong;
            terms.ColumnHeadersHeightSizeMode = DataGridViewColumnHeadersHeightSizeMode.AutoSize;
            terms.ColumnHeadersDefaultCellStyle.Padding = new Padding(4, 6, 4, 6);
            terms.RowTemplate.Height = Math.Max(28, Font.Height + 10);
            terms.DefaultCellStyle.BackColor = Ui.Sheet;
            terms.DefaultCellStyle.ForeColor = Ui.Ink;
            terms.DefaultCellStyle.SelectionBackColor = Ui.Accent;
            terms.DefaultCellStyle.SelectionForeColor = Ui.Sheet;
            terms.AlternatingRowsDefaultCellStyle.BackColor = Ui.ResultSheet;
            terms.RowHeadersDefaultCellStyle.BackColor = Ui.SourceBand;
            terms.RowHeadersDefaultCellStyle.ForeColor = Ui.Muted;
            terms.RowHeadersDefaultCellStyle.SelectionBackColor = Ui.Selected;
            terms.RowHeadersDefaultCellStyle.SelectionForeColor = Ui.Ink;
            terms.GridColor = Ui.Line;
            terms.CellBorderStyle = DataGridViewCellBorderStyle.SingleHorizontal;
            terms.RowHeadersWidth = 30;
            terms.AutoSizeColumnsMode = DataGridViewAutoSizeColumnsMode.Fill;
            terms.AllowUserToResizeRows = false;
            foreach (string header in new[] { "源语种", "原词", "目标语种", "译法" })
                terms.Columns.Add("c" + terms.Columns.Count, header);
            terms.Columns[0].FillWeight = 55;
            terms.Columns[2].FillWeight = 55;
            foreach (var t in draft.Terms)
                terms.Rows.Add(t.From, t.Original, t.To, t.Translation);
            table.Controls.Add(terms, 0, 1);
            page.Controls.Add(table);
        }
        private void HotkeyTab()
        {
            var page = Page("快捷键", "\uE765", out hotkeyPage);
            var fields = page.Group("全局快捷键");
            for (int i = 0; i < HotkeyWindow.Actions.Length; i++)
            {
                string id = HotkeyWindow.Actions[i];
                draft.Hotkeys.TryGetValue(id, out string value);
                fields.Add(HotkeyWindow.Labels[i], TextField(value, s => draft.Hotkeys[id] = s.Trim()));
            }
            Note(fields, "留空停用。组合被其他程序占用时，拾译会保存空闲组合。托盘菜单显示当前生效的快捷键。");
            startAtLogin.Checked = app.Login.Enabled;
            page.Group("登录启动").Wide(startAtLogin);
        }
        private void StorageTab()
        {
            var page = Page("存储与模型", "\uEDA2", out storagePage);
            var storageFields = page.Group("本机存储");
            var fields = page.Group("Ollama 模型");
            var dir = TextField(app.Store.Root, s => { });
            dir.ReadOnly = true;
            storageFields.Add("数据目录", dir);
            storage.MaximumSize = new Size(465, 0);
            storageFields.Add("空间占用", storage);
            PathField(fields, "Ollama 程序", draft.OllamaExe, s => draft.OllamaExe = s, ProgramFilter);
            fields.Add("本机模型名称", TextField(draft.LocalModel, s => draft.LocalModel = s.Trim()));
            models.MaximumSize = new Size(465, 0);
            fields.Add("已下载模型", models);
            var actions = Ui.Flow();
            download = Ui.Button("下载模型", () => ModelAction(false));
            remove = Ui.Button("删除此模型", () => ModelAction(true));
            actions.Controls.AddRange(new Control[] { download, remove });
            fields.Wide(actions);
            clean = Ui.Button("清理临时文件与下载残片", () =>
            {
                if (!idle())
                {
                    status.Text = "正在收尾，请稍后清理。";
                    return;
                }
                _ = RunOperation("正在清理临时资源…", true, async job =>
                {
                    await app.Models.StopAsync();
                    int pending = await Task.Run(() =>
                    {
                        int left = app.Store.CleanWork(job.Request);
                        string blobs = Path.Combine(app.Store.Models, "blobs");
                        if (Directory.Exists(blobs))
                            foreach (string f in Directory.EnumerateFiles(blobs, "*-partial*"))
                            {
                                job.Request.ThrowIfCancellationRequested();
                                File.Delete(f);
                            }
                        return left;
                    }, job.Worker);
                    return pending == 0 ? "临时资源已清理" : $"有 {pending} 项仍被占用或路径离线，可稍后重试。";
                });
            });
            storageFields.Wide(clean);
            Note(fields, "程序路径留空时使用当前用户安装的 Ollama。模型下载至此数据目录，收起窗口或退出时释放专用引擎。同一模型可供后续离线翻译使用。");
        }
        private void RefreshStorage(string result = null) => _ = RunOperation(result ?? "正在计算存储用量…", false, async job =>
        {
            await ReadStorage(job);
            return result ?? "存储用量已更新";
        });
        private async Task ReadStorage(UiOperation job)
        {
            var summary = await Task.Run(() =>
            {
                string manifest = Path.Combine(app.Store.Models, "manifests");
                var names = Directory.Exists(manifest) ? Directory.EnumerateFiles(manifest, "*", SearchOption.AllDirectories)
                    .Select(x => { job.Request.ThrowIfCancellationRequested(); return Path.GetFileName(Path.GetDirectoryName(x)) + ":" + Path.GetFileName(x); }).ToArray() : Array.Empty<string>();
                return new[] { $"模型 {Store.Size(app.Store.Models, job.Request)/1048576.0:N1} MiB　临时 {Store.Size(app.Store.Work, job.Request)/1024.0:N1} KiB",
                    names.Length > 0 ? string.Join("、", names) : "尚无托管模型" };
            }, job.Worker);
            job.Request.ThrowIfCancellationRequested();
            storage.Text = summary[0];
            models.Text = summary[1];
        }
        private void ModelAction(bool delete)
        {
            if (changingStorage)
                return;
            if (draft.LocalModel == "")
            {
                status.Text = "请填写模型名称";
                return;
            }
            var config = draft.Copy();
            if (delete && MessageBox.Show(this, "从拾译模型目录删除 " + config.LocalModel + "？", "删除本机模型", MessageBoxButtons.YesNo, MessageBoxIcon.Question) != DialogResult.Yes)
                return;
            _ = RunOperation(delete ? "正在删除模型…" : "正在连接模型仓库…", true, async job =>
            {
                var progress = job.Progress(s => { if (operation == job) status.Text = s; });
                try
                {
                    if (delete) await Task.Run(() => app.Models.Delete(config, job.Worker), job.Worker);
                    else await Task.Run(() => app.Models.Pull(config, progress, job.Worker), job.Worker);
                }
                finally { await app.Models.StopAsync(); }
                return delete ? "模型已删除" : "模型可供离线使用";
            });
        }
        private void StopOperation()
        {
            if (operation == null) return;
            operation.Cancel();
            if (changingStorage) _ = app.Models.StopAsync();
            status.Text = "正在取消…";
        }
        protected override bool ProcessCmdKey(ref Message message, Keys key)
        {
            if (key == Keys.Escape && operation != null) { StopOperation(); return true; }
            bool next = key == (Keys.Control | Keys.Tab) || (navigation.ContainsFocus && key == Keys.Down);
            bool previous = key == (Keys.Control | Keys.Shift | Keys.Tab) || (navigation.ContainsFocus && key == Keys.Up);
            if (next || previous)
            {
                var buttons = navigation.Controls.OfType<CommandButton>().ToArray();
                int index = Array.IndexOf(buttons, categories[selectedPage]);
                var button = buttons[(index + (next ? 1 : buttons.Length - 1)) % buttons.Length];
                button.PerformClick();
                button.Focus();
                return true;
            }
            return base.ProcessCmdKey(ref message, key);
        }
        private async Task RunOperation(string label, bool changesStorage, Func<UiOperation, Task<string>> work)
        {
            if (changingStorage || closeAfterOperation) return;
            operation?.Cancel();
            var mine = new UiOperation();
            var originPage = selectedPage;
            bool CanReport() => operation == mine && !IsDisposed && (changesStorage || selectedPage == originPage);
            operation = mine;
            changingStorage = changesStorage;
            download.Enabled = remove.Enabled = save.Enabled = clean.Enabled = !changesStorage;
            stop.Visible = stop.Enabled = true;
            status.Text = label;
            try
            {
                string result = await work(mine);
                mine.Request.ThrowIfCancellationRequested();
                if (CanReport()) status.Text = result;
            }
            catch (Exception) when (mine.Request.IsCancellationRequested) { if (CanReport()) status.Text = "已取消"; }
            catch (Exception ex) { if (CanReport()) status.Text = ex.Message; }
            finally
            {
                await mine.Finish(app.Store);
                if (operation == mine)
                {
                    operation = null;
                    changingStorage = false;
                    if (!IsDisposed)
                    {
                        download.Enabled = remove.Enabled = save.Enabled = clean.Enabled = true;
                        stop.Visible = stop.Enabled = false;
                        if (closeAfterOperation) Close();
                        else if (changesStorage && selectedPage == storagePage) RefreshStorage(status.Text);
                    }
                }
            }
        }
        private void Save()
        {
            try
            {
                terms.EndEdit();
                var list = new List<Term>();
                var pairs = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
                foreach (DataGridViewRow row in terms.Rows)
                {
                    if (row.IsNewRow)
                        continue;
                    var v = row.Cells.Cast<DataGridViewCell>().Select(c => Convert.ToString(c.Value).Trim()).ToArray();
                    if (v.All(s => s == ""))
                        continue;
                    if (v.Any(s => s == "") || !Languages.Valid(v[0]) || !Languages.Valid(v[2]))
                        throw new ArgumentException($"术语第 {row.Index + 1} 行需要两个有效语种和完整译法。");
                    string from = Languages.Normalize(v[0]), to = Languages.Normalize(v[2]);
                    if (from == to || !pairs.Add(from + "|" + to + "|" + v[1]) || !pairs.Add(to + "|" + from + "|" + v[3]))
                        throw new ArgumentException($"术语第 {row.Index + 1} 行语种相同或与已有词条冲突。");
                    list.Add(new Term { From = from, Original = v[1], To = to, Translation = v[3] });
                }
                draft.Terms = list;
                if (Languages.Extras(draft.ExtraLanguages).Any(x => !Languages.Valid(x)) ||
                    (draft.OcrLanguage != "auto" && !Languages.Valid(draft.OcrLanguage)) ||
                    (draft.SpeechLanguage != "" && !Languages.Valid(draft.SpeechLanguage)))
                    throw new ArgumentException("请使用有效的语言代码，例如 en、zh-CN、ja。");
                var services = new List<string>();
                if (new[] { "json", "libre", "llm" }.Contains(draft.Translator))
                    services.Add(draft.Translator);
                if (draft.Ocr == "http")
                    services.Add("ocr");
                if (draft.Asr == "http")
                    services.Add("asr");
                if (draft.Tts == "http")
                    services.Add("tts");
                foreach (string id in services)
                {
                    var api = draft.Service(id);
                    if (!Uri.TryCreate(api.Url, UriKind.Absolute, out var uri) || (uri.Scheme != "http" && uri.Scheme != "https"))
                        throw new ArgumentException(id + " 需要完整的 HTTP 或 HTTPS 地址。");
                    if ((id == "llm" || id == "tts" || id == "asr") && string.IsNullOrWhiteSpace(api.Model))
                        throw new ArgumentException(id + " 需要模型名称。");
                }
                if (draft.Translator == "ollama" && string.IsNullOrWhiteSpace(draft.LocalModel))
                    throw new ArgumentException("请在「存储与模型」填写要使用的本机模型名称。");
                SaveNotice = app.Save(draft, startAtLogin.Checked);
                DialogResult = DialogResult.OK;
            }
            catch (Exception ex) { status.Text = ex.Message; }
        }
    }
}
