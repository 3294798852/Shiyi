using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Drawing;
using System.Drawing.Imaging;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Management;
using System.Net.NetworkInformation;
using System.Net;
using System.Net.Sockets;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using System.Xml.Linq;
using Shiyi;

internal static partial class Checks
{
    internal static void Require(bool ok, string message)
    {
        if (!ok)
            throw new Exception(message);
        Console.WriteLine("PASS " + message);
    }
    [STAThread]
    internal static int Main(string[] args)
    {
        if (args.Length == 1 && args[0] == "serve") return ModelFixture.Serve();
        int report = Array.IndexOf(args, "--report");
        if (report >= 0)
        {
            var writer = new StreamWriter(args[report + 1], false, new UTF8Encoding(false)) { AutoFlush = true };
            Console.SetOut(writer);
            Console.SetError(writer);
        }
        string parent = Path.GetFullPath(Path.Combine(AppDomain.CurrentDomain.BaseDirectory, "../../../../../.build/check-runs"));
        string root = Path.Combine(parent, Guid.NewGuid().ToString("N"));
        try
        {
            Directory.CreateDirectory(root);
            int exe = Array.IndexOf(args, "--exe");
            string executable = exe < 0 ? null : Path.GetFullPath(args[exe + 1]);
            if (args.Contains("--desktop"))
                return DesktopIsolation.Run(root, "--window-child", executable);
            if (args.Contains("--layout"))
            {
                int native = DesktopIsolation.Run(root, "--layout-child");
                return native == 0 ? DesktopIsolation.Run(root, "--layout-96-child") : native;
            }
            int layout = Array.IndexOf(args, "--layout-child");
            if (layout >= 0)
                return DesktopChecks.Layout(root, args[layout + 1], false);
            int layout96 = Array.IndexOf(args, "--layout-96-child");
            if (layout96 >= 0)
                return DesktopChecks.Layout(root, args[layout96 + 1], true);
            if (args.Contains("--hotkeys"))
                return DesktopIsolation.Run(root, "--hotkey-child", executable);
            if (args.Contains("--window-access"))
                return DesktopIsolation.Run(root, "--access-child", executable);
            int access = Array.IndexOf(args, "--access-child");
            if (access >= 0)
                return DesktopChecks.WindowAccess(root, args[access + 1], executable);
            if (args.Contains("--interaction"))
                return DesktopIsolation.Run(root, "--interaction-child", executable);
            int interaction = Array.IndexOf(args, "--interaction-child");
            if (interaction >= 0)
                return DesktopChecks.Interaction(root, args[interaction + 1], executable);
            if (args.Length == 1 && args[0] == "--interrupt")
            {
                InterruptChecks(root).GetAwaiter().GetResult();
                return 0;
            }
            int hotkeyChild = Array.IndexOf(args, "--hotkey-child");
            if (hotkeyChild >= 0)
                return DesktopChecks.Hotkeys(root, args[hotkeyChild + 1], executable);
            int child = Array.IndexOf(args, "--window-child");
            if (child >= 0)
                return DesktopChecks.Run(root, args[child + 1], executable);
            if (args.Length > 0 && !new[] { "--live", "--media", "--model", "--default-images", "--cloud-contract", "--engines" }.Contains(args[0]))
                throw new ArgumentException("Unknown check: " + args[0]);
            Run(root, args).GetAwaiter().GetResult();
            return 0;
        }
        catch (Exception ex) { Console.Error.WriteLine(ex); return 1; }
        finally
        {
            if (Path.GetDirectoryName(Path.GetFullPath(root)) == parent && Directory.Exists(root))
                Directory.Delete(root, true);
        }
    }
    private static async Task Run(string root, string[] args)
    {
        var none = CancellationToken.None;
        var store = new Store(root);
        using (var net = new Transport())
        using (var local = new LocalModels(net, store))
        {
            var translator = new Translator(net, local);
            var media = new MediaServices(net, store);
            if (args.Contains("--default-images"))
            {
                foreach (string source in new[] { "Good morning.", "早上好，今天是晴天。" })
                {
                    using (var sample = Picture(source))
                    {
                        var defaults = new Options();
                        string text = await media.Ocr(sample, "sample.png", defaults, none);
                        var translated = await translator.Translate(text, defaults, new Conversation(), none);
                        Console.WriteLine($"DEFAULT OCR {text} | {translated.From} -> {translated.To} | {translated.Text}");
                        Require(source.StartsWith("Good") ? text.IndexOf("morning", StringComparison.OrdinalIgnoreCase) >= 0 && translated.To == "zh-CN" :
                            text.Contains("晴天") && !text.Contains(" ，") && translated.To == "en", "default image recognition and translation direction");
                    }
                }
                return;
            }
            if (args.Contains("--cloud-contract"))
            {
                using (var cloud = new Transport(new AzureFixture()))
                {
                    var capability = new MediaServices(cloud, store);
                    var cfg = new Options { AzureRegion = "eastus", SpeechLanguage = "en-US", Asr = "azure", Tts = "azure" };
                    cfg.Service("azure").SetKey("fixture-only");
                    using (var wav = new MemoryStream(TestApi.TinyWav()))
                        Require(await capability.Transcribe(wav, "sample.wav", cfg, none) == "sample speech", "Azure STT protocol");
                    byte[] audio = await capability.Synthesize("Hello & welcome.", "en", cfg, none);
                    Require(Encoding.ASCII.GetString(audio, 0, 4) == "RIFF", "Azure TTS protocol");
                    await MediaServices.Play(audio, none);
                    Console.WriteLine("PASS rendered silent WAV through playback path");
                }
                return;
            }
            if (args.Length > 0 && args[0] == "--engines")
            {
                if (args.Length != 2)
                    throw new ArgumentException("--engines requires the directory containing the engine samples.");
                string folder = Path.GetFullPath(args[1]);
                var external = new Options
                {
                    Ocr = "tesseract",
                    TesseractExe = Path.Combine(folder, "ocr", "tesseract.exe"),
                    TesseractData = folder,
                    TesseractLanguage = "eng",
                    Asr = "whisper",
                    WhisperExe = Path.Combine(folder, "whisper", "Release", "whisper-cli.exe"),
                    WhisperModel = Path.Combine(folder, "tiny.bin"),
                    SpeechLanguage = "en-US"
                };
                using (var sample = Picture("Optical text recognition."))
                {
                    string words = await media.Ocr(sample, "sample.png", external, none);
                    Console.WriteLine("TESSERACT " + words);
                    Require(words.Contains("recognition"), "standalone OCR with language pack");
                }
                using (var clip = File.OpenRead(Path.Combine(folder, "jfk.wav")))
                {
                    string words = await media.Transcribe(clip, "jfk.wav", external, none);
                    Console.WriteLine("WHISPER " + words);
                    Require(words.IndexOf("country", StringComparison.OrdinalIgnoreCase) >= 0, "whisper.cpp local inference");
                }
                Require(!Directory.EnumerateFiles(store.Work).Any(), "external engine inputs and outputs released");
                return;
            }
            if (args.Contains("--model"))
            {
                var model = new Options { Translator = "ollama", LocalModel = "qwen2.5:0.5b", Source = "en", Target = "zh-CN" };
                var timer = Stopwatch.StartNew();
                long last = -15000;
                var report = new Progress<string>(s => { if (timer.ElapsedMilliseconds - last > 15000 || s == "success") { Console.WriteLine(s); last = timer.ElapsedMilliseconds; } });
                await local.Pull(model, report, none);
                string url = await local.Address("", none);
                var answer = await translator.Translate("Good morning.", model, new Conversation(), none);
                Console.WriteLine("LOCAL " + model.LocalModel + " -> " + answer.Text);
                Require(answer.Text.Any(c => c >= 0x3400 && c <= 0x9fff), "private Ollama produced Chinese");
                int port = new Uri(url).Port;
                var owned = new List<Process>();
                void CaptureChildren(int parent)
                {
                    using (var query = new ManagementObjectSearcher("SELECT ProcessId FROM Win32_Process WHERE ParentProcessId=" + parent))
                    using (var rows = query.Get())
                        foreach (ManagementObject row in rows)
                        {
                            int pid = Convert.ToInt32(row["ProcessId"]);
                            var child = Process.GetProcessById(pid);
                            owned.Add(child);
                            CaptureChildren(pid);
                        }
                }
                CaptureChildren(Process.GetCurrentProcess().Id);
                Require(owned.Count >= 2, "observed private server and model runner, count=" + owned.Count);
                local.Stop();
                var close = Stopwatch.StartNew();
                try
                {
                    Require(owned.All(p => p.WaitForExit(2000)), "owned processes terminated in ms=" + close.ElapsedMilliseconds);
                    Require(!IPGlobalProperties.GetIPGlobalProperties().GetActiveTcpListeners().Any(p => p.Port == port), "private listening port closed");
                }
                finally { foreach (var child in owned) child.Dispose(); }
                await local.Delete(model, none);
                local.Stop();
                return;
            }
            if (args.Contains("--live"))
            {
                foreach (var text in new[] { "Good morning.", "早上好。", "Bonjour, je voudrais prendre un café." })
                {
                    var r = await translator.Translate(text, new Options(), new Conversation(), none);
                    Console.WriteLine($"PUBLIC {r.From} -> {r.To} | {text} | {r.Text}");
                    Require(r.Text.Length > 0 && r.Text != text, "live translation returned target text");
                }
                return;
            }
            if (args.Contains("--media"))
            {
                using (var picture = Picture("Good morning."))
                {
                    string ocr = await media.Ocr(picture, "test.png", new Options { OcrLanguage = "en" }, none);
                    Console.WriteLine("WINDOWS OCR " + ocr);
                    Require(ocr.IndexOf("morning", StringComparison.OrdinalIgnoreCase) >= 0, "Windows OCR read generated bitmap");
                }
                var speech = new Options { SpeechLanguage = "en-US" };
                byte[] wav = await media.Synthesize("Good morning. How are you today? I would like a cup of coffee.", "en", speech, none);
                Require(wav.Length > 44 && Encoding.ASCII.GetString(wav, 0, 4) == "RIFF", "Windows English voice produced WAV, bytes=" + wav.Length);
                string stt = await media.Transcribe(new MemoryStream(wav), "voice.wav", speech, none);
                Console.WriteLine("WINDOWS ASR " + stt);
                Require(stt.Length > 4, "system recognizer decoded actual speech");
                var result = await translator.Translate(stt, new Options { Source = "en", Target = "zh-CN" }, new Conversation(), none);
                var spoken = await media.Synthesize(result.Text, "zh-CN", speech, none);
                Console.WriteLine("VOICE TRANSLATION " + result.Text);
                Require(spoken.Length > 44, "recognized speech translated and synthesized in Chinese, bytes=" + spoken.Length);
                return;
            }

            string[] samples = { "This is a clear English sentence about translation.", "早上好，我们正在测试翻译。", "Bonjour, je voudrais prendre un café.", "今日は日本語を勉強します。", "한국어 문장입니다.", "Das ist ein einfacher deutscher Satz." };
            string[] expected = { "en", "zh-CN", "fr", "ja", "ko", "de" };
            for (int i = 0; i < samples.Length; i++)
            {
                string code = Languages.Detect(samples[i]);
                Require(code == expected[i], "language " + expected[i] + " / " + code);
            }
            string longText = string.Concat(Enumerable.Repeat("词典。 words 😀 café\r\n", 120));
            var chunks = Translator.PublicChunks(longText).ToArray();
            Require(string.Concat(chunks) == longText && chunks.All(s => Encoding.UTF8.GetByteCount(s) <= 500 && !char.IsLowSurrogate(s[0])), "UTF-8 public segmentation round-trip");
            using (var api = new TestApi())
            {
                var cfg = new Options { Translator = "json", Source = "en", Target = "zh-CN", UseContext = true };
                cfg.Service("json").Url = api.Url + "custom";
                cfg.Service("json").SetKey("fixture-token");
                cfg.Terms.Add(new Term { From = "en", Original = "sensor", To = "zh-CN", Translation = "传感器" });
                store.Save(cfg);
                var loaded = store.Load();
                Require(!File.ReadAllText(store.SettingsPath).Contains("fixture-token") && loaded.Service("json").Key() == "fixture-token", "DPAPI settings round-trip");
                var history = new Conversation();
                Require((await translator.Translate("sensor", cfg, history, none)).Text == "传感器", "forward glossary");
                var reverse = cfg.Copy();
                reverse.Source = "zh-CN";
                reverse.Target = "en";
                Require((await translator.Translate("传感器", reverse, history, none)).Text == "sensor", "reverse glossary");
                var answer = await translator.Translate("The sensor works.", cfg, history, none);
                Require(answer.Text == "测试译文" && api.LastBody.Contains("传感器") && api.LastAuth == "Bearer fixture-token", "custom JSON and matching terminology and bearer");
                await translator.Translate("It is blue.", cfg, history, none);
                Require(api.LastBody.Contains("The sensor works."), "same conversation carries previous turn");
                await translator.Translate("A new page.", cfg, new Conversation(), none);
                Require(!api.LastBody.Contains("The sensor works."), "new conversation has independent history");
                cfg.UseContext = false;
                await translator.Translate("Next page.", cfg, history, none);
                Require(api.LastBody.Contains("\"context\":[]"), "context off");
                cfg.Translator = "llm";
                cfg.Service("llm").Url = api.Url + "chat";
                cfg.Service("llm").Model = "fixture";
                cfg.Prompt = "Use formal prose.";
                Require((await translator.Translate("It is blue.", cfg, history, none)).Text == "模型译文" && api.LastBody.Contains("Use formal prose.") && api.LastBody.Contains("\"role\":\"system\""), "chat model and preset prompt");
                cfg.Translator = "libre";
                cfg.Service("libre").Url = api.Url + "libre";
                cfg.Service("libre").SetKey("libre-fixture");
                var termSentence = await translator.Translate("Test sensor.", cfg, history, none);
                Require(termSentence.Text.Contains("传感器") && api.LastBody.Contains("libre-fixture"), "LibreTranslate with embedded glossary");
                cfg.Translator = "json";
                using (var cancel = new CancellationTokenSource(110))
                {
                    cfg.Service("json").Url = api.Url + "slow";
                    var sw = Stopwatch.StartNew();
                    try
                    {
                        await translator.Translate("Test cancellation", cfg, history, cancel.Token);
                        throw new Exception("cancellation missing");
                    }
                    catch (OperationCanceledException) { Require(sw.ElapsedMilliseconds < 1000, "cancel in-flight HTTP, ms=" + sw.ElapsedMilliseconds); }
                }
                cfg.Service("json").Url = api.Url + "error";
                var files = new DocumentTranslation(store, translator);
                string txt = Path.Combine(root, "source.txt"), dest = Path.Combine(root, "output.txt");
                File.WriteAllText(txt, "Input here.\r\n\r\nSecond line.");
                File.WriteAllText(dest, "existing");
                try
                {
                    await files.Translate(txt, dest, cfg, null, none);
                    throw new Exception("HTTP failure missing");
                }
                catch (System.Net.Http.HttpRequestException ex) { Require(ex.Message.Contains("429") && File.ReadAllText(dest) == "existing", "quota error preserves existing output"); }
                cfg.Service("json").Url = api.Url + "custom";
                await files.Translate(txt, dest, cfg, null, none);
                Require(File.ReadAllText(dest) == "测试译文\r\n\r\n测试译文" && File.ReadAllText(txt).StartsWith("Input"), "TXT preserves line endings, source and output");
                string srt = Path.ChangeExtension(txt, "srt"), srtOut = Path.ChangeExtension(dest, "srt");
                File.WriteAllText(srt, "1\r\n00:00:01,000 --> 00:00:03,000\r\nThe sensor.\r\n");
                await files.Translate(srt, srtOut, cfg, null, none);
                Require(File.ReadAllText(srtOut) == "1\r\n00:00:01,000 --> 00:00:03,000\r\n测试译文\r\n", "SRT timing and cue structure");
                string docx = Path.ChangeExtension(txt, "docx"), docxOut = Path.ChangeExtension(dest, "docx");
                MakeDocx(docx);
                await files.Translate(docx, docxOut, cfg, null, none);
                using (var zip = ZipFile.OpenRead(docxOut))
                using (var part = zip.GetEntry("word/document.xml").Open())
                {
                    var xml = XDocument.Load(part);
                    Require(xml.Descendants().Any(e => e.Name.LocalName == "tbl") && xml.Descendants().Count(e => e.Name.LocalName == "t" && e.Value == "测试译文") == 2 && zip.GetEntry("[Content_Types].xml") != null, "DOCX paragraphs and table and package parts");
                }
                cfg.Service("json").Url = api.Url + "slow";
                using (var cancel = new CancellationTokenSource(90))
                {
                    try
                    {
                        await files.Translate(txt, dest, cfg, null, cancel.Token);
                        throw new Exception("file cancellation missing");
                    }
                    catch (OperationCanceledException) { Require(File.ReadAllText(dest) == "测试译文\r\n\r\n测试译文", "cancelled output preserved"); }
                }
                Require(!Directory.EnumerateFiles(store.Work).Any() && !Directory.EnumerateFiles(root, "*.part").Any(), "staging cleaned on success, cancellation and failure");
                cfg.Ocr = "http";
                cfg.Asr = "http";
                cfg.Tts = "http";
                foreach (string id in new[] { "ocr", "asr", "tts" })
                    cfg.Service(id).Url = api.Url + id;
                using (var picture = Picture("Good morning."))
                    Require(await media.Ocr(picture, "test.png", cfg, none) == "protocol text" && api.LastBody.Contains("image/png"), "HTTP OCR multipart");
                using (var pcm = new MemoryStream(TestApi.TinyWav()))
                    Require(await media.Transcribe(pcm, "test.wav", cfg, none) == "protocol text" && api.LastBody.Contains("audio/wav"), "HTTP speech transcription multipart");
                byte[] audio = await media.Synthesize("Good morning.", "en", cfg, none);
                Require(Encoding.ASCII.GetString(audio, 0, 4) == "RIFF" && api.LastBody.Contains("\"response_format\":\"wav\""), "HTTP speech synthesis");
            }
        }
    }
    internal static MemoryStream Picture(string text)
    {
        var output = new MemoryStream();
        using (var bitmap = new Bitmap(760, 145))
        using (var g = Graphics.FromImage(bitmap))
        using (var font = new Font(text.Any(c => c > 127) ? "Microsoft YaHei UI" : "Arial", 43))
        {
            g.Clear(Color.White);
            g.DrawString(text, font, Brushes.Black, 16, 27);
            bitmap.Save(output, ImageFormat.Png);
        }
        output.Position = 0;
        return output;
    }
    private static void MakeDocx(string path)
    {
        using (var zip = ZipFile.Open(path, ZipArchiveMode.Create))
        {
            void Part(string name, string value)
            {
                using (var writer = new StreamWriter(zip.CreateEntry(name).Open()))
                    writer.Write(value);
            }
            Part("[Content_Types].xml", "<Types xmlns=\"http://schemas.openxmlformats.org/package/2006/content-types\"><Default Extension=\"rels\" ContentType=\"application/vnd.openxmlformats-package.relationships+xml\"/><Override PartName=\"/word/document.xml\" ContentType=\"application/vnd.openxmlformats-officedocument.wordprocessingml.document.main+xml\"/></Types>");
            Part("_rels/.rels", "<Relationships xmlns=\"http://schemas.openxmlformats.org/package/2006/relationships\"><Relationship Id=\"r1\" Type=\"http://schemas.openxmlformats.org/officeDocument/2006/relationships/officeDocument\" Target=\"word/document.xml\"/></Relationships>");
            Part("word/document.xml", "<w:document xmlns:w=\"http://schemas.openxmlformats.org/wordprocessingml/2006/main\"><w:body><w:p><w:r><w:t>Hello </w:t></w:r><w:r><w:t>world.</w:t></w:r></w:p><w:tbl><w:tr><w:tc><w:p><w:r><w:t>Second sentence.</w:t></w:r></w:p></w:tc></w:tr></w:tbl></w:body></w:document>");
        }
    }
}

