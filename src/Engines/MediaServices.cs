using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Net.Http;
using System.Net.Http.Headers;
using System.Speech.Recognition;
using System.Text;
using System.Text.RegularExpressions;
using System.Threading;
using System.Threading.Tasks;
using System.Xml.Linq;
using Windows.Globalization;
using Windows.Graphics.Imaging;
using Windows.Media.Capture;
using Windows.Media.Core;
using Windows.Media.MediaProperties;
using Windows.Media.Playback;
using Windows.Media.Ocr;
using Windows.Media.SpeechSynthesis;
using Windows.Storage.Streams;

namespace Shiyi
{
    internal sealed class MediaServices
    {
        private readonly Transport net;
        private readonly Store store;
        private readonly Dictionary<string, CloudVoice[]> azureVoices = new Dictionary<string, CloudVoice[]>();
        internal MediaServices(Transport net, Store store)
        {
            this.net = net;
            this.store = store;
        }
        private sealed class TextReply
        {
            public string text
            {
                get; set;
            }
            public string DisplayText
            {
                get; set;
            }
            public string RecognitionStatus
            {
                get; set;
            }
        }
        private sealed class CloudVoice
        {
            public string ShortName
            {
                get; set;
            }
            public string Locale
            {
                get; set;
            }
        }
        internal async Task<string> Ocr(Stream input, string filename, Options o, CancellationToken token)
        {
            token.ThrowIfCancellationRequested();
            string lang = o.OcrLanguage == "auto" ? o.Source : o.OcrLanguage;
            if (o.Ocr == "tesseract")
                return await ToolText(input, filename, o, true, lang, token).ConfigureAwait(false);
            if (o.Ocr == "http")
                return await Upload(input, filename, "ocr", lang, o, token).ConfigureAwait(false);
            OcrEngine engine;
            if (lang == "auto")
                engine = OcrEngine.TryCreateFromUserProfileLanguages() ?? OcrEngine.AvailableRecognizerLanguages.Select(OcrEngine.TryCreateFromLanguage).FirstOrDefault(x => x != null);
            else
                engine = OcrEngine.TryCreateFromLanguage(new Language(Languages.Locale(lang)));
            if (engine == null)
                throw new InvalidOperationException("当前语种缺少 Windows OCR 语言包。可在 Windows 语言设置安装，或在拾译中指定识别语种和引擎。");
            using (var random = input.AsRandomAccessStream())
            {
                var decoder = await BitmapDecoder.CreateAsync(random).AsTask(token).ConfigureAwait(false);
                double scale = Math.Min(1.0, (double)OcrEngine.MaxImageDimension / Math.Max(decoder.PixelWidth, decoder.PixelHeight));
                var transform = new BitmapTransform
                {
                    ScaledWidth = Math.Max(1, (uint)Math.Round(decoder.PixelWidth * scale)),
                    ScaledHeight = Math.Max(1, (uint)Math.Round(decoder.PixelHeight * scale))
                };
                using (var bitmap = await decoder.GetSoftwareBitmapAsync(BitmapPixelFormat.Bgra8, BitmapAlphaMode.Ignore, transform,
                    ExifOrientationMode.RespectExifOrientation, ColorManagementMode.DoNotColorManage).AsTask(token).ConfigureAwait(false))
                {
                    var result = await engine.RecognizeAsync(bitmap).AsTask(token).ConfigureAwait(false);
                    string text = string.Join(Environment.NewLine, result.Lines.Select(line => Regex.Replace(line.Text,
                        @"(?<=[\u3400-\u9fff，。！？：；、（）《》]) +(?=[\u3400-\u9fff，。！？：；、（）《》])", "")));
                    return Transport.Required(text, "图片文字");
                }
            }
        }

