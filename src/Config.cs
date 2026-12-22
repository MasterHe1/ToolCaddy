using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Text;

namespace ToolCaddy
{
    /// <summary>外观参数（[appearance] 节）。缺失键走这里的默认值。</summary>
    public class Appearance
    {
        public string ActionBg1 = "#ea580c";
        public string ActionBg2 = "#c2410c";
        public string ActionHover1 = "#f97316";
        public string ActionHover2 = "#ea580c";
        public string ActionFg = "#ffffff";
        public int ActionFont = 17;
        public int ActionRadius = 20;
        public string CustomBg1 = "#0891b2";
        public string CustomBg2 = "#0e7490";
        public string CustomHover1 = "#06b6d4";
        public string CustomHover2 = "#0891b2";
        public string CustomFg = "#ffffff";
        public int BtnW = 100;
        public int BtnH = 70;
        public int IconSize = 50;
        public int RowGap = 10;
        public int GridCols = 5;
        public string TitleFg = "#7c2d12";
        public int TitleFont = 16;
        public string FontFamily = "Microsoft YaHei UI";
        public string FontFamilyBtn = "Microsoft YaHei UI";
        public string PageBg1 = "#fff7ed";
        public string PageBg2 = "#ffedd5";
        public string TabFg = "#64748b";
        public string TabHoverBg = "#e2e8f0";
        // 贴边自动隐藏：收起成细条时留出的宽度(px)与边缘指示条颜色（设置 → 外观 可改）
        public int StripWidth = 14;
        public string StripColor = "#ea580c";
    }

    /// <summary>某分类的布局（[category_layout.名字]）。</summary>
    public class CatLayout
    {
        public string Name = "";
        public string Mode = "grid";   // grid | list
        public int Cols = 5;
        public bool Hidden = false;
    }

    /// <summary>一个自定义按钮（[[custom_buttons]]）。</summary>
    public class CustomButton
    {
        public string Text = "";
        public string Title = "";
        public string Path = "";
        public string Args = "";
        public string Category = "";
        public string Opener = "";
        public string OpenerArgs = "";
        public long[] Pos;                              // null = 自动补位
        public Dictionary<string, object> Style;        // 单按钮配色覆盖
        public string Icon = "";                        // 单按钮图标源覆盖（v5.4）
        // 添加按钮对话框里的两个勾选项（v5.9.17）：
        public bool Admin;                              // 管理员权限 → ShellExecute 用 runas 动词启动（弹 UAC）
        public bool ReadOnly;                           // 副本 → 先复制到 %TEMP%，再打开带只读属性的那份副本（原文件完全不碰）
        public string Display { get { return string.IsNullOrEmpty(Title) ? Text : Title; } }
    }

    /// <summary>读写**原生版自己的** ToolCaddy.toml（程序同目录，与 Python 版那份彻底分开）。</summary>
    public class Config
    {
        public string SourcePath = "";
        public Dictionary<string, object> Root;
        public Appearance App = new Appearance();
        public Dictionary<string, CatLayout> Layouts = new Dictionary<string, CatLayout>(StringComparer.Ordinal);
        public List<CustomButton> Buttons = new List<CustomButton>();
        public List<string> CategoryOrder = new List<string>();
        public List<string> ExtraCategories = new List<string>();
        public bool CloseToTray = true;
        public bool LogVisible = false;
        public string FileDialog = "native";
        // 全局热键（顶层 hotkey 键，形如 'ctrl+shift+p'）；缺省与 Python 版 HOTKEY_SPEC 一致
        public string Hotkey = Hotkeys.Default;
        public int WindowW = 641;
        public int WindowH = 399;
        // 桌面悬浮球（托盘菜单可开关；关掉后写回顶层 ball_enabled 键）
        public bool BallEnabled = true;
        // 桌面悬浮球「多久没操作就自动收起」的秒数（顶层 ball_timeout 键，可带一位小数）。
        // 悬浮球叫出的面板、以及鼠标离开球之后的倒计时都用它。
        public const double BallTimeoutDefault = 3.0;
        public const double BallTimeoutMin = 0.5;
        public const double BallTimeoutMax = 60.0;
        public double BallTimeout = BallTimeoutDefault;

        public const string DefaultCustomCategory = "其他";
        public const string CategoryAll = "全部";

