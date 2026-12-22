using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Text;
using System.Text.RegularExpressions;

namespace ToolCaddy
{
    /// <summary>
    /// 保注释的 TOML 逐行改写器（A 方案）。
    ///
    /// 只替换 / 插入 / 删除目标行，其余行（注释、空行、排版、未知键）一律原样保留；
    /// 取值格式与 Python 版 core/tomlcfg.py 对齐：字符串优先单引号字面串、
    /// 数组 [a, b]、内联表 { k = v }、布尔 true/false。
    /// 写盘为原子替换（.tmp → replace），并保持原有的换行风格与 BOM 状态。
    /// </summary>
    public class TomlEdit
    {
        public string Path = "";

        private readonly List<string> _lines = new List<string>();
        private string _nl = "\n";
        private bool _endNl = true;
        private bool _bom;

        private static readonly Regex BareKey = new Regex("^[A-Za-z0-9_-]+$");

        // ══ 载入 / 保存 ═══════════════════════════════════════════════════
        public static TomlEdit Load(string path)
        {
            TomlEdit e = new TomlEdit();
            e.Path = path;
            if (!File.Exists(path)) return e;
            byte[] raw = File.ReadAllBytes(path);
            string text;
            if (raw.Length >= 3 && raw[0] == 0xEF && raw[1] == 0xBB && raw[2] == 0xBF)
            {
                e._bom = true;
                text = Encoding.UTF8.GetString(raw, 3, raw.Length - 3);
            }
            else
            {
                text = Encoding.UTF8.GetString(raw);
            }
            e._nl = text.IndexOf("\r\n", StringComparison.Ordinal) >= 0 ? "\r\n" : "\n";
            string norm = text.Replace("\r\n", "\n").Replace("\r", "\n");
            e._endNl = norm.EndsWith("\n", StringComparison.Ordinal);
            string[] parts = norm.Split('\n');
            int n = parts.Length;
            if (e._endNl && n > 0) n--;
            for (int i = 0; i < n; i++) e._lines.Add(parts[i]);
            return e;
        }

        public string Text()
        {
            StringBuilder sb = new StringBuilder();
            for (int i = 0; i < _lines.Count; i++)
            {
                if (i > 0) sb.Append(_nl);
                sb.Append(_lines[i]);
            }
            if (_endNl && _lines.Count > 0) sb.Append(_nl);
            return sb.ToString();
        }

        public int LineCount { get { return _lines.Count; } }
        public string LineAt(int i) { return (i >= 0 && i < _lines.Count) ? _lines[i] : null; }

        /// <summary>原子写回：先写同目录 .tmp，再替换目标文件。</summary>
        public void Save()
        {
            if (string.IsNullOrEmpty(Path)) return;
            byte[] body = Encoding.UTF8.GetBytes(Text());
            byte[] outp;
            if (_bom)
            {
                outp = new byte[body.Length + 3];
                outp[0] = 0xEF; outp[1] = 0xBB; outp[2] = 0xBF;
                Array.Copy(body, 0, outp, 3, body.Length);
            }
            else
            {
                outp = body;
            }

            string dir = System.IO.Path.GetDirectoryName(Path);
            string tmp = System.IO.Path.Combine(dir, System.IO.Path.GetFileName(Path) + ".tmp");
            File.WriteAllBytes(tmp, outp);
            if (File.Exists(Path))
            {
                try { File.Replace(tmp, Path, null); }
                catch
                {
                    try { File.Delete(Path); } catch { }
                    File.Move(tmp, Path);
                }
            }
            else
            {
                File.Move(tmp, Path);
            }
        }

        // ══ 行解析 ══════════════════════════════════════════════════════
        private static int CommentIndex(string line)
        {
            bool sq = false, dq = false;
            for (int i = 0; i < line.Length; i++)
            {
                char c = line[i];
                if (c == '\'' && !dq) sq = !sq;
                else if (c == '"' && !sq) dq = !dq;
                else if (c == '#' && !sq && !dq) return i;
            }
            return -1;
        }

        private static int EqIndex(string s)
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

