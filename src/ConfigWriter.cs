using System;
using System.Collections.Generic;
using System.IO;

namespace ToolCaddy
{
    /// <summary>
    /// 把界面的改动用「保注释的最小改写」落回 ToolCaddy.toml（A 方案）。
    ///
    /// 所有方法只动目标行：键值就地替换、缺键就地插入、按钮段按需增删/重排，
    /// 注释、空行、未知键、排版一律原样保留。写盘由 <see cref="TomlEdit"/> 原子完成。
    /// 与 Python 版 core/config.py 的落库口径保持一致（见各方法注释）。
    /// </summary>
    public static class ConfigWriter
    {
        public const string SecAppearance = "appearance";
        public const string SecCategoryLayout = "category_layout";
        public const string SecButtonPos = "button_pos";
        public const string Blocks = "custom_buttons";

        private static bool _backedUp;

        // ══ 基础 ════════════════════════════════════════════════════════════
        public static string SectionOf(string cat) { return "category_layout." + cat; }

        /// <summary>首次写入前，把原文件备份到原生版目录（不碰 Python 目录）。</summary>
        private static void Backup(string path)
        {
            if (_backedUp) return;
            try
            {
                string dst = Path.Combine(Config.ExeDir(), "ToolCaddy.toml.bak");
                File.Copy(path, dst, true);
                _backedUp = true;
            }
            catch { }
        }

        private static bool Apply(string path, Action<TomlEdit> fn)
        {
            try
            {
                if (string.IsNullOrEmpty(path) || !File.Exists(path)) return false;
                Backup(path);
                TomlEdit e = TomlEdit.Load(path);
                fn(e);
                e.Save();
                return true;
            }
            catch { return false; }
        }

        /// <summary>写后回读校验：解析回来的值是否与期望一致（不一致在日志里提示）。</summary>
        // （回读校验由调用方用 Config.Load 重新解析完成，这里不重复实现。）

        // ══ 外观（数值项：图标/尺寸/间距）═══════════════════════════════════
        /// <summary>写 [appearance] 里的数值键（只写传入的键，其余保留）。</summary>
        public static bool SaveAppearanceNumbers(Config cfg, Dictionary<string, int> nums)
        {
            if (nums == null || nums.Count == 0) return false;
            return Apply(cfg.SourcePath, delegate(TomlEdit e)
            {
                e.EnsureSection(SecAppearance, SecAppearance);
                foreach (KeyValuePair<string, int> kv in nums)
                    e.SetKey(SecAppearance, kv.Key, TomlEdit.FmtInt(kv.Value), false);
            });
        }

        // ══ 外观（文本项：颜色）═══════════════════════════════════════════
        /// <summary>写 [appearance] 里的文本键（如 strip_color 的十六进制颜色）。</summary>
        public static bool SaveAppearanceText(Config cfg, Dictionary<string, string> strs)
        {
            if (strs == null || strs.Count == 0) return false;
            return Apply(cfg.SourcePath, delegate(TomlEdit e)
            {
                e.EnsureSection(SecAppearance, SecAppearance);
                foreach (KeyValuePair<string, string> kv in strs)
                    e.SetKey(SecAppearance, kv.Key, TomlEdit.FmtStr(kv.Value), false);
            });
        }

        // ══ 每分类布局（[category_layout.X] mode/cols/hidden）════════════════
        /// <summary>
        /// 全量写入每分类布局。已有的分类就地改 mode/cols、按需增删 hidden 行；
        /// 新增分类追加小节；本次没给出的旧分类小节整段删除（对齐 Python 的全量替换）。
        /// </summary>
        public static bool SaveCategoryLayouts(Config cfg, List<CatLayout> final)
        {
            return Apply(cfg.SourcePath, delegate(TomlEdit e)
            {
                HashSet<string> keep = new HashSet<string>(StringComparer.Ordinal);
                for (int i = 0; i < final.Count; i++) keep.Add(final[i].Name);
                // 删掉不再存在的分类小节
                foreach (KeyValuePair<string, CatLayout> kv in cfg.Layouts)
                    if (!keep.Contains(kv.Key)) e.RemoveSection(SectionOf(kv.Key));
                // 写入/更新
                for (int i = 0; i < final.Count; i++)
                {
                    CatLayout l = final[i];
                    string canon = SectionOf(l.Name);
                    e.EnsureSectionNear(canon, SecCategoryLayout + "." + TomlEdit.FmtKey(l.Name), SecCategoryLayout);
                    e.SetKey(canon, "mode", TomlEdit.FmtStr(l.Mode == "list" ? "list" : "grid"), false);
                    e.SetKey(canon, "cols", TomlEdit.FmtInt(l.Cols), false);
                    if (l.Hidden) e.SetKey(canon, "hidden", "true", false);
                    else e.RemoveKey(canon, "hidden", false);
                }
            });
        }

