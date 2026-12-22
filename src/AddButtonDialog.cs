using System;
using System.IO;
using System.Net;
using System.Text;
using System.Text.RegularExpressions;
using System.Threading;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;

namespace ToolCaddy
{
    /// <summary>
    /// 「添加 / 编辑按钮」对话框 —— 字段与校验对齐 Python 版 AddButtonDialog。
    ///
    /// 校验口径（与 polar_tool.py L2364-2395 一致）：
    ///   · 按钮名称必填；目标必填且（非网址 / 非网络路径 / 非 shell 项 / 非纯文件名时）必须存在；
    ///   · 选「指定程序打开」时，指定程序也必须存在。
    /// 落库由调用方走 ConfigWriter.AddButton，对话框只负责产出 CustomButton。
    ///
    /// v5.9.17 改版（用户需求）：
    ///   · 原来的「启动参数」文本框 → 换成「管理员权限 / 副本」两个勾选项（可同时勾）；
    ///   · 「分类」旁边加「新建…」按钮，可以在对话框里直接建一个新分类；
    ///   · 界面重排成分组卡片（按钮显示 / 点击后打开 / 归属与选项），顶部加标题条。
    /// </summary>
    public class AddButtonDialog : Window
    {
        private const double LabelW = 82;

        private readonly Config _cfg;
        private readonly CustomButton _edit;     // 非空 = 编辑既有按钮（确定时原地更新）
        private readonly CustomButton _seed;     // 初始值来源：编辑时 = _edit；拖入/粘贴预填时单独给

        private TextBox _text;
        private TextBox _title;
        private TextBox _path;
        private CheckBox _admin;                 // 管理员权限（启动参数一栏的勾选项）
        private CheckBox _readOnly;              // 副本（启动选项一栏的勾选项）
        private ComboBox _cat;
        private ComboBox _open;
        private TextBox _opener;
        private TextBox _openerArgs;
        private StackPanel _openBox;
        private TextBlock _err;
        private TextBlock _hint;
        private Button _fetch;

        /// <summary>点「确定」后填好的按钮数据；取消时为 null。</summary>
        public CustomButton Result;

        public AddButtonDialog(Window owner, Config cfg, string category)
            : this(owner, cfg, category, null, false) { }

        public AddButtonDialog(Window owner, Config cfg, string category, CustomButton edit)
            : this(owner, cfg, category, edit, false) { }

        /// <summary>拖入 / Ctrl+V 快速建按钮：字段预填好，但仍按「添加按钮」处理。</summary>
        public AddButtonDialog(Window owner, Config cfg, string category, CustomButton seed, bool asNew)
        {
            _cfg = cfg;
            _edit = asNew ? null : seed;
            _seed = seed;
            Owner = owner;
            Title = _edit == null ? "添加按钮" : "编辑按钮";
            Ui.WhiteWindow(this, 560);
            // ★ 必须给死宽度：只设 SizeToContent=Height 时 WPF 会以"无限宽"去测量提示标签
            //   （TextWrapping.Wrap 在宽度未定时不换行），窗口于是被撑到提示文字一整行的宽
            //   ≈ 满屏。Python 版靠 setMinimumWidth(520) 约束，这里显式给 600。
            Width = 600;
            ResizeMode = ResizeMode.NoResize;
            Build(category);
        }