        internal static string SpokenLanguage(Options o)
        {
            if (!string.IsNullOrWhiteSpace(o.SpeechLanguage))
                return Languages.Locale(o.SpeechLanguage);
            return Languages.Locale(o.Source == "auto" ? CultureInfo.CurrentUICulture.Name : o.Source);
        }
        internal async Task<string> Transcribe(Stream input, string filename, Options o, CancellationToken token)
        {
            token.ThrowIfCancellationRequested();
            string locale = SpokenLanguage(o);
            string hint = string.IsNullOrWhiteSpace(o.SpeechLanguage) && o.Source == "auto" ? "auto" : Languages.Base(locale);
            if (o.Asr == "whisper")
                return await ToolText(input, filename, o, false, hint, token).ConfigureAwait(false);
            if (o.Asr == "http")
                return await Upload(input, filename, "asr", hint, o, token).ConfigureAwait(false);
            if (o.Asr == "azure")
            {
                int rate = AzurePcmRate(input);
                string url = "https://" + Region(o) + ".stt.speech.microsoft.com/speech/recognition/conversation/cognitiveservices/v1?language=" + Uri.EscapeDataString(locale);
                var request = AzureRequest(HttpMethod.Post, url, o);
                request.Content = new StreamContent(input);
                request.Content.Headers.ContentType = MediaTypeHeaderValue.Parse($"audio/wav; codecs=\"audio/pcm\"; samplerate={rate}");
                var reply = await net.Read<TextReply>(request, token).ConfigureAwait(false);
                if (reply?.RecognitionStatus != "Success")
                    throw new InvalidOperationException("Azure 语音识别：" + (reply?.RecognitionStatus ?? "无结果"));
                return Transport.Required(reply.DisplayText, "DisplayText");
            }
            var recognizers = SpeechRecognitionEngine.InstalledRecognizers();
            var info = recognizers.FirstOrDefault(r => string.Equals(r.Culture.Name, locale, StringComparison.OrdinalIgnoreCase))
                ?? recognizers.FirstOrDefault(r => r.Culture.TwoLetterISOLanguageName == Languages.Base(locale));
            if (info == null)
                throw new InvalidOperationException("缺少 " + locale + " 的 Windows 语音识别器。可安装语音语言包或选择 Whisper。");
            using (var engine = new SpeechRecognitionEngine(info))
            {
                engine.LoadGrammar(new DictationGrammar());
                engine.SetInputToWaveStream(input);
                var done = new TaskCompletionSource<string>(TaskCreationOptions.RunContinuationsAsynchronously);
                var words = new List<string>();
                engine.SpeechRecognized += (s, e) => words.Add(e.Result.Text);
                engine.RecognizeCompleted += (s, e) =>
                {
                    if (e.Error != null)
                        done.TrySetException(e.Error);
                    else if (e.Cancelled)
                        done.TrySetCanceled();
                    else
                        done.TrySetResult(string.Join(Languages.Base(locale) == "zh" ? "" : " ", words));
                };
                engine.RecognizeAsync(RecognizeMode.Multiple);
                using (token.Register(() => engine.RecognizeAsyncCancel()))
                    return Transport.Required(await done.Task.ConfigureAwait(false), "语音文字");
            }
        }