        // ══ 顶层：分类顺序 / 空分类 / 通用 ═══════════════════════════════════
        public static bool SaveCategoryOrder(Config cfg, List<string> order)
        {
            if (order == null) order = new List<string>();
            return Apply(cfg.SourcePath, delegate(TomlEdit e)
            {
                e.SetKey("", "category_order", TomlEdit.FmtStrArray(order), true);
            });
        }

        public static bool SaveExtraCategories(Config cfg, List<string> names)
        {
            if (names == null) names = new List<string>();
            return Apply(cfg.SourcePath, delegate(TomlEdit e)
            {
                e.SetKey("", "extra_categories", TomlEdit.FmtStrArray(names), true);
            });
        }

        /// <summary>写通用项（启动日志/关窗行为）。传 null 表示该项不改。</summary>
        public static bool SaveGeneral(Config cfg, bool? logVisible, bool? closeToTray)
        {
            return Apply(cfg.SourcePath, delegate(TomlEdit e)
            {
                if (logVisible.HasValue)
                    e.SetKey("", "log_visible", TomlEdit.FmtBool(logVisible.Value), true);
                if (closeToTray.HasValue)
                    e.SetKey("", "close_to_tray", TomlEdit.FmtBool(closeToTray.Value), true);
            });
        }

        /// <summary>写顶层 ball_enabled 键（桌面悬浮球的开关）。</summary>
        public static bool SaveBallEnabled(Config cfg, bool on)
        {
            return Apply(cfg.SourcePath, delegate(TomlEdit e)
            {
                e.SetKey("", "ball_enabled", TomlEdit.FmtBool(on), true);
            });
        }

        /// <summary>写顶层 ball_timeout 键（悬浮球自动收起的秒数，保留一位小数）。</summary>
        public static bool SaveBallTimeout(Config cfg, double sec)
        {
            return Apply(cfg.SourcePath, delegate(TomlEdit e)
            {
                e.SetKey("", "ball_timeout", TomlEdit.FmtFloat(Config.ClampBallTimeout(sec)), true);
            });
        }

        /// <summary>写顶层 hotkey 键（全局热键 spec，形如 'ctrl+shift+p'）。</summary>
        public static bool SaveHotkey(Config cfg, string spec)
        {
            if (string.IsNullOrEmpty(spec)) return false;
            return Apply(cfg.SourcePath, delegate(TomlEdit e)
            {
                e.SetKey("", "hotkey", TomlEdit.FmtStr(spec), true);
            });
        }

        // ══ 自定义按钮 ══════════════════════════════════════════════════════
        /// <summary>追加一个按钮段（字段与顺序对齐 Python save_custom_buttons）。</summary>
        public static bool AddButton(Config cfg, CustomButton b)
        {
            List<KeyValuePair<string, string>> f = new List<KeyValuePair<string, string>>();
            f.Add(Kv("text", TomlEdit.FmtStr(b.Text)));
            f.Add(Kv("title", TomlEdit.FmtStr(b.Title)));
            f.Add(Kv("path", TomlEdit.FmtStr(b.Path)));
            f.Add(Kv("args", TomlEdit.FmtStr(b.Args)));
            f.Add(Kv("category", TomlEdit.FmtStr(b.Category)));
            f.Add(Kv("opener", TomlEdit.FmtStr(b.Opener)));
            f.Add(Kv("opener_args", TomlEdit.FmtStr(b.OpenerArgs)));
            f.Add(Kv("pos", "[]"));
            if (b.Style != null && b.Style.Count > 0)
                f.Add(Kv("style", FmtStyle(b.Style)));
            if (!string.IsNullOrEmpty(b.Icon))
                f.Add(Kv("icon", TomlEdit.FmtStr(b.Icon)));
            if (b.Admin) f.Add(Kv("admin", "true"));
            if (b.ReadOnly) f.Add(Kv("readonly", "true"));
            return Apply(cfg.SourcePath, delegate(TomlEdit e)
            {
                e.AppendBlock(Blocks, f);
            });
        }