        // ══ 界面 ═══════════════════════════════════════════════════════════
        private void Build(string category)
        {
            StackPanel root = new StackPanel();
            root.Margin = new Thickness(16, 14, 16, 14);
            root.Background = Brushes.White;

            // ── 顶部标题条 ──
            Border head = new Border();
            head.Background = MainWindow.Grad(_cfg.App.PageBg1, _cfg.App.PageBg2);
            head.CornerRadius = new CornerRadius(8);
            head.Padding = new Thickness(16, 12, 16, 12);
            head.Margin = new Thickness(0, 0, 0, 14);
            StackPanel hs = new StackPanel();
            TextBlock ht = Ui.Lbl(_edit == null ? "添加按钮" : "编辑按钮", 15, _cfg.App.TitleFg);
            ht.FontWeight = FontWeights.Bold;
            TextBlock hsub = Ui.Lbl(
                "填好「名称」和「目标」就能用；也可以把文件 / 文件夹 / 网址直接拖进这个窗口。",
                11.5, Ui.C_TIP);
            hsub.Margin = new Thickness(0, 3, 0, 0);
            hs.Children.Add(ht);
            hs.Children.Add(hsub);
            head.Child = hs;
            root.Children.Add(head);

            // ══ 分组 1：按钮显示 ══
            StackPanel g1 = new StackPanel();

            _text = Ui.Input(_seed != null ? _seed.Text : "", 13);
            _text.MaxLength = 32;
            _text.ToolTip = "如：复位 / 报告（最多 32 字，按钮上太长的部分自动省略）";
            g1.Children.Add(Ui.Row("按钮名称：", _text, LabelW));

            _title = Ui.Input(_seed != null ? _seed.Title : "", 13);
            _title.MaxLength = 40;
            _title.ToolTip = "可选：悬停时显示 / 列表布局里显示在按钮右边（留空则用按钮名称）";
            Grid titleRow = new Grid();
            titleRow.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            titleRow.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            Grid.SetColumn(_title, 0);
            titleRow.Children.Add(_title);
            _fetch = Ui.Small("抓取", delegate { OnFetch(); });
            _fetch.ToolTip = "目标是网址时可用：抓网页标题填到「标题」";
            Grid.SetColumn(_fetch, 1);
            titleRow.Children.Add(_fetch);
            g1.Children.Add(Ui.Row("标题：", titleRow, LabelW));
            root.Children.Add(Ui.Group("按钮显示", g1));

            // ══ 分组 2：点击后打开 ══
            StackPanel g2 = new StackPanel();

            _path = Ui.Input(_seed != null ? _seed.Path : "", 12);
            _path.ToolTip = "程序 / 文件 / 文件夹 / 网址，也可直接粘网络路径 \\\\主机\\共享…";
            Grid pathRow = new Grid();
            pathRow.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            pathRow.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            pathRow.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            Grid.SetColumn(_path, 0);
            pathRow.Children.Add(_path);
            Button bBrowse = Ui.Small("浏览…", delegate { BrowseFile(); });
            bBrowse.ToolTip = "选一个程序或文件";
            Grid.SetColumn(bBrowse, 1);
            pathRow.Children.Add(bBrowse);
            Button bFolder = Ui.Small("文件夹…", delegate { BrowseFolder(); });
            bFolder.ToolTip = "选一个文件夹（或网络位置）作为目标，点击即用资源管理器打开";
            Grid.SetColumn(bFolder, 2);
            pathRow.Children.Add(bFolder);
            g2.Children.Add(Ui.Row("目标 / 程序：", pathRow, LabelW));

            _open = new ComboBox();
            _open.FontSize = 12;
            _open.Height = 28;
            _open.Items.Add("用系统默认程序打开");
            _open.Items.Add("指定程序打开");
            _open.SelectionChanged += delegate { SyncOpenBox(); };
            g2.Children.Add(Ui.Row("打开方式：", _open, LabelW));

            _openBox = new StackPanel();
            Grid openerRow = new Grid();
            openerRow.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            openerRow.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            _opener = Ui.Input(_seed != null ? _seed.Opener : "", 12);
            _opener.ToolTip = "指定用来打开目标的程序，如 WPS / Office…";
            Grid.SetColumn(_opener, 0);
            openerRow.Children.Add(_opener);
            Button bOpener = Ui.Small("浏览…", delegate { BrowseOpener(); });
            Grid.SetColumn(bOpener, 1);
            openerRow.Children.Add(bOpener);
            _openBox.Children.Add(openerRow);
            _openerArgs = Ui.Input(_seed != null ? _seed.OpenerArgs : "", 12);
            _openerArgs.Margin = new Thickness(0, 6, 0, 0);
            _openerArgs.ToolTip = "可选，指定程序的额外参数（一般留空）";
            _openBox.Children.Add(_openerArgs);
            g2.Children.Add(Ui.Row("指定程序：", _openBox, LabelW));
            root.Children.Add(Ui.Group("点击后打开", g2));

            // ══ 分组 3：归属与选项 ══
            StackPanel g3 = new StackPanel();

            _cat = new ComboBox();
            _cat.IsEditable = true;
            _cat.FontSize = 12;
            _cat.Height = 28;
            BuildCategories(category);
            Grid catRow = new Grid();
            catRow.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            catRow.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            Grid.SetColumn(_cat, 0);
            catRow.Children.Add(_cat);
            Button bNewCat = Ui.Small("新建…", delegate { OnNewCategory(); });
            bNewCat.ToolTip = "新建一个分类：直接加进上面的下拉列表并选中（也可以直接在下拉框里手输新名字）";
            Grid.SetColumn(bNewCat, 1);
            catRow.Children.Add(bNewCat);
            g3.Children.Add(Ui.Row("分类：", catRow, LabelW));

            // ★ 用户要求：原来的「启动参数」文本框换成这两个勾选项，可同时勾选
            StackPanel chk = new StackPanel();
            chk.Orientation = Orientation.Horizontal;
            _admin = Ui.Check("管理员权限", _seed != null && _seed.Admin);
            _admin.ToolTip = "勾选后点击按钮会以管理员身份启动目标（Windows 会弹 UAC 确认框）";
            _readOnly = Ui.Check("副本", _seed != null && _seed.ReadOnly);
            _readOnly.ToolTip = "勾选后点击按钮 = 先复制一份到临时目录，再打开那份副本（只读）：\n" +
                                "副本带只读属性，改不动、也存不回原文件，Excel / WPS 打开都是只读的；\n" +
                                "原文件（包括它的属性和内容）一个字节都不动。\n" +
                                "适合看台账 / 报告这类「只想看、不想误改」的文件。";
            chk.Children.Add(_admin);
            chk.Children.Add(_readOnly);
            g3.Children.Add(Ui.Row("启动选项：", chk, LabelW));
            root.Children.Add(Ui.Group("归属与选项", g3));

            // 错误 / 提示
            _err = Ui.Lbl("", 12, Ui.C_ERR);
            _err.Margin = new Thickness(0, 0, 0, 0);
            root.Children.Add(_err);
            _hint = Ui.Lbl("", 12, Ui.C_HINT);
            _hint.Margin = new Thickness(0, 2, 0, 0);
            root.Children.Add(_hint);

            // 取消 / 确定
            StackPanel btns = new StackPanel();
            btns.Orientation = Orientation.Horizontal;
            btns.HorizontalAlignment = HorizontalAlignment.Right;
            btns.Margin = new Thickness(0, 12, 0, 0);
            Button cancel = Ui.DlgButton("取消", false, delegate { DialogResult = false; });
            Button ok = Ui.DlgButton("确定", true, delegate { OnOk(); });
            btns.Children.Add(cancel);
            btns.Children.Add(ok);
            root.Children.Add(btns);

            // 打开方式初始状态（opener 非空 → 指定程序）
            bool hasOpener = _seed != null && !string.IsNullOrEmpty((_seed.Opener ?? "").Trim());
            _open.SelectedIndex = hasOpener ? 1 : 0;
            SyncOpenBox();

            // 拖入文件 / 文件夹 / 程序（含「此电脑」这类外壳虚拟项）自动填充
            AllowDrop = true;
            DragOver += delegate(object s, DragEventArgs e) { MainWindow.SetDropEffect(e); };
            Drop += delegate(object s, DragEventArgs e) { HandleDrop(e); };

            // ★ 用户要求：打开这个窗口时看看剪贴板里有没有刚复制的链接 / 文件路径，
            //   有就问一句要不要自动填进「目标」。只对新建按钮、且目标还空着时提示。
            Loaded += delegate { MaybeFillFromClipboard(); };

            Content = root;
        }

