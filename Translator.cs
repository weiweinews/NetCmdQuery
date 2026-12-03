using System;
using System.Collections.Generic;
using System.IO;
using System.IO.Compression;
using System.Reflection;
using System.Text;
using System.Text.RegularExpressions;

namespace NetCmdQuery
{
    /// <summary>
    /// 离线英汉翻译器：内置网络技术词典 + 命令参考句式规则。
    /// 不联网、不依赖任何外部程序，翻译按钮点击时即时转换。
    /// </summary>
    internal static class OfflineTranslator
    {
        private const string DictResource = "NetCmdQuery.cisco_dict.dat";

        private static Dictionary<string, string> _dict;
        private static Regex _dictRe;
        private static readonly Regex ProtectRe = new Regex(
            @"<[^>]*>|\[[^\]]*\]|\([^)]*\)|\{[^{}]*\}", RegexOptions.Compiled);
        private static readonly Regex SpaceRe = new Regex(@"[ \t]{2,}", RegexOptions.Compiled);
        private static readonly Regex BeforePunctRe = new Regex(@"\s+([，。；：、）])", RegexOptions.Compiled);
        private static readonly Regex SpaceBeforeCjkRe = new Regex(@"\s+(?=[\u4e00-\u9fff])", RegexOptions.Compiled);
        private static readonly Regex SpaceAfterCjkRe = new Regex(@"(?<=[\u4e00-\u9fff])\s+", RegexOptions.Compiled);
        private static readonly Regex PluralRe = new Regex(@"\b(?<w>[A-Za-z]{3,})s\b",
            RegexOptions.Compiled | RegexOptions.IgnoreCase);

        private static readonly RegexOptions RO =
            RegexOptions.Compiled | RegexOptions.IgnoreCase | RegexOptions.Singleline;

        private static void EnsureDict()
        {
            if (_dict != null) return;
            var d = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
            try
            {
                using (Stream st = Assembly.GetExecutingAssembly().GetManifestResourceStream(DictResource))
                {
                    if (st != null)
                    {
                        using (var gz = new GZipStream(st, CompressionMode.Decompress))
                        using (var rd = new StreamReader(gz, Encoding.UTF8))
                        {
                            string line;
                            while ((line = rd.ReadLine()) != null)
                            {
                                if (line.Length == 0) continue;
                                int tab = line.IndexOf('\t');
                                if (tab <= 0) continue;
                                d[line.Substring(0, tab)] = line.Substring(tab + 1);
                            }
                        }
                    }
                }
            }
            catch
            {
                // 词典资源异常时降级为原样输出，绝不影响主程序
            }

            var keys = new List<string>(d.Keys);
            keys.Sort(delegate (string a, string b)
            {
                int c = b.Length.CompareTo(a.Length);
                return c != 0 ? c : string.Compare(a, b, StringComparison.OrdinalIgnoreCase);
            });

            var alt = new StringBuilder();
            foreach (string k in keys)
            {
                if (alt.Length > 0) alt.Append('|');
                // 多词短语允许任意空白；转义其余正则元字符
                string escaped = Regex.Escape(k).Replace(@"\ ", @"\s+");
                alt.Append(@"(?<![A-Za-z0-9])").Append(escaped).Append(@"(?![A-Za-z0-9])");
            }
            _dictRe = alt.Length > 0
                ? new Regex(alt.ToString(), RO)
                : null;
            _dict = d;
        }

        /// <summary>翻译详情面板的某个字段。field: purpose / notes / options</summary>
        public static string Translate(string field, string text)
        {
            if (string.IsNullOrWhiteSpace(text)) return text;
            if (!Regex.IsMatch(text, "[A-Za-z]{2}")) return text; // 已是中文，无需翻译
            EnsureDict();
            if (_dict == null || _dict.Count == 0) return text;

            switch (field)
            {
                case "purpose": return TranslatePurpose(text);
                case "options": return TranslateOptions(text);
                case "notes": return TranslateChunk(text);
                default: return TranslateChunk(text);
            }
        }