        private static int AzurePcmRate(Stream input)
        {
            const string formatError = "Azure 短音频识别需要 8 或 16 kHz、单声道、16 位 PCM WAV。";
            long origin = input.Position;
            try
            {
                using (var reader = new BinaryReader(input, Encoding.ASCII, true))
                {
                    string Tag() => Encoding.ASCII.GetString(reader.ReadBytes(4));
                    if (Tag() != "RIFF")
                        throw new InvalidDataException(formatError);
                    reader.ReadUInt32();
                    if (Tag() != "WAVE")
                        throw new InvalidDataException(formatError);
                    int rate = 0;
                    while (input.Position + 8 <= input.Length)
                    {
                        string id = Tag();
                        uint length = reader.ReadUInt32();
                        long start = input.Position;
                        if (start + length > input.Length)
                            throw new InvalidDataException("WAV 数据不完整。");
                        if (id == "fmt " && length >= 16)
                        {
                            ushort kind = reader.ReadUInt16(), channels = reader.ReadUInt16();
                            rate = reader.ReadInt32();
                            input.Position = start + 14;
                            ushort bits = reader.ReadUInt16();
                            bool pcm = kind == 1;
                            if (kind == 65534 && length >= 40)
                            {
                                input.Position = start + 24;
                                pcm = new Guid(reader.ReadBytes(16)) == new Guid("00000001-0000-0010-8000-00aa00389b71");
                            }
                            if (!pcm || channels != 1 || bits != 16 || (rate != 8000 && rate != 16000))
                                throw new InvalidDataException(formatError);
                        }
                        if (id == "data" && rate > 0)
                        {
                            if (length > rate * 2 * 60)
                                throw new InvalidDataException("这段音频超过 Azure 短音频接口的 60 秒上限。请截取短片段，或使用 Windows / Whisper 转写。");
                            return rate;
                        }
                        input.Position = start + length + (length & 1);
                    }
                    throw new InvalidDataException(formatError);
                }
            }
            finally { input.Position = origin; }
        }