        // ── 配置查找 ────────────────────────────────────────────────────────
        public static string ResolvePath(string[] args)
        {
            // ① 命令行 --config "<path>"
            if (args != null)
            {
                for (int i = 0; i < args.Length; i++)
                {
                    string a = args[i];
                    if (string.Equals(a, "--config", StringComparison.OrdinalIgnoreCase) && i + 1 < args.Length)
                        return args[i + 1];
                    if (a != null && a.StartsWith("--config=", StringComparison.OrdinalIgnoreCase))
                        return a.Substring("--config=".Length).Trim('"');
                }
            }
            // ② 始终用 exe 同目录的 ToolCaddy.toml（与 Python 版那份彻底分开，绝不共用）
            string exeDir = ExeDir();
            string local = Path.Combine(exeDir, "ToolCaddy.toml");
            if (!File.Exists(local)) SeedLocalConfig(local, exeDir);
            EnsureIconCache(exeDir);
            return local;
        }

        // 首次运行：把**内置**的干净默认配置释放到 exe 同目录，只此一次。
        // ★ 旧实现从本机 Python 版的绝对路径拷种子配置 —— 换台电脑必然找不到，
        //   用户拿到的是一份「一个按钮都没有」的白板（上线方案 P0-2.1）。
        //   现在默认配置作为托管资源（build.ps1 的 /resource:src\default.toml,default.toml）
        //   编进 exe，任何机器上都能原样释放。
        private const string DefaultTomlRes = "default.toml";

        /// <summary>读内置默认配置文本；读不到（异常/资源缺失）退回一行注释文件。</summary>
        public static string DefaultToml()
        {
            try
            {
                System.Reflection.Assembly asm = System.Reflection.Assembly.GetExecutingAssembly();
                using (Stream s = asm.GetManifestResourceStream(DefaultTomlRes))
                {
                    if (s != null)
                    {
                        using (StreamReader r = new StreamReader(s, Encoding.UTF8))
                            return r.ReadToEnd();
                    }
                }
            }
            catch { }
            return "# ToolCaddy（原生版）配置文件\n";
        }

        private static void SeedLocalConfig(string dstToml, string exeDir)
        {
            try { File.WriteAllText(dstToml, DefaultToml(), new UTF8Encoding(false)); }
            catch { }
        }

        /// <summary>
        /// 网址 favicon 缓存目录（icon_cache）：首次运行建个空目录就够了。
        /// ★ 旧实现从 Python 版目录整棵拷缓存 —— 同样是本机绝对路径，别人电脑上拷不到；
        ///   现在不依赖任何外部目录，缺的图标运行期会自己重新抓。
        /// </summary>
        private static void EnsureIconCache(string exeDir)
        {
            try
            {
                string dst = Path.Combine(exeDir, "icon_cache");
                if (!Directory.Exists(dst)) Directory.CreateDirectory(dst);
            }
            catch { }
        }

        public static string ExeDir()
        {
            try
            {
                string p = System.Reflection.Assembly.GetExecutingAssembly().Location;
                if (!string.IsNullOrEmpty(p)) return Path.GetDirectoryName(p);
            }
            catch { }
            return AppDomain.CurrentDomain.BaseDirectory;
        }

        public static Config Load(string path)
        {
            Config c = new Config();
            c.SourcePath = path;
            if (!File.Exists(path)) return c;
            string text = File.ReadAllText(path, Encoding.UTF8);
            c.Root = Toml.Parse(text);
            c.ParseAll();
            return c;
        }