        /// <summary>编辑按钮：改写该段的 7 个标量键（pos/style/icon 原样保留）。</summary>
        public static bool UpdateButton(Config cfg, int idx, CustomButton b)
        {
            if (idx < 0 || idx >= cfg.Buttons.Count) return false;
            return Apply(cfg.SourcePath, delegate(TomlEdit e)
            {
                e.SetBlockKey(Blocks, idx, "text", TomlEdit.FmtStr(b.Text));
                e.SetBlockKey(Blocks, idx, "title", TomlEdit.FmtStr(b.Title));
                e.SetBlockKey(Blocks, idx, "path", TomlEdit.FmtStr(b.Path));
                e.SetBlockKey(Blocks, idx, "args", TomlEdit.FmtStr(b.Args));
                e.SetBlockKey(Blocks, idx, "category", TomlEdit.FmtStr(b.Category));
                e.SetBlockKey(Blocks, idx, "opener", TomlEdit.FmtStr(b.Opener));
                e.SetBlockKey(Blocks, idx, "opener_args", TomlEdit.FmtStr(b.OpenerArgs));
                SetBlockBool(e, idx, "admin", b.Admin);
                SetBlockBool(e, idx, "readonly", b.ReadOnly);
            });
        }

        /// <summary>勾选项写回：true → 写 <c>key = true</c>；false → 把键删掉（配置保持干净）。</summary>
        private static void SetBlockBool(TomlEdit e, int idx, string key, bool on)
        {
            if (on) e.SetBlockKey(Blocks, idx, key, "true");
            else e.RemoveBlockKey(Blocks, idx, key);
        }

        /// <summary>设置该按钮的图标源覆盖；传空串 = 删掉 icon 键（落回系统关联）。</summary>
        public static bool SetButtonIcon(Config cfg, int idx, string icon)
        {
            if (idx < 0 || idx >= cfg.Buttons.Count) return false;
            return Apply(cfg.SourcePath, delegate(TomlEdit e)
            {
                if (string.IsNullOrEmpty(icon)) e.RemoveBlockKey(Blocks, idx, "icon");
                else e.SetBlockKey(Blocks, idx, "icon", TomlEdit.FmtStr(icon));
            });
        }

        /// <summary>把第 from 个按钮段移到第 to 位（插入顺延，非互换）。</summary>
        public static bool MoveButton(Config cfg, int from, int to)
        {
            int n = cfg.Buttons.Count;
            if (n < 2 || from < 0 || from >= n) return false;
            if (to < 0) to = 0;
            if (to > n - 1) to = n - 1;
            if (to == from) return false;
            List<int> order = new List<int>();
            for (int i = 0; i < n; i++) order.Add(i);
            int item = order[from];
            order.RemoveAt(from);
            order.Insert(to, item);
            return Apply(cfg.SourcePath, delegate(TomlEdit e)
            {
                e.RewriteBlocks(Blocks, order);
            });
        }

        public static bool RemoveButton(Config cfg, int idx)
        {
            return Apply(cfg.SourcePath, delegate(TomlEdit e)
            {
                e.RemoveBlock(Blocks, idx);
            });
        }

        // ══ 批量操作（主界面 Ctrl 多选 → 右键菜单）════════════════════════════
        /// <summary>批量改分类（多选右键「更改分类」）。</summary>
        public static bool SetButtonsCategory(Config cfg, List<int> idxs, string cat)
        {
            if (idxs == null || idxs.Count == 0) return false;
            return Apply(cfg.SourcePath, delegate(TomlEdit e)
            {
                for (int i = 0; i < idxs.Count; i++)
                {
                    if (idxs[i] < 0 || idxs[i] >= cfg.Buttons.Count) continue;
                    e.SetBlockKey(Blocks, idxs[i], "category", TomlEdit.FmtStr(cat));
                }
            });
        }