        private async Task<string> Upload(Stream input, string filename, string type, string lang, Options o, CancellationToken token)
        {
            var api = o.Service(type);
            var request = Transport.Request(HttpMethod.Post, api.Url, api.Key());
            var form = new MultipartFormDataContent();
            request.Content = form;
            var file = new StreamContent(input);
            string ext = Path.GetExtension(filename).ToLowerInvariant();
            file.Headers.ContentType = new MediaTypeHeaderValue(type == "asr" ? "audio/wav" :
                ext == ".jpg" || ext == ".jpeg" ? "image/jpeg" : ext == ".png" ? "image/png" : ext == ".bmp" ? "image/bmp" : "application/octet-stream");
            form.Add(file, "file", "input" + ext);
            if (lang != "auto" || type == "ocr")
                form.Add(new StringContent(lang), "language");
            if (api.Model.Length > 0)
                form.Add(new StringContent(api.Model), "model");
            var reply = await net.Read<TextReply>(request, token).ConfigureAwait(false);
            return Transport.Required(reply?.text, "text");
        }
        private async Task<string> ToolText(Stream input, string filename, Options o, bool ocr, string lang, CancellationToken token)
        {
            string path = store.Scratch(Path.GetExtension(filename)), output = store.Scratch("");
            string Q(string s) => OwnedProcess.Quote(s);
            try
            {
                using (var file = File.Create(path))
                    await input.CopyToAsync(file, 81920, token).ConfigureAwait(false);
                string args = ocr ? Q(path) + " " + Q(output) + " -l " + Q(o.TesseractLanguage)
                    + (string.IsNullOrWhiteSpace(o.TesseractData) ? "" : " --tessdata-dir " + Q(o.TesseractData))
                    : "-m " + Q(o.WhisperModel) + " -f " + Q(path) + " -l " + Q(lang) + " -nt -otxt -of " + Q(output);
                await OwnedProcess.Run(ocr ? o.TesseractExe : o.WhisperExe, args, token).ConfigureAwait(false);
                return Transport.Required(File.ReadAllText(output + ".txt", Encoding.UTF8), ocr ? "图片文字" : "语音文字");
            }
            finally { File.Delete(path); File.Delete(output + ".txt"); }
        }
        internal async Task<byte[]> Synthesize(string text, string lang, Options o, CancellationToken token)
        {
            token.ThrowIfCancellationRequested();
            if (o.Tts == "http")
            {
                var api = o.Service("tts");
                using (var request = Transport.Request(HttpMethod.Post, api.Url, api.Key()))
                {
                    request.Content = Transport.Body(new
                    {
                        model = api.Model,
                        input = text,
                        voice = o.TtsVoice,
                        response_format = "wav"
                    });
                    using (var reply = await net.Send(request, token).ConfigureAwait(false))
                        return await reply.Content.ReadAsByteArrayAsync().ConfigureAwait(false);
                }
            }
            string locale = Languages.Locale(lang);
            if (o.Tts == "azure")
                return await AzureSpeech(text, locale, o, token).ConfigureAwait(false);
            var voices = SpeechSynthesizer.AllVoices;
            var voice = voices.FirstOrDefault(v => string.Equals(v.Language, locale, StringComparison.OrdinalIgnoreCase))
                ?? voices.FirstOrDefault(v => Languages.Base(v.Language) == Languages.Base(lang));
            if (voice == null)
                throw new InvalidOperationException($"Windows 尚未安装{Languages.Name(lang)}朗读声音。可在 Windows 语言设置中添加。");
            using (var synth = new SpeechSynthesizer { Voice = voice })
            using (var audio = await synth.SynthesizeTextToStreamAsync(text).AsTask(token).ConfigureAwait(false))
            using (var stream = audio.AsStreamForRead())
            using (var output = new MemoryStream((int)audio.Size))
            {
                await stream.CopyToAsync(output, 81920, token).ConfigureAwait(false);
                return output.ToArray();
            }
        }
        private static string Region(Options o)
        {
            string region = o.AzureRegion.Trim().ToLowerInvariant();
            if (!Regex.IsMatch(region, @"^[a-z0-9]+$"))
                throw new ArgumentException("请填写 Azure Speech 区域，例如 eastus。");
            return region;
        }
        private static HttpRequestMessage AzureRequest(HttpMethod method, string url, Options o)
        {
            string key = o.Service("azure").Key();
            if (key.Length == 0)
                throw new ArgumentException("请在设置中填写 Azure Speech 资源密钥。");
            var request = Transport.Request(method, url);
            request.Headers.Add("Ocp-Apim-Subscription-Key", key);
            return request;
        }
        private async Task<byte[]> AzureSpeech(string text, string locale, Options o, CancellationToken token)
        {
            string baseUrl = "https://" + Region(o) + ".tts.speech.microsoft.com/cognitiveservices/";
            CloudVoice[] voices;
            lock (azureVoices)
                azureVoices.TryGetValue(baseUrl, out voices);
            if (voices == null)
            {
                voices = await net.Read<CloudVoice[]>(AzureRequest(HttpMethod.Get, baseUrl + "voices/list", o), token).ConfigureAwait(false);
                lock (azureVoices)
                    azureVoices[baseUrl] = voices;
            }
            var voice = voices.FirstOrDefault(v => string.Equals(v.Locale, locale, StringComparison.OrdinalIgnoreCase))
                ?? voices.FirstOrDefault(v => Languages.Base(v.Locale) == Languages.Base(locale));
            if (voice == null)
                throw new InvalidOperationException($"Azure 当前区域没有 {locale} 声音。");
            XNamespace ns = "http://www.w3.org/2001/10/synthesis";
            var ssml = new XElement(ns + "speak", new XAttribute("version", "1.0"), new XAttribute(XNamespace.Xml + "lang", voice.Locale),
                new XElement(ns + "voice", new XAttribute("name", voice.ShortName), text));
            using (var request = AzureRequest(HttpMethod.Post, baseUrl + "v1", o))
            {
                request.Headers.Add("X-Microsoft-OutputFormat", "riff-24khz-16bit-mono-pcm");
                request.Content = new StringContent(ssml.ToString(SaveOptions.DisableFormatting), Encoding.UTF8, "application/ssml+xml");
                using (var response = await net.Send(request, token).ConfigureAwait(false))
                    return await response.Content.ReadAsByteArrayAsync().ConfigureAwait(false);
            }
        }