        private void ParseAll()
        {
            // window_size = '641x399'
            string ws = Str(Root, "window_size", "");
            if (!string.IsNullOrEmpty(ws))
            {
                string[] sp = ws.ToLowerInvariant().Split('x');
                int w, h;
                if (sp.Length == 2 && int.TryParse(sp[0].Trim(), out w) && int.TryParse(sp[1].Trim(), out h))
                {
                    if (w > 100) WindowW = w;
                    if (h > 100) WindowH = h;
                }
            }
            CloseToTray = Bool(Root, "close_to_tray", true);
            LogVisible = Bool(Root, "log_visible", false);
            BallEnabled = Bool(Root, "ball_enabled", true);
            BallTimeout = ClampBallTimeout(Flt(Root, "ball_timeout", BallTimeoutDefault));
            FileDialog = Str(Root, "file_dialog", "native");
            Hotkey = Str(Root, "hotkey", Hotkeys.Default);
            if (Hotkeys.Parse(Hotkey) == null) Hotkey = Hotkeys.Default;   // 配置里写了坏值 → 回默认
            CategoryOrder = StrList(Root, "category_order");
            ExtraCategories = StrList(Root, "extra_categories");

            // [appearance]
            Dictionary<string, object> ap = Dict(Root, "appearance");
            if (ap != null)
            {
                App.ActionBg1 = Str(ap, "action_bg1", App.ActionBg1);
                App.ActionBg2 = Str(ap, "action_bg2", App.ActionBg2);
                App.ActionHover1 = Str(ap, "action_hover1", App.ActionHover1);
                App.ActionHover2 = Str(ap, "action_hover2", App.ActionHover2);
                App.ActionFg = Str(ap, "action_fg", App.ActionFg);
                App.ActionFont = Int(ap, "action_font", App.ActionFont);
                App.ActionRadius = Int(ap, "action_radius", App.ActionRadius);
                App.CustomBg1 = Str(ap, "custom_bg1", App.CustomBg1);
                App.CustomBg2 = Str(ap, "custom_bg2", App.CustomBg2);
                App.CustomHover1 = Str(ap, "custom_hover1", App.CustomHover1);
                App.CustomHover2 = Str(ap, "custom_hover2", App.CustomHover2);
                App.CustomFg = Str(ap, "custom_fg", App.CustomFg);
                App.BtnW = Int(ap, "btn_w", App.BtnW);
                App.BtnH = Int(ap, "btn_h", App.BtnH);
                App.IconSize = Int(ap, "icon_size", App.IconSize);
                App.RowGap = Int(ap, "row_gap", App.RowGap);
                App.GridCols = Int(ap, "grid_cols", App.GridCols);
                App.TitleFg = Str(ap, "title_fg", App.TitleFg);
                App.TitleFont = Int(ap, "title_font", App.TitleFont);
                App.FontFamily = Str(ap, "font_family", App.FontFamily);
                App.FontFamilyBtn = Str(ap, "font_family_btn", App.FontFamilyBtn);
                App.PageBg1 = Str(ap, "page_bg1", App.PageBg1);
                App.PageBg2 = Str(ap, "page_bg2", App.PageBg2);
                App.TabFg = Str(ap, "tab_fg", App.TabFg);
                App.TabHoverBg = Str(ap, "tab_hover_bg", App.TabHoverBg);
                App.StripWidth = Int(ap, "strip_width", App.StripWidth);
                if (App.StripWidth < 6) App.StripWidth = 6;
                if (App.StripWidth > 40) App.StripWidth = 40;
                App.StripColor = Str(ap, "strip_color", App.StripColor);
            }

            // [category_layout]
            Dictionary<string, object> cl = Dict(Root, "category_layout");
            if (cl != null)
            {
                foreach (KeyValuePair<string, object> kv in cl)
                {
                    Dictionary<string, object> d = kv.Value as Dictionary<string, object>;
                    if (d == null) continue;
                    CatLayout lay = new CatLayout();
                    lay.Name = kv.Key;
                    lay.Mode = Str(d, "mode", "grid").ToLowerInvariant();
                    // ★ 对齐 Python _norm_entry（polar_tool.py L7416-7429）：list 模式缺 cols → 1
                    //   （用户要求「列表就是 1 列」），grid 模式缺 cols → 全局 grid_cols；并夹到 [1,16]。
                    lay.Cols = Int(d, "cols", 0);
                    if (lay.Cols < 1) lay.Cols = (lay.Mode == "list") ? 1 : App.GridCols;
                    if (lay.Cols > 16) lay.Cols = 16;
                    lay.Hidden = Bool(d, "hidden", false);
                    Layouts[kv.Key] = lay;
                }
            }

            // [[custom_buttons]]
            List<object> arr = List(Root, "custom_buttons");
            if (arr != null)
            {
                foreach (object o in arr)
                {
                    Dictionary<string, object> d = o as Dictionary<string, object>;
                    if (d == null) continue;
                    CustomButton b = new CustomButton();
                    b.Text = Str(d, "text", "");
                    b.Title = Str(d, "title", "");
                    b.Path = Str(d, "path", "");
                    b.Args = Str(d, "args", "");
                    b.Category = Str(d, "category", "");
                    b.Opener = Str(d, "opener", "");
                    b.OpenerArgs = Str(d, "opener_args", "");
                    b.Style = Dict(d, "style");
                    b.Icon = Str(d, "icon", "");
                    b.Admin = Bool(d, "admin", false);
                    b.ReadOnly = Bool(d, "readonly", false);
                    List<object> pos = List(d, "pos");
                    if (pos != null && pos.Count >= 2)
                    {
                        long r, cc;
                        if (TryLong(pos[0], out r) && TryLong(pos[1], out cc))
                            b.Pos = new long[] { r, cc };
                    }
                    Buttons.Add(b);
                }
            }
        }

