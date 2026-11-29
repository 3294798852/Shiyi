using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Runtime.InteropServices;
using System.Text.RegularExpressions;

namespace Shiyi
{
    internal static class Languages
    {
        internal static readonly Dictionary<string, string> Names = new Dictionary<string, string>
        {
            ["zh-CN"] = "简体中文",
            ["zh-TW"] = "繁體中文",
            ["en"] = "英语",
            ["ja"] = "日语",
            ["ko"] = "韩语",
            ["fr"] = "法语",
            ["de"] = "德语",
            ["es"] = "西班牙语",
            ["it"] = "意大利语",
            ["pt"] = "葡萄牙语",
            ["ru"] = "俄语",
            ["ar"] = "阿拉伯语",
            ["hi"] = "印地语",
            ["tr"] = "土耳其语",
            ["vi"] = "越南语",
            ["th"] = "泰语",
            ["id"] = "印尼语",
            ["nl"] = "荷兰语",
            ["pl"] = "波兰语",
            ["uk"] = "乌克兰语"
        };
        internal static string Name(string code) => Names.TryGetValue(code, out var name) ? name : code;
        internal static string Base(string code) => code.Split('-')[0].ToLowerInvariant();
        internal static string Normalize(string code)
        {
            if (string.IsNullOrWhiteSpace(code))
                return "";
            code = code.Trim().Replace('_', '-');
            if (Base(code) == "zh")
                return Regex.IsMatch(code, "Hant|TW|HK|MO", RegexOptions.IgnoreCase) ? "zh-TW" : "zh-CN";
            try
            {
                return CultureInfo.GetCultureInfo(code).Name;
            }
            catch (CultureNotFoundException) { return Base(code) + code.Substring(code.Split('-')[0].Length); }
        }
        internal static IEnumerable<string> Extras(string value) =>
            (value ?? "").Split(new[] { ' ', ',', ';', '\r', '\n', '，' }, StringSplitOptions.RemoveEmptyEntries).Select(Normalize).Distinct(StringComparer.OrdinalIgnoreCase);
        internal static bool Valid(string code) => Regex.IsMatch(code ?? "", @"^[A-Za-z]{2,3}(-[a-zA-Z0-9]{2,8})*$");
        internal static string Locale(string code)
        {
            try
            {
                return CultureInfo.CreateSpecificCulture(code).Name;
            }
            catch (CultureNotFoundException) { return code; }
        }

        internal static string Detect(string text)
        {
            string sample = text.Length > 1600 ? text.Substring(0, 1600) : text;
            if (Regex.IsMatch(sample, @"[\u3040-\u30ff]"))
                return "ja";
            if (Regex.IsMatch(sample, @"[\uac00-\ud7af\u1100-\u11ff]"))
                return "ko";
            string found = NativeLanguage(sample);
            bool han = Regex.IsMatch(sample, @"[\u3400-\u9fff]");
            if (han && (found.Length == 0 || Base(found) == "zh" || sample.Count(c => c >= 0x3400 && c <= 0x9fff) * 3 >= sample.Count(char.IsLetter)))
                return Base(found) == "zh" ? Normalize(found) : "zh-CN";
            if (found.Length != 0 && found != "und")
                return Base(found) == "zh" ? Normalize(found) : Base(found);
            return "en";
        }

        [StructLayout(LayoutKind.Sequential)]
        private struct EnumOptions
        {
            public UIntPtr Size;
            public IntPtr Category, InputLanguage, OutputLanguage, InputScript, OutputScript, InputType, OutputType, Guid;
            public uint Flags;
        }
        [StructLayout(LayoutKind.Sequential)]
        private struct PropertyBag
        {
            public UIntPtr Size;
            public IntPtr Ranges;
            public uint Count;
            public IntPtr ServiceData;
            public uint ServiceSize;
            public IntPtr CallerData;
            public uint CallerSize;
            public IntPtr Context;
        }
        [StructLayout(LayoutKind.Sequential)]
        private struct DataRange
        {
            public uint Start, End;
            public IntPtr Description;
            public uint DescriptionLength;
            public IntPtr Data;
            public uint DataSize;
            public IntPtr ContentType, Actions;
            public uint ActionCount;
            public IntPtr DisplayNames;
        }

        [DllImport("elscore")] private static extern int MappingGetServices(ref EnumOptions options, out IntPtr services, out uint count);
        [DllImport("elscore", CharSet = CharSet.Unicode)] private static extern int MappingRecognizeText(IntPtr service, string text, uint length, uint index, IntPtr options, ref PropertyBag bag);
        [DllImport("elscore")] private static extern int MappingFreePropertyBag(ref PropertyBag bag);
        [DllImport("elscore")] private static extern int MappingFreeServices(IntPtr services);

        private static string NativeLanguage(string text)
        {
            IntPtr guid = Marshal.AllocHGlobal(16), services = IntPtr.Zero;
            try
            {
                Marshal.StructureToPtr(new Guid("cf7e00b1-909b-4d95-a8f4-611f7c377702"), guid, false);
                var options = new EnumOptions { Size = (UIntPtr)Marshal.SizeOf(typeof(EnumOptions)), Guid = guid };
                if (MappingGetServices(ref options, out services, out var count) < 0 || count == 0)
                    return "";
                var bag = new PropertyBag { Size = (UIntPtr)Marshal.SizeOf(typeof(PropertyBag)) };
                if (MappingRecognizeText(services, text, (uint)text.Length, 0, IntPtr.Zero, ref bag) < 0)
                    return "";
                try
                {
                    if (bag.Count == 0)
                        return "";
                    var range = Marshal.PtrToStructure<DataRange>(bag.Ranges);
                    return Marshal.PtrToStringUni(range.Data) ?? "";
                }
                finally { MappingFreePropertyBag(ref bag); }
            }
            finally { if (services != IntPtr.Zero) MappingFreeServices(services); Marshal.FreeHGlobal(guid); }
        }
    }
}