        private void BuildCategories(string current)
        {
            System.Collections.Generic.List<string> cats = _cfg.SortedCategories();
            System.Collections.Generic.HashSet<string> seen = new System.Collections.Generic.HashSet<string>(StringComparer.Ordinal);
            string cur = (current ?? "").Trim();
            if (cur.Length == 0) cur = (_seed != null ? _seed.Category : "");
            if (string.IsNullOrEmpty(cur)) cur = Config.DefaultCustomCategory;
            if (cur == Config.CategoryAll) cur = Config.DefaultCustomCategory;

            // 当前分类先入列，保证选中项不丢
            _cat.Items.Add(cur);
            seen.Add(cur);
            for (int i = 0; i < cats.Count; i++)
                if (cats[i] != Config.CategoryAll && seen.Add(cats[i])) _cat.Items.Add(cats[i]);
            if (seen.Add(Config.DefaultCustomCategory)) _cat.Items.Add(Config.DefaultCustomCategory);
            _cat.Text = cur;
        }

        /// <summary>「新建…」：在对话框里直接建一个分类（加进下拉列表并选中）。</summary>
        private void OnNewCategory()
        {
            string name = Prompt.Text(this, "新建分类", "分类名称（如：Dims工具 / 软件 / 文件）：", "");
            if (name == null) return;
            name = name.Trim();
            if (name.Length == 0) return;
            if (name == Config.CategoryAll)
            {
                _err.Text = "「" + Config.CategoryAll + "」是内置的固定分类，不能新建";
                return;
            }
            for (int i = 0; i < _cat.Items.Count; i++)
            {
                if (string.Equals(Convert.ToString(_cat.Items[i]), name, StringComparison.Ordinal))
                {
                    _cat.Text = name;
                    _err.Text = "";
                    _hint.Text = "分类「" + name + "」已存在，已选中";
                    return;
                }
            }
            _cat.Items.Add(name);
            _cat.Text = name;
            _err.Text = "";
            _hint.Text = "已新建分类「" + name + "」；点「确定」后按钮就会放进这个分类。";
        }