        /// <summary>批量恢复图标：删掉 icon 键，落回系统关联图标。</summary>
        public static bool ResetButtonsIcon(Config cfg, List<int> idxs)
        {
            if (idxs == null || idxs.Count == 0) return false;
            return Apply(cfg.SourcePath, delegate(TomlEdit e)
            {
                for (int i = 0; i < idxs.Count; i++)
                {
                    if (idxs[i] < 0 || idxs[i] >= cfg.Buttons.Count) continue;
                    e.RemoveBlockKey(Blocks, idxs[i], "icon");
                }
            });
        }

        /// <summary>批量删除按钮（一次改写；按索引从大到小删，避免前面的删除导致后面的下标错位）。</summary>
        public static bool RemoveButtons(Config cfg, List<int> idxs)
        {
            if (idxs == null || idxs.Count == 0) return false;
            List<int> desc = new List<int>(idxs);
            desc.Sort();
            desc.Reverse();
            return Apply(cfg.SourcePath, delegate(TomlEdit e)
            {
                for (int i = 0; i < desc.Count; i++)
                {
                    if (desc[i] < 0 || desc[i] >= cfg.Buttons.Count) continue;
                    e.RemoveBlock(Blocks, desc[i]);
                }
            });
        }

        public static bool SetButtonPos(Config cfg, int idx, int row, int col)
        {
            return Apply(cfg.SourcePath, delegate(TomlEdit e)
            {
                e.SetBlockKey(Blocks, idx, "pos", TomlEdit.FmtIntArray(row, col));
            });
        }

        /// <summary>一次写入多个按钮的手工格子位置（编辑布局排序用，单次改写）。</summary>
        public static bool SetButtonPositions(Config cfg, List<int> idxs, List<long[]> cells)
        {
            if (idxs == null || cells == null || idxs.Count == 0) return false;
            return Apply(cfg.SourcePath, delegate(TomlEdit e)
            {
                int n = Math.Min(idxs.Count, cells.Count);
                for (int i = 0; i < n; i++)
                    e.SetBlockKey(Blocks, idxs[i], "pos",
                                  TomlEdit.FmtIntArray((int)cells[i][0], (int)cells[i][1]));
            });
        }

        /// <summary>重置布局：清空所有按钮的手工 pos 与 [button_pos]，按钮本身不删。</summary>
        public static bool ResetLayout(Config cfg)
        {
            return Apply(cfg.SourcePath, delegate(TomlEdit e)
            {
                List<string> keys = e.KeyNames(SecButtonPos, false);
                for (int i = 0; i < keys.Count; i++) e.RemoveKey(SecButtonPos, keys[i], false);
                for (int i = 0; i < cfg.Buttons.Count; i++)
                    e.SetBlockKey(Blocks, i, "pos", "[]");
            });
        }

        // ══ 分类增删改 ══════════════════════════════════════════════════════
        /// <summary>重命名分类：按钮的 category、顺序表、空分类表、布局小节一起改。</summary>
        public static bool RenameCategory(Config cfg, string oldName, string newName)
        {
            return Apply(cfg.SourcePath, delegate(TomlEdit e)
            {
                ReplaceInArray(e, "category_order", oldName, newName);
                ReplaceInArray(e, "extra_categories", oldName, newName);
                CatLayout lay;
                if (cfg.Layouts.TryGetValue(oldName, out lay))
                {
                    e.RemoveSection(SectionOf(oldName));
                    string canon = SectionOf(newName);
                    e.EnsureSectionNear(canon, SecCategoryLayout + "." + TomlEdit.FmtKey(newName), SecCategoryLayout);
                    e.SetKey(canon, "mode", TomlEdit.FmtStr(lay.Mode == "list" ? "list" : "grid"), false);
                    e.SetKey(canon, "cols", TomlEdit.FmtInt(lay.Cols), false);
                    if (lay.Hidden) e.SetKey(canon, "hidden", "true", false);
                }
                for (int i = 0; i < cfg.Buttons.Count; i++)
                    if (CatOf(cfg.Buttons[i]) == oldName)
                        e.SetBlockKey(Blocks, i, "category", TomlEdit.FmtStr(newName));
            });
        }