internal sealed class TestApi : IDisposable
{
    private readonly HttpListener listener = new HttpListener();
    internal string Url
    {
        get;
    }
    internal volatile string LastBody = "", LastAuth = "";
    internal TestApi()
    {
        var port = new TcpListener(IPAddress.Loopback, 0);
        port.Start();
        Url = "http://127.0.0.1:" + ((IPEndPoint)port.LocalEndpoint).Port + "/";
        port.Stop();
        listener.Prefixes.Add(Url);
        listener.Start();
        _ = Accept();
    }
    private async Task Accept()
    {
        while (listener.IsListening)
        {
            try
            {
                var context = await listener.GetContextAsync().ConfigureAwait(false);
                _ = Respond(context);
            }
            catch (HttpListenerException) { return; }
            catch (ObjectDisposedException) { return; }
        }
    }
    private async Task Respond(HttpListenerContext c)
    {
        try
        {
            string body;
            using (var reader = new StreamReader(c.Request.InputStream, Encoding.UTF8))
                body = await reader.ReadToEndAsync();
            LastBody = body;
            LastAuth = c.Request.Headers["Authorization"];
            string path = c.Request.Url.AbsolutePath;
            bool delayed = path == "/interactive" && body.Contains("wait for replacement");
            if (delayed) await Task.Delay(1000);
            if (path == "/long-tts" && body.Contains("delay synthesis")) await Task.Delay(1100);
            if (path == "/slow")
                await Task.Delay(2000);
            if (path == "/error")
                c.Response.StatusCode = 429;
            string text = delayed ? "{\"translation\":\"迟到译文\"}" : path == "/chat" ? "{\"choices\":[{\"message\":{\"content\":\"模型译文\"}}]}" :
                path == "/libre" ? "{\"translatedText\":\"测试\"}" : (path == "/asr" || path == "/ocr") ? "{\"text\":\"protocol text\"}" : "{\"translation\":\"测试译文\"}";
            bool speech = path == "/tts" || path == "/long-tts";
            byte[] data = speech ? TinyWav(path == "/long-tts" ? 8000 : 10) : Encoding.UTF8.GetBytes(text);
            c.Response.ContentType = speech ? "audio/wav" : "application/json; charset=utf-8";
            c.Response.ContentLength64 = data.Length;
            await c.Response.OutputStream.WriteAsync(data, 0, data.Length);
            c.Response.Close();
        }
        catch (Exception ex) when (ex is HttpListenerException || ex is ObjectDisposedException || ex is IOException || ex is InvalidOperationException) { }
    }
    internal static byte[] TinyWav(int milliseconds = 10)
    {
        using (var stream = new MemoryStream())
        using (var w = new BinaryWriter(stream))
        {
            void Tag(string s) => w.Write(Encoding.ASCII.GetBytes(s));
            Tag("RIFF");
            int bytes = milliseconds * 32;
            w.Write(36 + bytes);
            Tag("WAVE");
            Tag("fmt ");
            w.Write(16);
            w.Write((short)1);
            w.Write((short)1);
            w.Write(16000);
            w.Write(32000);
            w.Write((short)2);
            w.Write((short)16);
            Tag("data");
            w.Write(bytes);
            w.Write(new byte[bytes]);
            return stream.ToArray();
        }
    }
    public void Dispose() => listener.Close();
}