        public CatLayout LayoutOf(string name)
        {
            CatLayout l;
            if (name != null && Layouts.TryGetValue(name, out l)) return l;
            return null;
        }

        /// <summary>分类名列表（不含「全部」），按 category_order 优先、其余按出现顺序。</summary>
        public List<string> SortedCategories()
        {
            List<string> present = new List<string>();
            HashSet<string> seen = new HashSet<string>(StringComparer.Ordinal);
            for (int i = 0; i < Buttons.Count; i++)
            {
                string c = string.IsNullOrEmpty(Buttons[i].Category) ? DefaultCustomCategory : Buttons[i].Category;
                if (c == CategoryAll) continue;
                if (seen.Add(c)) present.Add(c);
            }
            for (int i = 0; i < ExtraCategories.Count; i++)
            {
                string c = ExtraCategories[i];
                if (c == CategoryAll) continue;
                if (seen.Add(c)) present.Add(c);
            }
            List<string> ordered = new List<string>();
            HashSet<string> used = new HashSet<string>(StringComparer.Ordinal);
            for (int i = 0; i < CategoryOrder.Count; i++)
            {
                string c = CategoryOrder[i];
                if (!string.IsNullOrEmpty(c) && seen.Contains(c) && used.Add(c)) ordered.Add(c);
            }
            for (int i = 0; i < present.Count; i++)
                if (used.Add(present[i])) ordered.Add(present[i]);
            return ordered;
        }

        /// <summary>分类栏最终显示的标签（含「全部」在最前，除非被 hidden）。</summary>
        public List<string> VisibleTabs()
        {
            List<string> tabs = new List<string>();
            CatLayout all = LayoutOf(CategoryAll);
            if (all == null || !all.Hidden) tabs.Add(CategoryAll);
            List<string> cats = SortedCategories();
            for (int i = 0; i < cats.Count; i++)
            {
                CatLayout l = LayoutOf(cats[i]);
                if (l != null && l.Hidden) continue;
                tabs.Add(cats[i]);
            }
            if (tabs.Count == 0) tabs.Add(CategoryAll);
            return tabs;
        }

        public List<CustomButton> ButtonsIn(string cat)
        {
            List<CustomButton> list = new List<CustomButton>();
            for (int i = 0; i < Buttons.Count; i++)
            {
                CustomButton b = Buttons[i];
                if (cat == CategoryAll) { list.Add(b); continue; }
                string c = string.IsNullOrEmpty(b.Category) ? DefaultCustomCategory : b.Category;
                if (c == cat) list.Add(b);
            }
            return list;
        }

        // ── 类型访问辅助（容错）──────────────────────────────────────────────
        private static bool TryLong(object o, out long v)
        {
            v = 0;
            if (o is long) { v = (long)o; return true; }
            if (o is bool) { v = ((bool)o) ? 1 : 0; return true; }
            string s = o as string;
            if (s != null) return long.TryParse(s.Trim(), out v);
            return false;
        }

        public static string Str(Dictionary<string, object> d, string k, string def)
        {
            object o;
            if (d == null || !d.TryGetValue(k, out o) || o == null) return def;
            string s = o as string;
            if (s != null) return s;
            if (o is bool) return ((bool)o) ? "true" : "false";
            return Convert.ToString(o, CultureInfo.InvariantCulture);
        }

        public static bool Bool(Dictionary<string, object> d, string k, bool def)
        {
            object o;
            if (d == null || !d.TryGetValue(k, out o) || o == null) return def;
            if (o is bool) return (bool)o;
            string s = o as string;
            if (s != null)
            {
                s = s.Trim().ToLowerInvariant();
                if (s == "true") return true;
                if (s == "false") return false;
            }
            return def;
        }

