using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Security.Cryptography;
using System.Text;
using System.Threading;
using System.Web.Script.Serialization;

namespace Shiyi
{
    internal static class Json
    {
        private static JavaScriptSerializer Serializer() => new JavaScriptSerializer { MaxJsonLength = int.MaxValue };
        internal static string Write(object value) => Serializer().Serialize(value);
        internal static T Read<T>(string value) => Serializer().Deserialize<T>(value);
    }

    public sealed class Connection
    {
        public string Url { get; set; } = "";
        public string Model { get; set; } = "";
        public string ProtectedKey { get; set; } = "";
        public string Key()
        {
            if (string.IsNullOrEmpty(ProtectedKey))
                return "";
            return Encoding.UTF8.GetString(ProtectedData.Unprotect(Convert.FromBase64String(ProtectedKey), null, DataProtectionScope.CurrentUser));
        }
        public void SetKey(string value)
        {
            ProtectedKey = string.IsNullOrWhiteSpace(value) ? "" : Convert.ToBase64String(
                ProtectedData.Protect(Encoding.UTF8.GetBytes(value.Trim()), null, DataProtectionScope.CurrentUser));
        }
    }

    public sealed class Term
    {
        public string From
        {
            get; set;
        }
        public string Original
        {
            get; set;
        }
        public string To
        {
            get; set;
        }
        public string Translation
        {
            get; set;
        }
    }

    public sealed class Options
    {
        public string Source { get; set; } = "auto";
        public string Target { get; set; } = "pair";
        public string Translator { get; set; } = "memory";
        public string Ocr { get; set; } = "windows";
        public string Asr { get; set; } = "windows";
        public string Tts { get; set; } = "windows";
        public string OcrLanguage { get; set; } = "auto";
        public string SpeechLanguage { get; set; } = "";
        public string TtsVoice { get; set; } = "alloy";
        public string ExtraLanguages { get; set; } = "";
        public bool UseContext
        {
            get; set;
        }
        public bool SpeakAfterVoice { get; set; } = true;
        public string Prompt { get; set; } = "";
        public string OllamaExe { get; set; } = "";
        public string LocalModel { get; set; } = "qwen2.5:3b";
        public string TesseractExe { get; set; } = "";
        public string TesseractData { get; set; } = "";
        public string TesseractLanguage { get; set; } = "chi_sim+eng";
        public string WhisperExe { get; set; } = "";
        public string WhisperModel { get; set; } = "";
        public string AzureRegion { get; set; } = "";
        public List<Term> Terms { get; set; } = new List<Term>();
        public Dictionary<string, Connection> Services { get; set; } = new Dictionary<string, Connection>();
        public Dictionary<string, string> Hotkeys
        {
            get; set;
        } = new Dictionary<string, string>
        {
            ["Open"] = "Ctrl+Alt+T",
            ["Selection"] = "Ctrl+Alt+S",
            ["Clipboard"] = "Ctrl+Alt+V",
            ["Capture"] = "Ctrl+Alt+A"
        };
        public Connection Service(string id)
        {
            if (!Services.TryGetValue(id, out var service))
            {
                service = new Connection();
                if (id == "libre")
                    service.Url = "http://127.0.0.1:5000/translate";
                if (id == "llm")
                {
                    service.Url = "http://127.0.0.1:8080/v1/chat/completions";
                    service.Model = "local-model";
                }
                if (id == "asr")
                {
                    service.Url = "http://127.0.0.1:8081/v1/audio/transcriptions";
                    service.Model = "whisper-1";
                }
                if (id == "tts")
                {
                    service.Url = "http://127.0.0.1:8082/v1/audio/speech";
                    service.Model = "tts-1";
                }
                Services[id] = service;
            }
            return service;
        }
        public Options Copy() => Json.Read<Options>(Json.Write(this));
        public bool HasContext => Translator == "llm" || Translator == "ollama" || Translator == "json";
    }

    internal sealed class Store
    {
        internal string Root
        {
            get;
        }
        internal string Work => Path.Combine(Root, "work");
        internal string Models => Path.Combine(Root, "models");
        internal string SettingsPath => Path.Combine(Root, "settings.json");
        internal Store(string root)
        {
            Root = Path.GetFullPath(root);
            Directory.CreateDirectory(Work);
            CleanWork();
        }
        internal Options Load()
        {
            if (!File.Exists(SettingsPath))
                return new Options();
            var options = Json.Read<Options>(File.ReadAllText(SettingsPath));
            return options ?? throw new InvalidDataException("设置文件缺少内容。");
        }
        internal void Save(Options options)
        {
            string pending = Path.Combine(Work, "settings.new");
            File.WriteAllText(pending, Json.Write(options), new UTF8Encoding(false));
            Commit(pending, SettingsPath);
        }
        internal static void Commit(string pending, string target)
        {
            if (File.Exists(target))
                File.Replace(pending, target, null);
            else
                File.Move(pending, target);
        }
        internal string Scratch(string suffix) => Path.Combine(Work, Guid.NewGuid().ToString("N") + suffix);
        internal void Diagnostic(string filename, string message)
        {
            try { File.WriteAllText(Path.Combine(Root, filename), DateTimeOffset.Now.ToString("O") + Environment.NewLine + message); }
            catch (IOException) { }
            catch (UnauthorizedAccessException) { }
        }
        internal int CleanWork(CancellationToken token = default)
        {
            int pending = 0;
            foreach (string file in Directory.EnumerateFiles(Work))
            {
                token.ThrowIfCancellationRequested();
                try
                {
                    if (Path.GetExtension(file) == ".stage")
                    {
                        string target = File.ReadAllText(file);
                        string expected = ".shiyi-" + Path.GetFileNameWithoutExtension(file) + ".part";
                        if (Path.IsPathRooted(target) && Path.GetFileName(target) == expected)
                            File.Delete(target);
                    }
                    File.Delete(file);
                }
                catch (IOException) { pending++; }
                catch (UnauthorizedAccessException) { pending++; }
            }
            return pending;
        }
        internal static long Size(string dir, CancellationToken token = default) => Directory.Exists(dir)
            ? Directory.EnumerateFiles(dir, "*", SearchOption.AllDirectories).Sum(file =>
            {
                token.ThrowIfCancellationRequested();
                return new FileInfo(file).Length;
            }) : 0;
    }
}