        /// <summary>删除分类：该分类下的按钮转到 fallback（与 Python _delete_category 一致）。</summary>
        public static bool RemoveCategory(Config cfg, string name, string fallback)
        {
            return Apply(cfg.SourcePath, delegate(TomlEdit e)
            {
                RemoveFromArray(e, "category_order", name);
                RemoveFromArray(e, "extra_categories", name);
                e.RemoveSection(SectionOf(name));
                for (int i = 0; i < cfg.Buttons.Count; i++)
                    if (CatOf(cfg.Buttons[i]) == name)
                        e.SetBlockKey(Blocks, i, "category", TomlEdit.FmtStr(fallback));
            });
        }

        // ══ 小工具 ══════════════════════════════════════════════════════════
        private static KeyValuePair<string, string> Kv(string k, string v)
        {
            return new KeyValuePair<string, string>(k, v);
        }

        public static string CatOf(CustomButton b)
        {
            return string.IsNullOrEmpty(b.Category) ? Config.DefaultCustomCategory : b.Category;
        }

        private static string FmtStyle(Dictionary<string, object> style)
        {
            Dictionary<string, string> d = new Dictionary<string, string>();
            foreach (KeyValuePair<string, object> kv in style)
            {
                if (kv.Value == null) continue;
                d[kv.Key] = Convert.ToString(kv.Value);
            }
            return TomlEdit.FmtInline(d);
        }

        private static void ReplaceInArray(TomlEdit e, string key, string from, string to)
        {
            int idx = e.KeyIndex("", key, true);
            if (idx < 0) return;
            List<string> items = ParseStrArray(e.LineAt(idx));
            if (items.Count == 0) return;
            bool changed = false;
            for (int i = 0; i < items.Count; i++)
                if (items[i] == from) { items[i] = to; changed = true; }
            if (changed) e.SetLineValue(idx, TomlEdit.FmtStrArray(items));
        }

        private static void RemoveFromArray(TomlEdit e, string key, string name)
        {
            int idx = e.KeyIndex("", key, true);
            if (idx < 0) return;
            List<string> items = ParseStrArray(e.LineAt(idx));
            List<string> outv = new List<string>();
            for (int i = 0; i < items.Count; i++)
                if (items[i] != name) outv.Add(items[i]);
            if (outv.Count != items.Count) e.SetLineValue(idx, TomlEdit.FmtStrArray(outv));
        }

        /// <summary>把 `key = ['a', 'b']` 行里的元素抽出来（只处理单/双引号字面串）。</summary>
        private static List<string> ParseStrArray(string line)
        {
            List<string> r = new List<string>();
            if (line == null) return r;
            int eq = -1;
            bool sq = false, dq = false;
            for (int i = 0; i < line.Length; i++)
            {
                char c = line[i];
                if (c == '\'' && !dq) sq = !sq;
                else if (c == '"' && !sq) dq = !dq;
                else if (c == '#' && !sq && !dq) break;
                else if (c == '=' && !sq && !dq) { eq = i; break; }
            }
            if (eq < 0) return r;
            string v = line.Substring(eq + 1);
            int lb = v.IndexOf('[');
            int rb = v.LastIndexOf(']');
            if (lb < 0 || rb <= lb) return r;
            v = v.Substring(lb + 1, rb - lb - 1);
            int j = 0;
            while (j < v.Length)
            {
                while (j < v.Length && (v[j] == ' ' || v[j] == '\t' || v[j] == ',')) j++;
                if (j >= v.Length) break;
                char q = v[j];
                if (q != '\'' && q != '"') { j++; continue; }
                int st = ++j;
                while (j < v.Length && v[j] != q) j++;
                r.Add(v.Substring(st, j - st));
                j++;
            }
            return r;
        }
    }
}