        public static int Int(Dictionary<string, object> d, string k, int def)
        {
            object o;
            if (d == null || !d.TryGetValue(k, out o) || o == null) return def;
            long v;
            if (TryLong(o, out v)) return (int)v;
            return def;
        }

        /// <summary>读浮点键（TOML 里 <c>3.0</c> 这类没引号的小数会被解析成字符串，这里一并认）。</summary>
        public static double Flt(Dictionary<string, object> d, string k, double def)
        {
            object o;
            if (d == null || !d.TryGetValue(k, out o) || o == null) return def;
            if (o is long) return (double)(long)o;
            if (o is double) return (double)o;
            if (o is bool) return ((bool)o) ? 1.0 : 0.0;
            string s = o as string;
            if (s != null)
            {
                double v;
                if (double.TryParse(s.Trim(), NumberStyles.Float, CultureInfo.InvariantCulture, out v)) return v;
            }
            return def;
        }

        /// <summary>把悬浮球自动收起秒数夹到合法区间。</summary>
        public static double ClampBallTimeout(double sec)
        {
            if (double.IsNaN(sec) || sec < BallTimeoutMin) return BallTimeoutMin;
            if (sec > BallTimeoutMax) return BallTimeoutMax;
            return sec;
        }

        public static Dictionary<string, object> Dict(Dictionary<string, object> d, string k)
        {
            object o;
            if (d == null || !d.TryGetValue(k, out o)) return null;
            return o as Dictionary<string, object>;
        }

        public static List<object> List(Dictionary<string, object> d, string k)
        {
            object o;
            if (d == null || !d.TryGetValue(k, out o)) return null;
            return o as List<object>;
        }

        public static List<string> StrList(Dictionary<string, object> d, string k)
        {
            List<string> r = new List<string>();
            List<object> l = List(d, k);
            if (l == null) return r;
            for (int i = 0; i < l.Count; i++)
            {
                string s = l[i] as string;
                if (s != null) r.Add(s);
                else if (l[i] != null) r.Add(Convert.ToString(l[i], CultureInfo.InvariantCulture));
            }
            return r;
        }
    }

    /// <summary>
    /// 全局热键 spec 的解析 / 格式化（与 Python 版 polar_tool.parse_hotkey 同口径）。
    /// spec 形如 <c>ctrl+shift+p</c>：修饰键 ctrl/shift/alt/win + 一个主键
    /// （字母 / 数字 / F1~F24 / space / tab / 方向键 / 常用符号）。
    /// 必须至少带一个修饰键 —— 否则会抢掉普通按键输入。
    /// </summary>
    public static class Hotkeys
    {
        public const string Default = "ctrl+shift+p";

        public const uint MOD_ALT = 0x0001;
        public const uint MOD_CONTROL = 0x0002;
        public const uint MOD_SHIFT = 0x0004;
        public const uint MOD_WIN = 0x0008;
        public const uint MOD_NOREPEAT = 0x4000;

        public class Parsed
        {
            public uint Mods;
            public int Vk;
            public string Pretty = "";
        }

        private static readonly Dictionary<string, int> Names = MakeNames();

        private static Dictionary<string, int> MakeNames()
        {
            Dictionary<string, int> d = new Dictionary<string, int>(StringComparer.Ordinal);
            d["space"] = 0x20; d["tab"] = 0x09; d["enter"] = 0x0D; d["return"] = 0x0D;
            d["esc"] = 0x1B; d["escape"] = 0x1B; d["backspace"] = 0x08; d["back"] = 0x08;
            d["delete"] = 0x2E; d["del"] = 0x2E; d["insert"] = 0x2D; d["ins"] = 0x2D;
            d["home"] = 0x24; d["end"] = 0x23; d["pageup"] = 0x21; d["pgup"] = 0x21;
            d["pagedown"] = 0x22; d["pgdn"] = 0x22;
            d["up"] = 0x26; d["down"] = 0x28; d["left"] = 0x25; d["right"] = 0x27;
            d["`"] = 0xC0; d["-"] = 0xBD; d["="] = 0xBB; d["["] = 0xDB; d["]"] = 0xDD;
            d["\\"] = 0xDC; d[";"] = 0xBA; d["'"] = 0xDE; d[","] = 0xBC; d["."] = 0xBE; d["/"] = 0xBF;
            return d;
        }