        private void SyncOpenBox()
        {
            bool show = _open.SelectedIndex == 1;
            _openBox.Visibility = show ? Visibility.Visible : Visibility.Collapsed;
        }

        // ══ 浏览 ═══════════════════════════════════════════════════════════
        private void BrowseFile()
        {
            Microsoft.Win32.OpenFileDialog d = new Microsoft.Win32.OpenFileDialog();
            d.Title = "选择程序或文件";
            d.Filter = "所有文件 (*.*)|*.*";
            d.CheckFileExists = false;
            if (d.ShowDialog(this) == true) FillPath(d.FileName);
        }

        private void BrowseFolder()
        {
            System.Windows.Forms.FolderBrowserDialog f = new System.Windows.Forms.FolderBrowserDialog();
            f.Description = "选择文件夹（或网络位置）作为目标";
            if (f.ShowDialog() == System.Windows.Forms.DialogResult.OK) FillPath(f.SelectedPath);
        }

        /// <summary>
        /// 「指定程序」的浏览：默认打开**桌面**（用户要求）——桌面上的程序 / 快捷方式一眼就能挑到。
        /// 如果这一栏已经有值、且那个文件还在，就直接定位到它所在的文件夹，
        /// 免得为了换个同目录的程序（比如换 JetBrains / Office 版本）再从桌面翻回去。
        /// </summary>
        private void BrowseOpener()
        {
            Microsoft.Win32.OpenFileDialog d = new Microsoft.Win32.OpenFileDialog();
            d.Title = "选择用来打开目标的程序";
            d.Filter = "程序 (*.exe)|*.exe|所有文件 (*.*)|*.*";
            d.CheckFileExists = true;
            d.InitialDirectory = OpenerBrowseDir();
            if (d.ShowDialog(this) == true) _opener.Text = d.FileName;
        }

        /// <summary>「指定程序」浏览框的起始目录：现有程序所在目录优先，否则桌面。</summary>
        private string OpenerBrowseDir()
        {
            try
            {
                string cur = (_opener.Text ?? "").Trim().Trim('"');
                if (cur.Length > 0 && File.Exists(cur))
                {
                    string dir = System.IO.Path.GetDirectoryName(cur);
                    if (!string.IsNullOrEmpty(dir) && Directory.Exists(dir)) return dir;
                }
            }
            catch { }
            try
            {
                string desk = Environment.GetFolderPath(Environment.SpecialFolder.DesktopDirectory);
                if (!string.IsNullOrEmpty(desk) && Directory.Exists(desk)) return desk;
            }
            catch { }
            return "";
        }