        private static string Unquote(string s)
        {
            if (s != null && s.Length >= 2)
            {
                char a = s[0];
                if (a == '\'' && s[s.Length - 1] == '\'') return s.Substring(1, s.Length - 2);
                if (a == '"' && s[s.Length - 1] == '"') return s.Substring(1, s.Length - 2);
            }
            return s;
        }

        /// <summary>把 'category_layout.&quot;全部&quot;' 这类表头规格化为 category_layout.全部。</summary>
        public static string Canon(string name)
        {
            if (name == null) return "";
            List<string> parts = new List<string>();
            StringBuilder sb = new StringBuilder();
            bool sq = false, dq = false;
            for (int i = 0; i < name.Length; i++)
            {
                char ch = name[i];
                if (ch == '\'' && !dq) sq = !sq;
                else if (ch == '"' && !sq) dq = !dq;
                if (ch == '.' && !sq && !dq) { parts.Add(Unquote(sb.ToString().Trim())); sb.Length = 0; }
                else sb.Append(ch);
            }
            parts.Add(Unquote(sb.ToString().Trim()));
            return string.Join(".", parts.ToArray());
        }

        /// <summary>该行是不是 [table] / [[array of table]] 头。canon 已规格化。</summary>
        public static bool IsHeader(string line, out string canon, out bool array)
        {
            canon = null; array = false;
            string c = line;
            int ci = CommentIndex(c);
            if (ci >= 0) c = c.Substring(0, ci);
            c = c.Trim();
            if (c.Length < 2 || c[0] != '[') return false;
            if (c.StartsWith("[[", StringComparison.Ordinal))
            {
                int e = c.IndexOf("]]", 2, StringComparison.Ordinal);
                if (e < 0) return false;
                canon = Canon(c.Substring(2, e - 2));
                array = true;
                return true;
            }
            int en = c.IndexOf(']', 1);
            if (en < 0) return false;
            canon = Canon(c.Substring(1, en - 1));
            return true;
        }

        /// <summary>解析 key = value 行（忽略注释）。</summary>
        public static bool TryKey(string line, out string key, out string rawKey, out string val)
        {
            key = null; rawKey = null; val = null;
            string c = line;
            int ci = CommentIndex(c);
            if (ci >= 0) c = c.Substring(0, ci);
            int eq = EqIndex(c);
            if (eq < 0) return false;
            rawKey = c.Substring(0, eq).TrimEnd();
            if (rawKey.Trim().Length == 0) return false;
            key = Unquote(rawKey.Trim());
            val = c.Substring(eq + 1).Trim();
            return true;
        }

        private static bool IsBlankOrComment(string line)
        {
            string c = line;
            int ci = CommentIndex(c);
            if (ci >= 0) c = c.Substring(0, ci);
            return c.Trim().Length == 0;
        }

        // ══ 定位 ════════════════════════════════════════════════════════
        public int FirstHeaderIndex()
        {
            for (int i = 0; i < _lines.Count; i++)
            {
                string cn; bool arr;
                if (IsHeader(_lines[i], out cn, out arr)) return i;
            }
            return _lines.Count;
        }

        public int HeaderIndex(string canon)
        {
            for (int i = 0; i < _lines.Count; i++)
            {
                string cn; bool arr;
                if (IsHeader(_lines[i], out cn, out arr) && !arr && cn == canon) return i;
            }
            return -1;
        }

        /// <summary>小节结束行号（下一个任意表头，或文件末尾）。</summary>
        public int SectionEnd(int headerIdx)
        {
            for (int i = headerIdx + 1; i < _lines.Count; i++)
            {
                string cn; bool arr;
                if (IsHeader(_lines[i], out cn, out arr)) return i;
            }
            return _lines.Count;
        }

        /// <summary>顶层键 / 指定小节内某键所在行号；找不到返回 -1。</summary>
        public int KeyIndex(string canon, string key, bool topLevel)
        {
            int from, to;
            if (topLevel)
            {
                from = 0; to = FirstHeaderIndex();
            }
            else
            {
                int h = HeaderIndex(canon);
                if (h < 0) return -1;
                from = h + 1; to = SectionEnd(h);
            }
            for (int i = from; i < to; i++)
            {
                string k, rk, v;
                if (TryKey(_lines[i], out k, out rk, out v) && k == key) return i;
            }
            return -1;
        }