        /// <summary>解析 spec；不合法（无修饰键 / 主键不认识）返回 null。</summary>
        public static Parsed Parse(string spec)
        {
            if (string.IsNullOrEmpty(spec)) return null;
            string[] parts = spec.ToLowerInvariant().Split('+');
            bool ctrl = false, shift = false, alt = false, win = false;
            string key = "";
            for (int i = 0; i < parts.Length; i++)
            {
                string t = parts[i].Trim();
                if (t.Length == 0) continue;
                if (t == "ctrl" || t == "control") ctrl = true;
                else if (t == "shift") shift = true;
                else if (t == "alt") alt = true;
                else if (t == "win" || t == "windows" || t == "meta" || t == "super") win = true;
                else key = t;
            }
            int vk = KeyToVk(key);
            if (vk == 0) return null;
            uint mods = 0;
            if (ctrl) mods |= MOD_CONTROL;
            if (shift) mods |= MOD_SHIFT;
            if (alt) mods |= MOD_ALT;
            if (win) mods |= MOD_WIN;
            if (mods == 0) return null;
            Parsed p = new Parsed();
            p.Vk = vk;
            p.Mods = mods | MOD_NOREPEAT;
            p.Pretty = Pretty(mods, vk);
            return p;
        }

        public static int KeyToVk(string key)
        {
            if (string.IsNullOrEmpty(key)) return 0;
            string k = key.Trim().ToLowerInvariant();
            if (k.Length == 1)
            {
                char c = k[0];
                if (c >= 'a' && c <= 'z') return 0x41 + (c - 'a');
                if (c >= '0' && c <= '9') return 0x30 + (c - '0');
            }
            if (k.Length >= 2 && k.Length <= 3 && k[0] == 'f')
            {
                int n;
                if (int.TryParse(k.Substring(1), out n) && n >= 1 && n <= 24) return 0x70 + (n - 1);
            }
            int v;
            if (Names.TryGetValue(k, out v)) return v;
            return 0;
        }

        /// <summary>VK → spec 主键记号（小写，可被 <see cref="KeyToVk"/> 还原）；不支持返回 ""。</summary>
        public static string TokenOfVk(int vk)
        {
            if (vk >= 0x41 && vk <= 0x5A) return ((char)(vk + 32)).ToString();
            if (vk >= 0x30 && vk <= 0x39) return ((char)vk).ToString();
            if (vk >= 0x70 && vk <= 0x87) return "f" + (vk - 0x70 + 1);
            foreach (KeyValuePair<string, int> kv in Names)
                if (kv.Value == vk) return kv.Key;
            return "";
        }

        public static string Pretty(uint mods, int vk)
        {
            StringBuilder sb = new StringBuilder();
            if ((mods & MOD_CONTROL) != 0) sb.Append("Ctrl+");
            if ((mods & MOD_SHIFT) != 0) sb.Append("Shift+");
            if ((mods & MOD_ALT) != 0) sb.Append("Alt+");
            if ((mods & MOD_WIN) != 0) sb.Append("Win+");
            sb.Append(VkName(vk));
            return sb.ToString();
        }

        public static string VkName(int vk)
        {
            if (vk >= 0x41 && vk <= 0x5A) return ((char)vk).ToString();
            if (vk >= 0x30 && vk <= 0x39) return ((char)vk).ToString();
            if (vk >= 0x70 && vk <= 0x87) return "F" + (vk - 0x70 + 1);
            try { return ((System.Windows.Forms.Keys)vk).ToString(); }
            catch { return "VK" + vk; }
        }
    }

    /// <summary>窗口几何持久化 —— 单独文件 ToolCaddy.json，绝不写进 TOML。</summary>
    public class GeometryStore
    {
        public double Width, Height, Left, Top;
        public string Edge;
        public bool Has;
        // 桌面悬浮球：位置（DIP；-1 = 还没摆过）+ 是否已「缩小到侧边」及停靠边
        public double BallX = -1, BallY = -1;
        public bool BallShrunk;
        public string BallEdge;

        private static string Dir()
        {
            string exeDir = Config.ExeDir();
            try
            {
                string probe = Path.Combine(exeDir, ".toolcaddy_wtest");
                File.WriteAllText(probe, "x");
                File.Delete(probe);
                return exeDir;
            }
            catch
            {
                string ap = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "ToolCaddy");
                Directory.CreateDirectory(ap);
                return ap;
            }
        }