        /// <summary>填充目标；名称 / 标题为空时用文件名（去扩展名）兜底（对齐 _on_file_selected）。</summary>
        private void FillPath(string path)
        {
            if (string.IsNullOrEmpty(path)) return;
            _path.Text = path;
            // ★ 外壳虚拟项（此电脑 / 回收站 / 开始菜单应用）没有文件名可拆，
            //   必须问系统要本地化显示名，否则会填成一串 "::{20D04FE0-…}"。
            string baseName = Launch.IsShellItem(path) ? MainWindow.BaseNameOf(path) : AutoName(path);
            if (baseName.Length == 0) baseName = MainWindow.BaseNameOf(path);
            if (_text.Text.Trim().Length == 0) _text.Text = Trunc(baseName, 32);
            if (_title.Text.Trim().Length == 0) _title.Text = Trunc(baseName, 40);
        }

        private static string AutoName(string path)
        {
            try { return Path.GetFileNameWithoutExtension(path); }
            catch { return ""; }
        }

        private static string Trunc(string s, int n)
        {
            if (s == null) return "";
            return s.Length <= n ? s : s.Substring(0, n);
        }

        private void HandleDrop(DragEventArgs e)
        {
            // 与主界面共用同一套解析（文件 / 文件夹 / 外壳虚拟项 / 网址）
            System.Collections.Generic.List<string> items = MainWindow.DropTargets(e.Data);
            if (items.Count == 0) return;
            FillPath(items[0]);
            _hint.Text = "已填入拖入的目标";
            e.Handled = true;
        }

        // ══ 剪贴板自动填入 ══════════════════════════════════════════════════
        /// <summary>
        /// 打开「添加按钮」窗口时检查剪贴板：若是网址 / 本地或网络路径 / 外壳项，
        /// 问一句「是否自动填入」。编辑既有按钮、或目标已有内容时不打扰。
        /// </summary>
        private void MaybeFillFromClipboard()
        {
            if (_edit == null && _path.Text.Trim().Length == 0)
            {
                string cand = ClipboardTarget();
                if (cand.Length > 0)
                {
                    MessageBoxResult r = MessageBox.Show(this,
                        "检测到剪贴板里有一个可以当「目标」的东西：\n\n" + cand + "\n\n要自动填入吗？",
                        "自动填入", MessageBoxButton.YesNo, MessageBoxImage.Question);
                    if (r == MessageBoxResult.Yes)
                    {
                        FillPath(cand);
                        _err.Text = "";
                        _hint.Text = "已从剪贴板填入目标；点「确定」即可保存。";
                    }
                }
            }
        }

        /// <summary>剪贴板里像「目标」的内容（文件列表优先，其次是单行文本）。没有则返回空串。</summary>
        private static string ClipboardTarget()
        {
            try
            {
                if (Clipboard.ContainsFileDropList())
                {
                    System.Collections.Specialized.StringCollection files = Clipboard.GetFileDropList();
                    if (files != null && files.Count > 0)
                    {
                        string f = (files[0] ?? "").Trim();
                        if (f.Length > 0) return f;
                    }
                }
            }
            catch { }
            try
            {
                if (!Clipboard.ContainsText()) return "";
                string t = (Clipboard.GetText() ?? "").Trim();
                if (t.Length == 0 || t.Length > 2048) return "";
                int nl = t.IndexOf('\n');       // 多行文本多半不是目标，只取第一行
                if (nl >= 0) t = t.Substring(0, nl).Trim();
                return IsLikelyTarget(t) ? t : "";
            }
            catch { return ""; }
        }

