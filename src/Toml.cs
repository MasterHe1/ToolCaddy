using System;
using System.Collections.Generic;
using System.Text;

namespace ToolCaddy
{
    /// <summary>
    /// 极简 TOML 子集解析器（约 200 行，零第三方依赖）。
    /// 支持：# 注释 / 裸键 / 单引号字面串 / 双引号基本串 / 布尔 / 整数 /
    ///       数组 / [table] / [a.'b'] / [[array of table]] / { inline = table }。
    /// 未知键忽略；缺失键由调用方给默认值。
    /// </summary>
    public static class Toml
    {
        public static Dictionary<string, object> Parse(string text)
        {
            Dictionary<string, object> root = new Dictionary<string, object>(StringComparer.Ordinal);
            Dictionary<string, object> cur = root;
            if (text == null) return root;
            string[] lines = text.Replace("\r\n", "\n").Replace("\r", "\n").Split('\n');
            for (int li = 0; li < lines.Length; li++)
            {
                string line = StripComment(lines[li]).Trim();
                if (line.Length == 0) continue;
                if (line.StartsWith("[[", StringComparison.Ordinal))
                {
                    int end = line.IndexOf("]]", StringComparison.Ordinal);
                    if (end < 0) continue;
                    cur = OpenTableArray(root, line.Substring(2, end - 2).Trim());
                }
                else if (line[0] == '[')
                {
                    int end = line.IndexOf(']');
                    if (end < 0) continue;
                    cur = OpenTable(root, line.Substring(1, end - 1).Trim());
                }
                else
                {
                    int eq = FindEq(line);
                    if (eq < 0) continue;
                    string key = Unquote(line.Substring(0, eq).Trim());
                    cur[key] = new ValueParser(line.Substring(eq + 1)).Parse();
                }
            }
            return root;
        }

        // ── 行级辅助 ────────────────────────────────────────────────────────
        private static string StripComment(string s)
        {
            bool sq = false, dq = false;
            for (int i = 0; i < s.Length; i++)
            {
                char c = s[i];
                if (c == '\'' && !dq) sq = !sq;
                else if (c == '"' && !sq) dq = !dq;
                else if (c == '#' && !sq && !dq) return s.Substring(0, i);
            }
            return s;
        }

        private static int FindEq(string s)
        {
            bool sq = false, dq = false;
            for (int i = 0; i < s.Length; i++)
            {
                char c = s[i];
                if (c == '\'' && !dq) sq = !sq;
                else if (c == '"' && !sq) dq = !dq;
                else if (c == '=' && !sq && !dq) return i;
            }
            return -1;
        }

        private static List<string> SplitPath(string name)
        {
            List<string> parts = new List<string>();
            StringBuilder sb = new StringBuilder();
            bool sq = false, dq = false;
            for (int i = 0; i < name.Length; i++)
            {
                char c = name[i];
                if (c == '\'' && !dq) sq = !sq;
                else if (c == '"' && !sq) dq = !dq;
                if (c == '.' && !sq && !dq) { parts.Add(Unquote(sb.ToString().Trim())); sb.Length = 0; }
                else sb.Append(c);
            }
            if (sb.Length > 0) parts.Add(Unquote(sb.ToString().Trim()));
            return parts;
        }

        private static Dictionary<string, object> NewDict()
        {
            return new Dictionary<string, object>(StringComparer.Ordinal);
        }

        private static Dictionary<string, object> OpenTable(Dictionary<string, object> root, string name)
        {
            Dictionary<string, object> cur = root;
            List<string> parts = SplitPath(name);
            for (int i = 0; i < parts.Count; i++)
            {
                string p = parts[i];
                object o;
                if (!cur.TryGetValue(p, out o))
                {
                    Dictionary<string, object> nd = NewDict();
                    cur[p] = nd; cur = nd;
                }
                else
                {
                    Dictionary<string, object> d = o as Dictionary<string, object>;
                    if (d != null) { cur = d; continue; }
                    List<object> lst = o as List<object>;
                    if (lst != null && lst.Count > 0)
                    {
                        Dictionary<string, object> last = lst[lst.Count - 1] as Dictionary<string, object>;
                        if (last != null) { cur = last; continue; }
                    }
                    Dictionary<string, object> nd2 = NewDict();
                    cur[p] = nd2; cur = nd2;
                }
            }
            return cur;
        }