        public static string FilePath()
        {
            return Path.Combine(Dir(), "ToolCaddy.json");
        }

        public static GeometryStore Load()
        {
            GeometryStore g = new GeometryStore();
            try
            {
                string p = FilePath();
                if (!File.Exists(p)) return g;
                string j = File.ReadAllText(p, Encoding.UTF8);
                g.Width = GetNum(j, "width", 0);
                g.Height = GetNum(j, "height", 0);
                g.Left = GetNum(j, "left", 0);
                g.Top = GetNum(j, "top", 0);
                g.Edge = GetStr(j, "edge", null);
                g.BallX = GetNum(j, "ball_x", -1);
                g.BallY = GetNum(j, "ball_y", -1);
                g.BallShrunk = GetBool(j, "ball_shrunk", false);
                g.BallEdge = GetStr(j, "ball_edge", null);
                g.Has = g.Width > 100 && g.Height > 100 && g.Width < 4000 && g.Height < 3000;
            }
            catch { }
            return g;
        }

        public void Save()
        {
            try
            {
                StringBuilder sb = new StringBuilder();
                sb.Append("{\n");
                sb.Append("  \"width\": ").Append(Num(Width)).Append(",\n");
                sb.Append("  \"height\": ").Append(Num(Height)).Append(",\n");
                sb.Append("  \"left\": ").Append(Num(Left)).Append(",\n");
                sb.Append("  \"top\": ").Append(Num(Top)).Append(",\n");
                sb.Append("  \"edge\": ");
                if (string.IsNullOrEmpty(Edge)) sb.Append("null");
                else sb.Append("\"").Append(Edge).Append("\"");
                sb.Append(",\n");
                sb.Append("  \"ball_x\": ").Append(Num(BallX)).Append(",\n");
                sb.Append("  \"ball_y\": ").Append(Num(BallY)).Append(",\n");
                sb.Append("  \"ball_shrunk\": ").Append(BallShrunk ? "true" : "false").Append(",\n");
                sb.Append("  \"ball_edge\": ");
                if (string.IsNullOrEmpty(BallEdge)) sb.Append("null");
                else sb.Append("\"").Append(BallEdge).Append("\"");
                sb.Append("\n}\n");
                File.WriteAllText(FilePath(), sb.ToString(), new UTF8Encoding(false));
            }
            catch { }
        }

        private static string Num(double d)
        {
            return Math.Round(d).ToString(CultureInfo.InvariantCulture);
        }

        private static double GetNum(string json, string key, double def)
        {
            int k = json.IndexOf("\"" + key + "\"", StringComparison.Ordinal);
            if (k < 0) return def;
            int colon = json.IndexOf(':', k);
            if (colon < 0) return def;
            int j = colon + 1;
            while (j < json.Length && char.IsWhiteSpace(json[j])) j++;
            int st = j;
            while (j < json.Length && (char.IsDigit(json[j]) || json[j] == '-' || json[j] == '.' || json[j] == '+' || json[j] == 'e' || json[j] == 'E')) j++;
            double v;
            if (double.TryParse(json.Substring(st, j - st), NumberStyles.Float, CultureInfo.InvariantCulture, out v)) return v;
            return def;
        }

        private static bool GetBool(string json, string key, bool def)
        {
            int k = json.IndexOf("\"" + key + "\"", StringComparison.Ordinal);
            if (k < 0) return def;
            int colon = json.IndexOf(':', k);
            if (colon < 0) return def;
            int j = colon + 1;
            while (j < json.Length && char.IsWhiteSpace(json[j])) j++;
            if (j < json.Length && (json[j] == 't' || json[j] == 'T')) return true;
            if (j < json.Length && (json[j] == 'f' || json[j] == 'F')) return false;
            return GetNum(json, key, def ? 1 : 0) != 0;
        }

        private static string GetStr(string json, string key, string def)
        {
            int k = json.IndexOf("\"" + key + "\"", StringComparison.Ordinal);
            if (k < 0) return def;
            int colon = json.IndexOf(':', k);
            if (colon < 0) return def;
            int j = colon + 1;
            while (j < json.Length && char.IsWhiteSpace(json[j])) j++;
            if (j >= json.Length || json[j] != '"') return def;
            j++;
            int st = j;
            while (j < json.Length && json[j] != '"') { if (json[j] == '\\') j++; j++; }
            return json.Substring(st, j - st);
        }
    }
}