        /// <summary>判断一段文本是否像「目标」：网址 / 网络路径 / 外壳项 / 存在的本地文件或文件夹。</summary>
        private static bool IsLikelyTarget(string s)
        {
            if (string.IsNullOrEmpty(s)) return false;
            if (Launch.AsUrl(s).Length > 0) return true;
            if (Launch.IsNetPath(s)) return true;
            if (Launch.IsShellItem(s)) return true;
            try { if (File.Exists(s) || Directory.Exists(s)) return true; }
            catch { }
            return false;
        }

        /// <summary>
        /// 宽容补全：把聊天软件里常见的「域名/路径」「域名:端口/路径」这种缺 http:// 的写法
        /// 补成 http://。带空格 / 反斜杠（本地路径）的一律不算网址。
        /// </summary>
        private static string GuessUrl(string s)
        {
            s = (s ?? "").Trim().Trim('"');
            if (s.Length == 0) return "";
            if (s.IndexOf(' ') >= 0 || s.IndexOf('\\') >= 0) return "";
            string host = s;
            int cut = s.IndexOf('/');
            if (cut > 0) host = s.Substring(0, cut);
            int colon = host.IndexOf(':');
            if (colon > 0) host = host.Substring(0, colon);
            if (host.Length == 0) return "";
            if (host.IndexOf('.') < 0 && !host.ToLowerInvariant().StartsWith("localhost")) return "";
            return "http://" + s;
        }

        // ══ 抓取网页标题 ════════════════════════════════════════════════════
        private void OnFetch()
        {
            string raw = _path.Text.Trim().Trim('"');
            string url = Launch.AsUrl(raw);
            if (url.Length == 0) url = GuessUrl(raw);
            if (url.Length == 0)
            {
                _hint.Text = "";
                _err.Text = "「抓取」只对网址（http/https）有效";
                return;
            }
            _err.Text = "";
            _hint.Text = "正在抓取网页标题与图标…";
            _fetch.IsEnabled = false;
            ThreadPool.QueueUserWorkItem(delegate
            {
                string title = null;
                string why = null;
                try { title = FetchTitle(url, out why); }
                catch (Exception ex) { title = null; why = ex.Message; }
                bool gotIcon = false;
                try { gotIcon = IconCache.FetchUrlFaviconBlocking(url); }   // 与 Python 版一致：一次拿标题+图标
                catch { }
                Dispatcher.BeginInvoke(new Action(delegate
                {
                    _fetch.IsEnabled = true;
                    if (!string.IsNullOrEmpty(title)) _title.Text = Trunc(title, 40);
                    if (!string.IsNullOrEmpty(title) && gotIcon)
                        _hint.Text = "已抓到：标题「" + title + "」与网站图标";
                    else if (!string.IsNullOrEmpty(title))
                        _hint.Text = "已填入标题「" + title + "」（图标没拿到，不影响使用）";
                    else if (gotIcon)
                        _hint.Text = "已抓到网站图标（该网页没提供标题）";
                    else
                    {
                        _hint.Text = "";
                        _err.Text = string.IsNullOrEmpty(why) ? "未能抓取网页标题与图标" : ("抓取失败：" + why);
                    }
                }));
            });
        }