        /// <summary>[[canon]] 各表段的 [起, 止) 行范围。</summary>
        public List<int[]> Blocks(string canon)
        {
            List<int[]> r = new List<int[]>();
            for (int i = 0; i < _lines.Count; i++)
            {
                string cn; bool arr;
                if (IsHeader(_lines[i], out cn, out arr) && arr && cn == canon)
                    r.Add(new int[] { i, SectionEnd(i) });
            }
            return r;
        }

        // ══ 改写 ════════════════════════════════════════════════════════
        /// <summary>替换第 idx 行的值（保留原键写法与行尾注释）。</summary>
        public void SetLineValue(int idx, string valText)
        {
            if (idx < 0 || idx >= _lines.Count) return;
            string line = _lines[idx];
            int ci = CommentIndex(line);
            string code = ci >= 0 ? line.Substring(0, ci) : line;
            string tail = ci >= 0 ? line.Substring(ci).TrimEnd() : "";
            int eq = EqIndex(code);
            if (eq < 0)
            {
                _lines[idx] = valText;
                return;
            }
            string rawKey = code.Substring(0, eq).TrimEnd();
            _lines[idx] = rawKey + " = " + valText + (tail.Length > 0 ? "  " + tail : "");
        }

        /// <summary>设置键值：已存在则改值，不存在则插入（顶层插到最后一个顶层键后，小节插到该节末尾）。</summary>
        public bool SetKey(string canon, string key, string valText, bool topLevel)
        {
            int idx = KeyIndex(canon, key, topLevel);
            if (idx >= 0)
            {
                SetLineValue(idx, valText);
                return true;
            }
            string line = FmtKey(key) + " = " + valText;
            if (topLevel)
            {
                int at = FirstHeaderIndex();
                int ins = at;
                for (int i = at - 1; i >= 0; i--)
                {
                    if (!IsBlankOrComment(_lines[i])) { ins = i + 1; break; }
                }
                _lines.Insert(ins, line);
                return true;
            }
            int h = HeaderIndex(canon);
            if (h < 0) return false;
            int e = SectionEnd(h);
            int ins2 = e;
            while (ins2 - 1 > h && IsBlankOrComment(_lines[ins2 - 1])) ins2--;
            _lines.Insert(ins2, line);
            return true;
        }

        /// <summary>列出顶层 / 指定小节内的所有键名（按行序）。</summary>
        public List<string> KeyNames(string canon, bool topLevel)
        {
            List<string> r = new List<string>();
            int from, to;
            if (topLevel)
            {
                from = 0; to = FirstHeaderIndex();
            }
            else
            {
                int h = HeaderIndex(canon);
                if (h < 0) return r;
                from = h + 1; to = SectionEnd(h);
            }
            for (int i = from; i < to; i++)
            {
                string k, rk, v;
                if (TryKey(_lines[i], out k, out rk, out v)) r.Add(k);
            }
            return r;
        }

        /// <summary>删除键（顶层 / 指定小节内）。存在则删并返回 true。</summary>
        public bool RemoveKey(string canon, string key, bool topLevel)
        {
            int idx = KeyIndex(canon, key, topLevel);
            if (idx < 0) return false;
            _lines.RemoveAt(idx);
            return true;
        }

        /// <summary>确保 [canon] 小节存在（不存在则在文件末尾追加）。返回表头行号。</summary>
        public int EnsureSection(string canon, string headerText)
        {
            int h = HeaderIndex(canon);
            if (h >= 0) return h;
            if (_lines.Count > 0 && !IsBlankOrComment(_lines[_lines.Count - 1])) _lines.Add("");
            _lines.Add("[" + headerText + "]");
            return _lines.Count - 1;
        }