        private static string TranslatePurpose(string s)
        {
            string t = s.Trim();
            Match m;

            // To X, use the CMD command in MODE. To Y, use the no form of this command.
            m = Regex.Match(t,
                @"^To\s+(?<x>.+?),\s*use\s+the\s+(?<cmd>.+?)\s+command\s+in\s+(?<mode>.+?)\.\s*To\s+(?<y>.+?),\s*use\s+the\s+no\s+form\s+of\s+this\s+command\.\s*$", RO);
            if (m.Success)
                return "在" + CleanMode(m.Groups["mode"].Value) + "中使用 " + m.Groups["cmd"].Value +
                       " 命令：" + TranslateChunk(m.Groups["x"].Value) + "。取消该配置时：" +
                       TranslateChunk(m.Groups["y"].Value) + "。";

            // To X, use the CMD command in MODE.
            m = Regex.Match(t,
                @"^To\s+(?<x>.+?),\s*use\s+the\s+(?<cmd>.+?)\s+command\s+in\s+(?<mode>.+?)\.\s*$", RO);
            if (m.Success)
                return "在" + CleanMode(m.Groups["mode"].Value) + "中使用 " + m.Groups["cmd"].Value +
                       " 命令：" + TranslateChunk(m.Groups["x"].Value) + "。";

            // To X, use the CMD command.
            m = Regex.Match(t, @"^To\s+(?<x>.+?),\s*use\s+the\s+(?<cmd>.+?)\s+command\.\s*$", RO);
            if (m.Success)
                return "使用 " + m.Groups["cmd"].Value + " 命令：" +
                       TranslateChunk(m.Groups["x"].Value) + "。";

            // Use the CMD command to X.
            m = Regex.Match(t, @"^Use\s+the\s+(?<cmd>.+?)\s+command\s+to\s+(?<x>.+?)\.\s*$", RO);
            if (m.Success)
                return "使用 " + m.Groups["cmd"].Value + " 命令以：" +
                       TranslateChunk(m.Groups["x"].Value) + "。";

            // Use this/the command to X.
            m = Regex.Match(t, @"^Use\s+(?:this|the)\s+command\s+to\s+(?<x>.+?)\.\s*$", RO);
            if (m.Success)
                return "使用此命令以：" + TranslateChunk(m.Groups["x"].Value) + "。";

            // To X, use the no form of this command.
            m = Regex.Match(t, @"^To\s+(?<x>.+?),\s*use\s+the\s+no\s+form\s+of\s+this\s+command\.\s*$", RO);
            if (m.Success)
                return "取消该配置时：" + TranslateChunk(m.Groups["x"].Value) + "。";

            return TranslateChunk(t);
        }

        private static string TranslateOptions(string s)
        {
            string[] parts = s.Split(new char[] { '；' }, StringSplitOptions.RemoveEmptyEntries);
            var sb = new StringBuilder();
            foreach (string raw in parts)
            {
                string part = raw.Trim();
                if (part.Length == 0) continue;
                if (sb.Length > 0) sb.Append("；");
                int dash = part.IndexOf(" — ");
                if (dash >= 0)
                {
                    string left = part.Substring(0, dash).Trim();
                    string right = part.Substring(dash + 3).Trim();
                    sb.Append(left).Append(" — ").Append(TranslateChunk(right));
                }
                else
                {
                    sb.Append(TranslateChunk(part));
                }
            }
            return Cleanup(sb.ToString());
        }

        private static string CleanMode(string mode)
        {
            string v = TranslateChunk(mode.Trim());
            v = v.TrimEnd('.', '。', ' ');
            return v;
        }

        private static string TranslateChunk(string s)
        {
            if (string.IsNullOrEmpty(s)) return s;
            var sb = new StringBuilder();
            int pos = 0;
            foreach (Match pm in ProtectRe.Matches(s))
            {
                if (pm.Index > pos) sb.Append(TranslatePlain(s.Substring(pos, pm.Index - pos)));
                sb.Append(pm.Value); // 命令、参数、括号内容保持原样
                pos = pm.Index + pm.Length;
            }
            if (pos < s.Length) sb.Append(TranslatePlain(s.Substring(pos)));
            return Cleanup(sb.ToString());
        }

        private static string TranslatePlain(string s)
        {
            if (_dictRe != null)
            {
                s = _dictRe.Replace(s, delegate (Match m)
                {
                    string k = Regex.Replace(m.Value, @"\s+", " ").ToLowerInvariant();
                    string zh;
                    return _dict.TryGetValue(k, out zh) ? zh : m.Value;
                });
            }
            // 简单复数回退：configs -> 配置、interfaces -> 接口
            s = PluralRe.Replace(s, delegate (Match m)
            {
                string zh;
                return _dict.TryGetValue(m.Groups["w"].Value, out zh) && zh.Length > 0
                    ? zh : m.Value;
            });
            return s;
        }

        private static string Cleanup(string s)
        {
            if (string.IsNullOrEmpty(s)) return s;
            s = SpaceRe.Replace(s, " ");
            s = BeforePunctRe.Replace(s, "$1");
            // 中文不需要词间空格，去掉汉字两侧多余空白
            s = SpaceBeforeCjkRe.Replace(s, "");
            s = SpaceAfterCjkRe.Replace(s, "");
            // 选项里的破折号后保留一个空格，便于阅读
            s = Regex.Replace(s, @"—(?=[\u4e00-\u9fff])", "— ");
            s = s.Trim();
            // 去掉中文标点前残留的空格与句首孤立助词
            if (s.StartsWith("的", StringComparison.Ordinal) || s.StartsWith("为 ", StringComparison.Ordinal))
                s = s.Substring(s.StartsWith("为 ") ? 2 : 1);
            return s.Trim();
        }
    }
}