        /// <summary>
        /// 抓网页标题。原来用 WebClient 有三个坑，导致"填了网址却抓不到"：
        ///   · 只发 "Mozilla/5.0" 这种残废 UA，部分站点直接 403 拒绝；
        ///   · 不声明 Accept-Encoding，也不解压，遇到 gzip/deflate 站点拿到的多半是乱码；
        ///   · 无超时、且 .NET 4.x 默认安全协议老，https 站点常握手失败。
        /// 这里换成 HttpWebRequest：完整 UA、自动解压、10 秒超时、按响应声明的字符集解码，
        /// 并把失败原因（超时 / 网络错误 / 没有 title）通过 why 带回去显示在界面上。
        /// </summary>
        private static string FetchTitle(string url, out string why)
        {
            why = null;
            try { ServicePointManager.SecurityProtocol |= SecurityProtocolType.Tls12; }
            catch { }
            try
            {
                HttpWebRequest req = (HttpWebRequest)WebRequest.Create(url);
                req.UserAgent = "Mozilla/5.0 (Windows NT 10.0; Win64; x64) AppleWebKit/537.36 (KHTML, like Gecko) Chrome/124.0 Safari/537.36";
                req.Accept = "text/html,application/xhtml+xml,application/xml;q=0.9,*/*;q=0.8";
                req.Timeout = 10000;
                req.ReadWriteTimeout = 10000;
                req.AllowAutoRedirect = true;
                req.AutomaticDecompression = DecompressionMethods.GZip | DecompressionMethods.Deflate;
                using (HttpWebResponse resp = (HttpWebResponse)req.GetResponse())
                {
                    Encoding enc = Encoding.UTF8;
                    string cs = resp.CharacterSet;
                    if (!string.IsNullOrEmpty(cs))
                    {
                        try { enc = Encoding.GetEncoding(cs); }
                        catch { }
                    }
                    string html;
                    using (Stream st = resp.GetResponseStream())
                    using (StreamReader sr = new StreamReader(st, enc))
                        html = sr.ReadToEnd();
                    if (string.IsNullOrEmpty(html)) { why = "网页内容为空"; return null; }
                    Match m = Regex.Match(html, "<title[^>]*>(.*?)</title>",
                        RegexOptions.IgnoreCase | RegexOptions.Singleline);
                    if (!m.Success) { why = "网页里没有 <title>"; return null; }
                    string t = Regex.Replace(m.Groups[1].Value, "\\s+", " ").Trim();
                    try { t = WebUtility.HtmlDecode(t); } catch { }
                    if (t.Length == 0) { why = "标题是空的"; return null; }
                    return t;
                }
            }
            catch (WebException we)
            {
                why = we.Status == WebExceptionStatus.Timeout
                    ? "连接超时"
                    : ("网络错误（" + we.Message + "）");
                return null;
            }
            catch (Exception ex)
            {
                why = ex.Message;
                return null;
            }
        }

        // ══ 确定 ═══════════════════════════════════════════════════════════
        private void OnOk()
        {
            string text = _text.Text.Trim();
            string path = _path.Text.Trim().Trim('"');
            if (text.Length == 0) { _err.Text = "请填写按钮名称"; return; }
            if (path.Length == 0) { _err.Text = "请选择要运行的程序 / 要打开的文件，或网址"; return; }
            // ★ 纯文件名（notepad.exe / calc.exe）交给 Windows 按 PATH 解析，不做本地预检
            bool bare = Launch.IsBareName(path);
            if (!Launch.IsUrl(path) && !Launch.IsNetPath(path) && !Launch.IsShellItem(path) && !bare
                && !File.Exists(path) && !Directory.Exists(path))
            {
                _err.Text = "目标不存在：" + path;
                return;
            }
            if (bare && !Launch.IsShellItem(path) && Launch.ResolveOnPath(path) == null)
                _hint.Text = "提示：PATH 里找不到 " + path + "，如点击后没反应，请改用「浏览…」选完整路径。";

            string opener = "";
            string openerArgs = "";
            if (_open.SelectedIndex == 1)
            {
                opener = _opener.Text.Trim().Trim('"');
                if (opener.Length == 0) { _err.Text = "已选「指定程序打开」，请填写或选择程序"; return; }
                if (!Launch.IsShellItem(opener) && !Launch.IsBareName(opener) && !File.Exists(opener))
                {
                    _err.Text = "指定程序不存在：" + opener;
                    return;
                }
                openerArgs = _openerArgs.Text.Trim();
            }
            string cat = (_cat.Text ?? "").Trim();
            if (cat.Length == 0) cat = Config.DefaultCustomCategory;

            CustomButton b = _edit != null ? _edit : new CustomButton();
            b.Text = text;
            b.Title = _title.Text.Trim();
            b.Path = path;
            // ★ 启动参数文本框已取消；编辑既有按钮时**保留**原来的 args 值不动
            if (_edit == null) b.Args = "";
            b.Category = cat;
            b.Opener = opener;
            b.OpenerArgs = openerArgs;
            b.Admin = _admin.IsChecked == true;
            b.ReadOnly = _readOnly.IsChecked == true;
            Result = b;
            DialogResult = true;
        }
    }
}