        /// <summary>
        /// 确保 [canon] 存在；不存在时插到「最后一个同前缀小节」之后（保持成组，
        /// 例如 category_layout 的各分类子表聚在一起），前缀不存在时退回文件末尾。
        /// </summary>
        public int EnsureSectionNear(string canon, string headerText, string prefix)
        {
            int h = HeaderIndex(canon);
            if (h >= 0) return h;
            int ins = -1;
            for (int i = 0; i < _lines.Count; i++)
            {
                string cn; bool arr;
                if (IsHeader(_lines[i], out cn, out arr) && !arr
                    && (cn == prefix || cn.StartsWith(prefix + ".", StringComparison.Ordinal)))
                    ins = SectionEnd(i);
            }
            if (ins < 0) ins = _lines.Count;
            while (ins - 1 >= 0 && IsBlankOrComment(_lines[ins - 1])) ins--;
            _lines.InsertRange(ins, new string[] { "", "[" + headerText + "]" });
            return ins + 1;
        }

        /// <summary>删除整个 [canon] 小节（只删到本节最后一个内容行为止，不误删下一个表头的注释）。</summary>
        public bool RemoveSection(string canon)
        {
            int h = HeaderIndex(canon);
            if (h < 0) return false;
            int end = SectionEnd(h);
            // 本节末尾的空行 / 注释可能是「下一个表头」的说明，保留不动
            while (end - 1 > h && IsBlankOrComment(_lines[end - 1])) end--;
            if (end <= h) end = h + 1;
            _lines.RemoveRange(h, end - h);
            // 折叠删除处留下的连续空行（只留一行）
            if (h > 0 && h < _lines.Count && _lines[h].Trim().Length == 0 && _lines[h - 1].Trim().Length == 0)
                _lines.RemoveAt(h);
            return true;
        }

        /// <summary>在最后一个 [[canon]] 段之后追加一段（段间留一个空行）。返回新表头行号。</summary>
        public int AppendBlock(string canon, List<KeyValuePair<string, string>> fields)
        {
            List<int[]> bs = Blocks(canon);
            int at;
            if (bs.Count > 0) at = bs[bs.Count - 1][1];
            else at = _lines.Count;

            int ins = at;
            while (ins - 1 >= 0 && IsBlankOrComment(_lines[ins - 1])) ins--;

            List<string> add = new List<string>();
            if (ins > 0) add.Add("");          // 与前面的内容空一行（段间分隔）
            add.Add("[[" + canon + "]]");
            for (int i = 0; i < fields.Count; i++)
                add.Add(FmtKey(fields[i].Key) + " = " + fields[i].Value);
            _lines.InsertRange(ins, add);
            return ins + (ins > 0 ? 1 : 0);
        }

        /// <summary>按给定顺序重排 [[canon]] 各段（段内文本原样搬运），其余内容不动。</summary>
        public bool RewriteBlocks(string canon, List<int> order)
        {
            List<int[]> bs = Blocks(canon);
            if (bs.Count == 0 || order == null || order.Count != bs.Count) return false;

            List<List<string>> bodies = new List<List<string>>();
            for (int i = 0; i < bs.Count; i++)
            {
                List<string> bl = new List<string>();
                for (int j = bs[i][0]; j < bs[i][1]; j++) bl.Add(_lines[j]);
                while (bl.Count > 0 && IsBlankOrComment(bl[bl.Count - 1])) bl.RemoveAt(bl.Count - 1);
                bodies.Add(bl);
            }

            int start = bs[0][0];
            int endAll = bs[bs.Count - 1][1];

            List<string> outLines = new List<string>();
            for (int k = 0; k < order.Count; k++)
            {
                int idx = order[k];
                if (idx < 0 || idx >= bodies.Count) return false;
                if (k > 0) outLines.Add("");
                outLines.AddRange(bodies[idx]);
            }

            _lines.RemoveRange(start, endAll - start);
            _lines.InsertRange(start, outLines);
            return true;
        }

        /// <summary>删除第 i 个 [[canon]] 段（连同段后一个空行）。</summary>
        public bool RemoveBlock(string canon, int i)
        {
            List<int[]> bs = Blocks(canon);
            if (i < 0 || i >= bs.Count) return false;
            int s = bs[i][0];
            int e = bs[i][1];
            if (e < _lines.Count && IsBlankOrComment(_lines[e])) e++;
            int ss = s;
            if (e == _lines.Count)
            {
                while (ss > 0 && IsBlankOrComment(_lines[ss - 1])) ss--;
            }
            _lines.RemoveRange(ss, e - ss);
            return true;
        }

