using System;
using System.Collections.Generic;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Text;
using System.Text.RegularExpressions;
using System.Threading;
using System.Threading.Tasks;
using System.Xml.Linq;

namespace Shiyi
{
    internal sealed class DocumentTranslation
    {
        private readonly Store store;
        private readonly Translator translator;
        internal DocumentTranslation(Store store, Translator translator)
        {
            this.store = store;
            this.translator = translator;
        }
        internal async Task Translate(string source, string target, Options o, IProgress<string> progress, CancellationToken token, CancellationToken request = default)
        {
            source = Path.GetFullPath(source);
            target = Path.GetFullPath(target);
            if (string.Equals(source, target, StringComparison.OrdinalIgnoreCase))
                throw new IOException("请另选输出文件，保留原件。");
            string ext = Path.GetExtension(source).ToLowerInvariant();
            if (!new[] { ".txt", ".srt", ".docx" }.Contains(ext) || !string.Equals(ext, Path.GetExtension(target), StringComparison.OrdinalIgnoreCase))
                throw new IOException("输出扩展名应与输入的 TXT、SRT 或 DOCX 文件一致。");
            string journal = store.Scratch(".stage");
            string pending = Path.Combine(Path.GetDirectoryName(target), ".shiyi-" + Path.GetFileNameWithoutExtension(journal) + ".part");
            File.WriteAllText(journal, pending);
            var context = new Conversation();
            int count = 0;
            async Task<string> Block(string text)
            {
                token.ThrowIfCancellationRequested();
                if (string.IsNullOrWhiteSpace(text))
                    return text;
                progress?.Report("正在翻译第 " + (++count) + " 段…");
                int start = text.Length - text.TrimStart().Length, end = text.TrimEnd().Length;
                var result = await translator.Translate(text.Trim(), o, context, token).ConfigureAwait(false);
                return text.Substring(0, start) + result.Text + text.Substring(end);
            }
            try
            {
                if (ext == ".docx")
                    await Word(source, pending, Block, token).ConfigureAwait(false);
                else
                    await Plain(source, pending, ext == ".srt", Block, token).ConfigureAwait(false);
                token.ThrowIfCancellationRequested();
                request.ThrowIfCancellationRequested();
                Store.Commit(pending, target);
            }
            finally { File.Delete(pending); File.Delete(journal); }
        }
        private static async Task Plain(string source, string pending, bool subtitle, Func<string, Task<string>> block, CancellationToken token)
        {
            using (var reader = new StreamReader(source, new UTF8Encoding(false, true), true))
            {
                reader.Peek();
                using (var writer = new StreamWriter(pending, false, new UTF8Encoding(false)))
                {
                    var line = new StringBuilder();
                    var buffer = new char[8192];
                    int read;
                    bool afterCr = false, cueStart = true, expectClock = false;
                    async Task Finish(string newline)
                    {
                        string s = line.ToString();
                        line.Clear();
                        bool timing = subtitle && Regex.IsMatch(s, @"^\s*\d{1,}:\d{2}:\d{2}[,.]\d{3}\s*-->");
                        bool index = subtitle && cueStart && Regex.IsMatch(s, @"^\s*\d+\s*$");
                        bool structural = timing || index || string.IsNullOrWhiteSpace(s);
                        if (subtitle && expectClock && !timing && !string.IsNullOrWhiteSpace(s))
                            throw new InvalidDataException("SRT 条目缺少有效时间轴。");
                        writer.Write(structural ? s : await block(s).ConfigureAwait(false));
                        writer.Write(newline);
                        cueStart = string.IsNullOrWhiteSpace(s);
                        expectClock = index;
                    }
                    while ((read = reader.Read(buffer, 0, buffer.Length)) > 0)
                    {
                        token.ThrowIfCancellationRequested();
                        for (int i = 0; i < read; i++)
                        {
                            char c = buffer[i];
                            if (afterCr)
                            {
                                await Finish(c == '\n' ? "\r\n" : "\r").ConfigureAwait(false);
                                afterCr = false;
                                if (c == '\n')
                                    continue;
                            }
                            if (c == '\r')
                                afterCr = true;
                            else if (c == '\n')
                                await Finish("\n").ConfigureAwait(false);
                            else
                                line.Append(c);
                        }
                    }
                    if (afterCr || line.Length > 0)
                        await Finish(afterCr ? "\r" : "").ConfigureAwait(false);
                }
            }
        }
        private static readonly XNamespace W = "http://schemas.openxmlformats.org/wordprocessingml/2006/main";
        private static async Task Word(string source, string pending, Func<string, Task<string>> block, CancellationToken token)
        {
            using (var input = File.OpenRead(source))
            using (var output = File.Create(pending))
                await input.CopyToAsync(output, 81920, token).ConfigureAwait(false);
            using (var archive = ZipFile.Open(pending, ZipArchiveMode.Update))
            {
                if (archive.GetEntry("word/document.xml") == null)
                    throw new InvalidDataException("文件缺少 Word 正文。");
                var parts = archive.Entries.Where(e => Regex.IsMatch(e.FullName, @"^word/(document|header\d+|footer\d+|footnotes|endnotes)\.xml$")).ToArray();
                foreach (var part in parts)
                {
                    token.ThrowIfCancellationRequested();
                    XDocument doc;
                    using (var stream = part.Open())
                        doc = XDocument.Load(stream, LoadOptions.PreserveWhitespace);
                    foreach (var para in doc.Descendants(W + "p").ToList())
                    {
                        var group = new List<XElement>();
                        async Task Flush()
                        {
                            if (group.Count == 0)
                                return;
                            string value = string.Concat(group.Select(t => t.Value));
                            if (!string.IsNullOrWhiteSpace(value))
                            {
                                group[0].Value = await block(value).ConfigureAwait(false);
                                group[0].SetAttributeValue(XNamespace.Xml + "space", "preserve");
                                foreach (var t in group.Skip(1))
                                    t.Value = "";
                            }
                            group.Clear();
                        }
                        XElement owner = null;
                        int fieldDepth = 0;
                        foreach (var node in para.Descendants().Where(e => e.Ancestors(W + "p").First() == para))
                        {
                            if (node.Name == W + "fldChar")
                            {
                                await Flush().ConfigureAwait(false);
                                string type = (string)node.Attribute(W + "fldCharType");
                                if (type == "begin")
                                    fieldDepth++;
                                else if (type == "end")
                                    fieldDepth = Math.Max(0, fieldDepth - 1);
                            }
                            if (node.Name == W + "tab" || node.Name == W + "br" || node.Name == W + "drawing" || node.Name == W + "cr")
                                await Flush().ConfigureAwait(false);
                            if (node.Name != W + "t" || fieldDepth > 0 || node.Ancestors(W + "fldSimple").Any())
                                continue;
                            var container = node.Ancestors().FirstOrDefault(e => e.Name == W + "hyperlink" || e.Name == W + "p");
                            if (owner != container)
                            {
                                await Flush().ConfigureAwait(false);
                                owner = container;
                            }
                            group.Add(node);
                        }
                        await Flush().ConfigureAwait(false);
                    }
                    using (var stream = part.Open())
                    {
                        stream.SetLength(0);
                        doc.Save(stream, SaveOptions.DisableFormatting);
                    }
                }
            }
        }
    }
}