        private static Dictionary<string, object> OpenTableArray(Dictionary<string, object> root, string name)
        {
            Dictionary<string, object> cur = root;
            List<string> parts = SplitPath(name);
            for (int i = 0; i < parts.Count - 1; i++)
            {
                string p = parts[i];
                object o;
                if (!cur.TryGetValue(p, out o))
                {
                    Dictionary<string, object> nd = NewDict();
                    cur[p] = nd; cur = nd;
                }
                else
                {
                    Dictionary<string, object> d = o as Dictionary<string, object>;
                    if (d != null) cur = d;
                    else { Dictionary<string, object> nd2 = NewDict(); cur[p] = nd2; cur = nd2; }
                }
            }
            string last = parts[parts.Count - 1];
            object arrObj;
            List<object> arr;
            if (!cur.TryGetValue(last, out arrObj)) { arr = new List<object>(); cur[last] = arr; }
            else { arr = arrObj as List<object>; if (arr == null) { arr = new List<object>(); cur[last] = arr; } }
            Dictionary<string, object> item = NewDict();
            arr.Add(item);
            return item;
        }

        private static string Unquote(string s)
        {
            if (s.Length >= 2)
            {
                char a = s[0];
                if (a == '\'' && s[s.Length - 1] == '\'') return s.Substring(1, s.Length - 2);
                if (a == '"' && s[s.Length - 1] == '"') return s.Substring(1, s.Length - 2);
            }
            return s;
        }

        // ── 值解析 ──────────────────────────────────────────────────────────
        private class ValueParser
        {
            private readonly string s;
            private int i;
            public ValueParser(string s) { this.s = s; this.i = 0; }

            private void SkipWs() { while (i < s.Length && (s[i] == ' ' || s[i] == '\t')) i++; }

            public object Parse()
            {
                SkipWs();
                if (i >= s.Length) return "";
                char c = s[i];
                if (c == '\'') return ReadLiteral();
                if (c == '"') return ReadBasic();
                if (c == '[') return ReadArray();
                if (c == '{') return ReadInline();
                int start = i;
                while (i < s.Length && s[i] != ',' && s[i] != ']' && s[i] != '}') i++;
                return ParseScalar(s.Substring(start, i - start).Trim());
            }

            private static object ParseScalar(string tok)
            {
                if (tok == "true") return true;
                if (tok == "false") return false;
                long n;
                if (tok.Length > 0 && long.TryParse(tok, out n)) return n;
                return tok;
            }

            private string ReadLiteral()
            {
                i++;
                int start = i;
                while (i < s.Length && s[i] != '\'') i++;
                string r = s.Substring(start, i - start);
                if (i < s.Length) i++;
                return r;
            }

            private string ReadBasic()
            {
                i++;
                StringBuilder sb = new StringBuilder();
                while (i < s.Length && s[i] != '"')
                {
                    char c = s[i];
                    if (c == '\\' && i + 1 < s.Length)
                    {
                        i++;
                        char e = s[i];
                        if (e == 'n') sb.Append('\n');
                        else if (e == 'r') sb.Append('\r');
                        else if (e == 't') sb.Append('\t');
                        else if (e == '"') sb.Append('"');
                        else if (e == '\\') sb.Append('\\');
                        else sb.Append(e);
                    }
                    else sb.Append(c);
                    i++;
                }
                if (i < s.Length) i++;
                return sb.ToString();
            }

            private object ReadArray()
            {
                i++;
                List<object> list = new List<object>();
                while (true)
                {
                    SkipWs();
                    if (i >= s.Length) break;
                    if (s[i] == ']') { i++; break; }
                    list.Add(Parse());
                    SkipWs();
                    if (i < s.Length && s[i] == ',') { i++; continue; }
                    if (i < s.Length && s[i] == ']') { i++; break; }
                    if (i >= s.Length) break;
                }
                return list;
            }

            private object ReadInline()
            {
                i++;
                Dictionary<string, object> d = NewDict();
                while (true)
                {
                    SkipWs();
                    if (i >= s.Length) break;
                    if (s[i] == '}') { i++; break; }
                    int start = i;
                    bool sq = false, dq = false;
                    while (i < s.Length)
                    {
                        char c = s[i];
                        if (c == '\'' && !dq) sq = !sq;
                        else if (c == '"' && !sq) dq = !dq;
                        else if (c == '=' && !sq && !dq) break;
                        i++;
                    }
                    string key = Unquote(s.Substring(start, i - start).Trim());
                    if (i < s.Length) i++;
                    object val = Parse();
                    d[key] = val;
                    SkipWs();
                    if (i < s.Length && s[i] == ',') { i++; continue; }
                    if (i < s.Length && s[i] == '}') { i++; break; }
                    if (i >= s.Length) break;
                }
                return d;
            }
        }
    }
}