        private static readonly SemaphoreSlim audioOutput = new SemaphoreSlim(1, 1);
        internal static Task Play(byte[] wav, CancellationToken token, Action started = null) => Task.Run(async () =>
        {
            await audioOutput.WaitAsync(token).ConfigureAwait(false);
            try
            {
                using (var stream = new MemoryStream(wav, false))
                using (var random = stream.AsRandomAccessStream())
                using (var source = MediaSource.CreateFromStream(random, "audio/wav"))
                using (var player = new MediaPlayer())
                {
                    var finished = new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);
                    var session = player.PlaybackSession;
                    var events = new object();
                    bool announced = false, closing = false;
                    void StateChanged(MediaPlaybackSession sender, object args)
                    {
                        lock (events)
                        {
                            if (closing || announced || sender.PlaybackState != MediaPlaybackState.Playing) return;
                            announced = true;
                        }
                        started?.Invoke();
                    }
                    void Ended(MediaPlayer sender, object args) => finished.TrySetResult(true);
                    void Failed(MediaPlayer sender, MediaPlayerFailedEventArgs args) =>
                        finished.TrySetException(new IOException("无法播放音频：" + args.Error + " " + args.ErrorMessage));
                    player.CommandManager.IsEnabled = false;
                    player.MediaEnded += Ended;
                    player.MediaFailed += Failed;
                    if (started != null) session.PlaybackStateChanged += StateChanged;
                    try
                    {
                        using (token.Register(() => finished.TrySetCanceled()))
                        {
                            token.ThrowIfCancellationRequested();
                            player.Source = source;
                            player.Play();
                            await finished.Task.ConfigureAwait(false);
                        }
                    }
                    finally
                    {
                        lock (events) closing = true;
                        if (started != null) session.PlaybackStateChanged -= StateChanged;
                        player.MediaEnded -= Ended;
                        player.MediaFailed -= Failed;
                        player.Pause();
                        player.Source = null;
                    }
                }
            }
            finally { audioOutput.Release(); }
        }, token);

        private static readonly SemaphoreSlim microphone = new SemaphoreSlim(1, 1);
        internal static async Task<MemoryStream> Record(Task stop, CancellationToken token, Action started)
        {
            await microphone.WaitAsync(token);
            try { return await RecordOnDevice(stop, token, started); }
            finally { microphone.Release(); }
        }
        private static async Task<MemoryStream> RecordOnDevice(Task stop, CancellationToken token, Action started)
        {
            using (var capture = new MediaCapture())
            using (var buffer = new InMemoryRandomAccessStream())
            {
                var setup = new MediaCaptureInitializationSettings { StreamingCaptureMode = StreamingCaptureMode.Audio, MediaCategory = MediaCategory.Speech };
                try
                {
                    await capture.InitializeAsync(setup).AsTask(token);
                }
                catch (UnauthorizedAccessException ex) { throw new InvalidOperationException("麦克风访问被拒绝。请在 Windows 麦克风隐私设置中允许桌面应用访问。", ex); }
                var profile = MediaEncodingProfile.CreateWav(AudioEncodingQuality.Low);
                profile.Audio = AudioEncodingProperties.CreatePcm(16000, 1, 16);
                await capture.StartRecordToStreamAsync(profile, buffer).AsTask(token);
                var interrupted = new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);
                MediaCaptureFailedEventHandler failed = (sender, args) => interrupted.TrySetException(new IOException("录音设备：" + args.Message));
                capture.Failed += failed;
                try
                {
                    started();
                    using (token.Register(() => interrupted.TrySetCanceled()))
                        await await Task.WhenAny(stop, interrupted.Task);
                }
                finally { capture.Failed -= failed; await capture.StopRecordAsync().AsTask(); }
                token.ThrowIfCancellationRequested();
                buffer.Seek(0);
                using (var source = buffer.AsStreamForRead())
                {
                    var wav = new MemoryStream((int)buffer.Size);
                    try
                    {
                        await source.CopyToAsync(wav, 81920, token).ConfigureAwait(false);
                        wav.Position = 0;
                        return wav;
                    }
                    catch { wav.Dispose(); throw; }
                }
            }
        }
    }
}