        /// <summary>在第 i 个 [[canon]] 段内设置某键（不存在则插到该段末尾）。</summary>
        public bool SetBlockKey(string canon, int i, string key, string valText)
        {
            List<int[]> bs = Blocks(canon);
            if (i < 0 || i >= bs.Count) return false;
            int s = bs[i][0], e = bs[i][1];
            for (int j = s + 1; j < e; j++)
            {
                string k, rk, v;
                if (TryKey(_lines[j], out k, out rk, out v) && k == key)
                {
                    SetLineValue(j, valText);
                    return true;
                }
            }
            int ins = e;
            while (ins - 1 > s && IsBlankOrComment(_lines[ins - 1])) ins--;
            _lines.Insert(ins, FmtKey(key) + " = " + valText);
            return true;
        }

        /// <summary>删除第 i 个 [[canon]] 段内的某键。</summary>
        public bool RemoveBlockKey(string canon, int i, string key)
        {
            List<int[]> bs = Blocks(canon);
            if (i < 0 || i >= bs.Count) return false;
            int s = bs[i][0], e = bs[i][1];
            for (int j = s + 1; j < e; j++)
            {
                string k, rk, v;
                if (TryKey(_lines[j], out k, out rk, out v) && k == key)
                {
                    _lines.RemoveAt(j);
                    return true;
                }
            }
            return false;
        }

        // ══ 取值格式（对齐 core/tomlcfg.py）═════════════════════════════
        public static bool LiteralOk(string s)
        {
            for (int i = 0; i < s.Length; i++)
            {
                char c = s[i];
                if (c == '\'' || c == '\r' || c == '\n') return false;
                if (c < 0x20 && c != '\t') return false;
                if (c == (char)0x7F) return false;
            }
            return true;
        }

        public static string FmtStr(string s)
        {
            s = s ?? "";
            if (LiteralOk(s)) return "'" + s + "'";
            StringBuilder sb = new StringBuilder("\"");
            for (int i = 0; i < s.Length; i++)
            {
                char c = s[i];
                if (c == '\\') sb.Append("\\\\");
                else if (c == '"') sb.Append("\\\"");
                else if (c == '\n') sb.Append("\\n");
                else if (c == '\r') sb.Append("\\r");
                else if (c == '\t') sb.Append("\\t");
                else sb.Append(c);
            }
            sb.Append('"');
            return sb.ToString();
        }

        public static string FmtKey(string k)
        {
            k = k ?? "";
            return BareKey.IsMatch(k) ? k : FmtStr(k);
        }

        public static string FmtBool(bool b) { return b ? "true" : "false"; }

        public static string FmtInt(long v) { return v.ToString(CultureInfo.InvariantCulture); }

        /// <summary>浮点值（保留一位小数，如 3.0）；用于 ball_timeout 这类秒数设置。</summary>
        public static string FmtFloat(double v) { return v.ToString("0.0", CultureInfo.InvariantCulture); }

        public static string FmtStrArray(List<string> items)
        {
            StringBuilder sb = new StringBuilder("[");
            for (int i = 0; i < items.Count; i++)
            {
                if (i > 0) sb.Append(", ");
                sb.Append(FmtStr(items[i]));
            }
            sb.Append("]");
            return sb.ToString();
        }

        public static string FmtIntArray(long a, long b)
        {
            return "[" + FmtInt(a) + ", " + FmtInt(b) + "]";
        }

        /// <summary>内联表 { k = v, ... }（值一律按字符串处理，用于 style 配色）。</summary>
        public static string FmtInline(Dictionary<string, string> d)
        {
            if (d == null || d.Count == 0) return "{}";
            StringBuilder sb = new StringBuilder("{ ");
            bool first = true;
            foreach (KeyValuePair<string, string> kv in d)
            {
                if (!first) sb.Append(", ");
                first = false;
                sb.Append(FmtKey(kv.Key)).Append(" = ").Append(FmtStr(kv.Value));
            }
            sb.Append(" }");
            return sb.ToString();
        }
    }
}