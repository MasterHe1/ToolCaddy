using System;
using System.Collections.Generic;
using System.Globalization;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Imaging;

namespace ToolCaddy
{
    /// <summary>
    /// 「设置」对话框 —— 三个页签：外观 / 布局·分类 / 通用。
    /// 字段、默认值与结果口径对齐 Python 版 SettingsDialog + AppearanceDialog。
    ///
    /// 本对话框只负责收集数据（点「应用」后 <see cref="Applied"/> = true），
    /// 实际落库（写 TOML / 写注册表）由 MainWindow 统一完成。
    /// </summary>
    public class SettingsDialog : Window
    {
        private readonly Config _cfg;

        // 外观
        private readonly Dictionary<string, NumBox> _nums = new Dictionary<string, NumBox>(StringComparer.Ordinal);
        private ComboBox _cboStrip;
        private GridButton _pv;
        private Grid _pvHost;

        // 布局 / 分类
        private StackPanel _layoutPanel;
        private readonly List<string> _catOrder = new List<string>();
        private readonly List<LayRow> _rows = new List<LayRow>();
        private readonly List<string> _newCats = new List<string>();
        private bool _resetLayout;

        // 通用
        private CheckBox _chkLog;
        private CheckBox _chkTray;
        private CheckBox _chkAuto;
        private TextBox _tbHotkey;
        private string _hotkeySpec = Hotkeys.Default;
        private TextBox _tbBallTimeout;

        // ── 结果（点「应用」后有值）─────────────────────────────────────────
        public bool Applied;
        public readonly Dictionary<string, int> Appearance = new Dictionary<string, int>(StringComparer.Ordinal);
        public readonly Dictionary<string, string> AppearanceText = new Dictionary<string, string>(StringComparer.Ordinal);
        public readonly List<CatLayout> Layouts = new List<CatLayout>();
        public readonly List<string> NewCategories = new List<string>();
        public List<string> CategoryOrder = new List<string>();
        public bool ResetLayout;
        public bool LogVisible;
        public bool CloseToTray;
        public bool AutostartOn;
        public string Hotkey = Hotkeys.Default;
        public double BallTimeout = Config.BallTimeoutDefault;

        private class LayRow
        {
            public string Name;
            public ComboBox Mode;
            public NumBox Cols;
            public CheckBox Show;
            public Grid Host;
        }

        // 出厂默认（对齐 polar_tool.DEFAULT_NUM_PARAMS）
        private static readonly Dictionary<string, int> Defaults = MakeDefaults();

        /// <summary>细条指示条可选色（用户要求「只提供几种标准色」）—— 名称 / 十六进制。</summary>
        private static readonly string[][] StripColors = new string[][]
        {
            new string[] { "橙色", "#ea580c" },
            new string[] { "红色", "#dc2626" },
            new string[] { "蓝色", "#2563eb" },
            new string[] { "绿色", "#16a34a" },
            new string[] { "紫色", "#7c3aed" },
            new string[] { "青色", "#0891b2" },
            new string[] { "深灰", "#1e293b" },
            new string[] { "白色", "#ffffff" },
        };

        private static Dictionary<string, int> MakeDefaults()
        {
            Dictionary<string, int> d = new Dictionary<string, int>(StringComparer.Ordinal);
            d["icon_size"] = 50;
            d["btn_w"] = 100;
            d["btn_h"] = 70;
            d["row_gap"] = 10;
            d["action_radius"] = 20;
            d["strip_width"] = 14;
            return d;
        }

        public SettingsDialog(Window owner, Config cfg)
        {
            _cfg = cfg;
            Owner = owner;
            Title = "设置";
            Background = Brushes.White;
            Foreground = Brushes.Black;
            ShowInTaskbar = false;
            WindowStartupLocation = WindowStartupLocation.CenterOwner;
            Width = 660;
            Height = 600;
            MinWidth = 560;
            MinHeight = 460;
            try { FontFamily = new FontFamily("Microsoft YaHei UI"); } catch { }

            Build();
        }

        // ══ 界面 ═══════════════════════════════════════════════════════════
        private void Build()
        {
            Grid root = new Grid();
            root.Margin = new Thickness(14, 12, 14, 12);
            root.RowDefinitions.Add(new RowDefinition { Height = new GridLength(1, GridUnitType.Star) });
            root.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });

            TabControl tabs = new TabControl();
            tabs.Background = Brushes.White;
            tabs.BorderBrush = MainWindow.Brush("#e2e8f0");
            tabs.BorderThickness = new Thickness(1);
            Grid.SetRow(tabs, 0);
            root.Children.Add(tabs);

            tabs.Items.Add(MakeTab("外观", BuildAppearancePage()));
            tabs.Items.Add(MakeTab("布局 / 分类", BuildLayoutPage()));
            tabs.Items.Add(MakeTab("通用", BuildGeneralPage()));

            // 底部按钮（唯一一组）
            StackPanel btns = new StackPanel();
            btns.Orientation = Orientation.Horizontal;
            btns.HorizontalAlignment = HorizontalAlignment.Right;
            btns.Margin = new Thickness(0, 10, 0, 0);
            btns.Children.Add(Ui.DlgButton("取消", false, delegate { DialogResult = false; }));
            btns.Children.Add(Ui.DlgButton("应用", true, delegate { OnApply(); }));
            Grid.SetRow(btns, 1);
            root.Children.Add(btns);

            Content = root;
            SyncPreview();
        }

        private static TabItem MakeTab(string header, UIElement content)
        {
            TabItem t = new TabItem();
            t.Header = header;
            t.Foreground = MainWindow.Brush("#1e293b");
            t.Content = content;
            return t;
        }

        private static ScrollViewer Scroll(UIElement content)
        {
            ScrollViewer sv = new ScrollViewer();
            sv.VerticalScrollBarVisibility = ScrollBarVisibility.Auto;
            sv.HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled;
            sv.Background = Brushes.White;
            sv.Padding = new Thickness(10);
            sv.Content = content;
            return sv;
        }

        // ── 页签 1：外观 ────────────────────────────────────────────────────
        private UIElement BuildAppearancePage()
        {
            StackPanel p = new StackPanel();
            p.Margin = new Thickness(4);

            // 预览
            _pvHost = new Grid();
            _pvHost.Height = 90;
            _pvHost.HorizontalAlignment = HorizontalAlignment.Left;
            _pv = new GridButton("脚本", null, _cfg.App.IconSize, _cfg.App.FontFamilyBtn,
                                 _cfg.App.ActionRadius, "预览", null);
            _pv.HorizontalAlignment = HorizontalAlignment.Left;
            _pv.VerticalAlignment = VerticalAlignment.Top;
            _pv.IsHitTestVisible = false;
            _pvHost.Children.Add(_pv);

            StackPanel pvCap = new StackPanel();
            pvCap.Children.Add(_pvHost);
            TextBlock cap = Ui.Lbl("按钮实际外观（图标在上 / 文字在下）。改下面的数值，这里实时变化；"
                                   + "文字颜色固定深灰、界面字体与按钮字体各自独立。", 11, Ui.C_TIP);
            pvCap.Children.Add(cap);
            p.Children.Add(Ui.Group("预览", pvCap));

            // 数值组（左右两列，对齐 Python 版 columns=2）：
            //   行0 = 图标大小 | 按钮宽
            //   行1 = 行间距   | 按钮高
            //   行2 = 圆角     | （空）
            Grid numGrid = new Grid();
            numGrid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            numGrid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            numGrid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            numGrid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            numGrid.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
            numGrid.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
            numGrid.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });

            AddNum(numGrid, 0, 0, 1, "icon_size", "图标大小(px)", 16, 96, _cfg.App.IconSize);
            AddNum(numGrid, 0, 2, 3, "btn_w", "按钮宽(px)", 60, 200, _cfg.App.BtnW);
            AddNum(numGrid, 1, 0, 1, "row_gap", "行间距(px)", 4, 40, _cfg.App.RowGap);
            AddNum(numGrid, 1, 2, 3, "btn_h", "按钮高(px)", 40, 120, _cfg.App.BtnH);
            AddNum(numGrid, 2, 0, 1, "action_radius", "圆角(px)", 0, 30, _cfg.App.ActionRadius);

            p.Children.Add(Ui.Group("图标 / 间距 / 尺寸", numGrid));

            // 贴边自动隐藏：收起成细条时留出的宽度 + 边缘指示条颜色
            Grid hideGrid = new Grid();
            hideGrid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            hideGrid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            hideGrid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            hideGrid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            hideGrid.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });

            AddNum(hideGrid, 0, 0, 1, "strip_width", "细条宽度(px)", 6, 40, _cfg.App.StripWidth);

            TextBlock clbl = Ui.Lbl("指示色：", 11, Ui.C_LABEL);
            clbl.Margin = new Thickness(0, 4, 6, 4);
            Grid.SetRow(clbl, 0);
            Grid.SetColumn(clbl, 2);
            hideGrid.Children.Add(clbl);

            _cboStrip = BuildStripColorCombo();
            _cboStrip.Margin = new Thickness(0, 4, 16, 4);
            Grid.SetRow(_cboStrip, 0);
            Grid.SetColumn(_cboStrip, 3);
            hideGrid.Children.Add(_cboStrip);

            p.Children.Add(Ui.Group("贴边自动隐藏（收起细条）", hideGrid));

            TextBlock note = Ui.Lbl(
                "提示：图标按正方形填充；按钮高若小于「图标大小 + 26」会被自动抬升，"
                + "保证图标与文字完整显示、互不遮挡。\n"
                + "「每行几个图标」= 列数，在各分类的「布局 / 分类」页单独设置（网格与列表共用同一列数）。\n"
                + "文字固定深灰 12px；界面字体与按钮字体在配置文件里改（font_family / font_family_btn），暂不提供界面设置。\n"
                + "细条宽度 = 窗口藏在屏幕外的宽度；屏幕内实际看得见的约为「宽度 - 8」像素"
                + "（那 8px 是 Windows 的隐形缩放边框）。数字越大越容易看到、碰到，但挡住其它窗口也越多。",
                11, Ui.C_TIP);
            note.Margin = new Thickness(0, 0, 0, 10);
            p.Children.Add(note);

            StackPanel tools = new StackPanel();
            tools.Orientation = Orientation.Horizontal;
            Button reset = Ui.Small("恢复默认外观", delegate { ResetAppearance(); });
            reset.Margin = new Thickness(0);
            reset.ToolTip = "把上面的图标大小 / 间距 / 尺寸全部恢复为出厂默认值";
            tools.Children.Add(reset);
            p.Children.Add(tools);

            return Scroll(p);
        }

        private void AddNum(Grid g, int row, int labCol, int boxCol, string key, string label, int lo, int hi, int val)
        {
            TextBlock l = Ui.Lbl(label + "：", 11, Ui.C_LABEL);
            l.Margin = new Thickness(0, 4, 6, 4);
            Grid.SetRow(l, row);
            Grid.SetColumn(l, labCol);
            g.Children.Add(l);

            NumBox nb = new NumBox(lo, hi, val, 96);
            nb.Margin = new Thickness(0, 4, 16, 4);
            nb.Changed += delegate { SyncPreview(); };
            Grid.SetRow(nb, row);
            Grid.SetColumn(nb, boxCol);
            g.Children.Add(nb);
            _nums[key] = nb;
        }

        private void ResetAppearance()
        {
            foreach (KeyValuePair<string, int> kv in Defaults)
            {
                NumBox nb;
                if (_nums.TryGetValue(kv.Key, out nb)) nb.Value = kv.Value;
            }
            if (_cboStrip != null) _cboStrip.SelectedIndex = 0;   // 橙色
            SyncPreview();
        }

        /// <summary>
        /// 细条指示条颜色下拉框：每项画一个色块 + 颜色名（用户要求「只提供几种标准色」，
        /// 不做自由取色器）。取值为 <see cref="StripColors"/> 里的十六进制串。
        /// </summary>
        private ComboBox BuildStripColorCombo()
        {
            ComboBox cb = new ComboBox();
            cb.FontSize = 12;
            cb.Foreground = Brushes.Black;
            cb.Background = Brushes.White;
            cb.BorderBrush = MainWindow.Brush(Ui.C_BORDER);
            cb.BorderThickness = new Thickness(1.5);
            cb.Height = 26;
            cb.MinWidth = 130;
            cb.HorizontalAlignment = HorizontalAlignment.Left;
            cb.VerticalAlignment = VerticalAlignment.Center;

            string cur = (_cfg.App.StripColor ?? "").Trim().ToLowerInvariant();
            int sel = 0;
            for (int i = 0; i < StripColors.Length; i++)
            {
                StackPanel row = new StackPanel();
                row.Orientation = Orientation.Horizontal;
                System.Windows.Shapes.Rectangle sw = new System.Windows.Shapes.Rectangle();
                sw.Width = 14; sw.Height = 14;
                sw.RadiusX = 3; sw.RadiusY = 3;
                sw.Stroke = MainWindow.Brush("#cbd5e1");
                sw.StrokeThickness = 1;
                sw.Fill = new SolidColorBrush(MainWindow.ParseHex(StripColors[i][1], Colors.Gray));
                sw.VerticalAlignment = VerticalAlignment.Center;
                row.Children.Add(sw);
                TextBlock t = Ui.Lbl(StripColors[i][0], 12, Ui.C_LABEL);
                t.Margin = new Thickness(6, 0, 2, 0);
                row.Children.Add(t);

                ComboBoxItem item = new ComboBoxItem();
                item.Content = row;
                item.Foreground = Brushes.Black;
                item.Background = Brushes.White;
                cb.Items.Add(item);
                if (StripColors[i][1] == cur) sel = i;
            }
            cb.SelectedIndex = sel;
            return cb;
        }

        private void SyncPreview()
        {
            if (_pv == null) return;
            int w = GetNum("btn_w", _cfg.App.BtnW);
            int h = GetNum("btn_h", _cfg.App.BtnH);
            int isz = Math.Max(16, Math.Min(96, GetNum("icon_size", _cfg.App.IconSize)));
            int radius = GetNum("action_radius", _cfg.App.ActionRadius);
            int bh = Math.Max(h, isz + 26);
            _pv.Width = w;
            _pv.Height = bh;
            _pvHost.Height = bh;
            _pv.Icon = DemoIcon(isz, _cfg.App.CustomBg1, _cfg.App.CustomBg2);
            _pv.Radius = radius;
        }

        private int GetNum(string key, int def)
        {
            NumBox nb;
            if (_nums.TryGetValue(key, out nb)) return nb.Value;
            return def;
        }

        /// <summary>画一个演示图标（渐变圆角块 + 「≡」），替代 Python 的 _demo_icon。</summary>
        private static ImageSource DemoIcon(double size, string c1, string c2)
        {
            int px = Math.Max(8, (int)Math.Round(size));
            DrawingVisual dv = new DrawingVisual();
            using (DrawingContext dc = dv.RenderOpen())
            {
                Brush bg = MainWindow.Grad(c1, c2);
                double r = px * 0.22;
                dc.DrawRoundedRectangle(bg, null, new Rect(0, 0, px, px), r, r);
                Pen pen = new Pen(Brushes.White, Math.Max(1.2, px * 0.09));
                double pad = px * 0.26;
                for (int i = 0; i < 3; i++)
                {
                    double y = pad + i * (px - 2 * pad) / 2.0;
                    dc.DrawLine(pen, new Point(pad, y), new Point(px - pad, y));
                }
            }
            RenderTargetBitmap bmp = new RenderTargetBitmap(px, px, 96, 96, PixelFormats.Pbgra32);
            bmp.Render(dv);
            bmp.Freeze();
            return bmp;
        }

        // ── 页签 2：布局 / 分类 ─────────────────────────────────────────────
        private UIElement BuildLayoutPage()
        {
            StackPanel p = new StackPanel();
            p.Margin = new Thickness(4);
            p.Children.Add(Ui.Lbl(
                "「每分类布局」决定点选该分类后，按钮以什么方式显示：\n"
                + "· 图标网格 —— 方形按钮多列并排，列数在右边的「列数」里单独调（建议 4~8 列）。\n"
                + "· 列表 —— 条目式（带目标路径，看得清），列数同样可调。\n"
                + "★ 分类顺序：点每行右边的 ▲▼ 调整；★ 隐藏分类：把该行最右边的「显示」取消勾选。\n"
                + "★ 新增 / 重命名 / 删除分类：右键主界面的分类标签（或点下面的「＋ 新增分类」）。"
                + "只有「全部」是固定分类（恒排第一位），其余分类都可以随意改名、删除。",
                11, Ui.C_TIP));

            _layoutPanel = new StackPanel();
            _layoutPanel.Margin = new Thickness(0, 8, 0, 0);
            p.Children.Add(Ui.Group("每分类布局", _layoutPanel));

            // 初始顺序：「全部」+ 其余分类
            _catOrder.Clear();
            _catOrder.Add(Config.CategoryAll);
            List<string> cats = _cfg.SortedCategories();
            for (int i = 0; i < cats.Count; i++)
                if (cats[i] != Config.CategoryAll) _catOrder.Add(cats[i]);
            RebuildLayoutRows();

            StackPanel tools = new StackPanel();
            tools.Orientation = Orientation.Horizontal;
            tools.Margin = new Thickness(0, 4, 0, 0);
            Button bReset = Ui.Small("重置按钮布局（清空手工位置，恢复自动排布）", delegate { OnResetLayout(); });
            bReset.Margin = new Thickness(0);
            tools.Children.Add(bReset);
            p.Children.Add(tools);

            StackPanel tools2 = new StackPanel();
            tools2.Orientation = Orientation.Horizontal;
            tools2.Margin = new Thickness(0, 6, 0, 0);
            Button bAdd = Ui.Small("＋ 新增分类", delegate { OnAddCategory(); });
            bAdd.Margin = new Thickness(0);
            bAdd.ToolTip = "在主界面分类栏里添加一个新分类（也可在分类标签上右键新增）";
            tools2.Children.Add(bAdd);
            p.Children.Add(tools2);

            return Scroll(p);
        }

        private CatLayout LayoutOf(string name)
        {
            CatLayout l = _cfg.LayoutOf(name);
            if (l != null) return l;
            CatLayout d = new CatLayout();
            d.Name = name;
            d.Mode = "grid";
            d.Cols = _cfg.App.GridCols;
            return d;
        }

        private void RebuildLayoutRows()
        {
            // 保存当前已改的状态
            Dictionary<string, CatLayout> st = new Dictionary<string, CatLayout>(StringComparer.Ordinal);
            for (int i = 0; i < _rows.Count; i++)
            {
                LayRow r = _rows[i];
                CatLayout l = new CatLayout();
                l.Name = r.Name;
                l.Mode = r.Mode.SelectedIndex == 1 ? "list" : "grid";
                l.Cols = r.Cols.Value;
                l.Hidden = !(r.Show.IsChecked == true);
                st[r.Name] = l;
            }
            _layoutPanel.Children.Clear();
            _rows.Clear();
            for (int i = 0; i < _catOrder.Count; i++)
            {
                string nm = _catOrder[i];
                CatLayout cur;
                if (!st.TryGetValue(nm, out cur)) cur = LayoutOf(nm);
                CatLayout existing = _cfg.LayoutOf(nm);
                if (existing != null && !st.ContainsKey(nm)) cur.Hidden = existing.Hidden;
                AddLayoutRow(nm, cur, i);
            }
        }

        private void AddLayoutRow(string name, CatLayout cur, int idx)
        {
            Grid g = new Grid();
            g.Margin = new Thickness(0, 3, 0, 3);
            g.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(96) });               // 分类名
            g.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) }); // 撑开
            g.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });                  // 列数标签
            g.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });                  // 列数框
            g.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });                  // ▲▼
            g.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });                  // 显示

            TextBlock lab = Ui.Lbl(name + "：", 12, Ui.C_LABEL);
            lab.TextTrimming = TextTrimming.CharacterEllipsis;
            lab.HorizontalAlignment = HorizontalAlignment.Left;
            if (name == Config.CategoryAll)
                lab.ToolTip = "「全部」是把各分类的按钮聚合起来的视图，这里设的是它自己的排布方式";
            Grid.SetColumn(lab, 0);
            g.Children.Add(lab);

            ComboBox cb = new ComboBox();
            cb.FontSize = 12;
            cb.Height = 26;
            cb.HorizontalAlignment = HorizontalAlignment.Left;
            cb.MinWidth = 130;
            cb.Items.Add("图标网格");
            cb.Items.Add("列表");
            cb.SelectedIndex = (cur != null && cur.Mode == "list") ? 1 : 0;
            cb.ToolTip = "图标网格：方形按钮多列并排（列数在右边调）\n列表：条目式一行一条，同样支持多列并排（列数在右边调）";
            Grid.SetColumn(cb, 1);
            g.Children.Add(cb);

            TextBlock lc = Ui.Lbl("列数：", 12, Ui.C_LABEL);
            lc.Margin = new Thickness(10, 0, 4, 0);
            Grid.SetColumn(lc, 2);
            g.Children.Add(lc);

            NumBox cols = new NumBox(1, 16, cur != null && cur.Cols > 0 ? cur.Cols : 1, 64);
            cols.ToolTip = "每行并排几个（1~16）";
            Grid.SetColumn(cols, 3);
            g.Children.Add(cols);

            StackPanel mv = new StackPanel();
            mv.Orientation = Orientation.Horizontal;
            mv.Margin = new Thickness(10, 0, 0, 0);
            bool isAll = name == Config.CategoryAll;
            bool canUp = !isAll && idx > 1;
            bool canDown = !isAll && idx < _catOrder.Count - 1;
            Button up = ArrowBtn("\u25B2", canUp, canUp ? "上移「" + name + "」" : (isAll ? "「全部」固定排在第一位" : "上移"));
            Button dn = ArrowBtn("\u25BC", canDown, canDown ? "下移「" + name + "」" : "下移");
            if (canUp) up.Click += delegate { MoveCategory(name, -1); };
            if (canDown) dn.Click += delegate { MoveCategory(name, 1); };
            mv.Children.Add(up);
            mv.Children.Add(dn);
            Grid.SetColumn(mv, 4);
            g.Children.Add(mv);

            CheckBox chk = new CheckBox();
            chk.Content = "显示";
            chk.FontSize = 11;
            chk.Foreground = MainWindow.Brush("#475569");
            chk.Margin = new Thickness(12, 0, 0, 0);
            chk.VerticalAlignment = VerticalAlignment.Center;
            chk.IsChecked = cur == null || !cur.Hidden;
            chk.ToolTip = "取消勾选 = 这个分类不在主界面分类栏显示\n（分类与它的按钮都还在，按钮照常出现在「全部」里）";
            Grid.SetColumn(chk, 5);
            g.Children.Add(chk);

            LayRow row = new LayRow();
            row.Name = name;
            row.Mode = cb;
            row.Cols = cols;
            row.Show = chk;
            row.Host = g;
            _rows.Add(row);
            _layoutPanel.Children.Add(g);
        }

        private static Button ArrowBtn(string glyph, bool enabled, string tip)
        {
            Button b = new Button();
            b.Content = glyph;
            b.Width = 26;
            b.Height = 26;
            b.Padding = new Thickness(0);
            b.FontSize = 10;
            b.Foreground = MainWindow.Brush("#475569");
            b.Background = MainWindow.Brush("#f1f5f9");
            b.BorderBrush = MainWindow.Brush("#cbd5e1");
            b.BorderThickness = new Thickness(1);
            b.Margin = new Thickness(0, 0, 4, 0);
            b.Cursor = System.Windows.Input.Cursors.Hand;
            b.IsEnabled = enabled;
            b.ToolTip = tip;
            return b;
        }

        private void MoveCategory(string name, int delta)
        {
            int i = _catOrder.IndexOf(name);
            if (i < 0) return;
            int j = i + delta;
            if (j <= 0 || j >= _catOrder.Count) return;   // 0 是「全部」，保持不动
            string tmp = _catOrder[i];
            _catOrder[i] = _catOrder[j];
            _catOrder[j] = tmp;
            RebuildLayoutRows();
        }

        private void OnResetLayout()
        {
            MessageBoxResult r = MessageBox.Show(this,
                "确定清空所有手工摆放的按钮位置？\n\n按钮本身不会删除，只会回到「自动排布」。",
                "重置布局", MessageBoxButton.YesNo, MessageBoxImage.Question, MessageBoxResult.No);
            if (r == MessageBoxResult.Yes) _resetLayout = true;
        }

        private void OnAddCategory()
        {
            string name = PromptDialog.Show(this, "新增分类", "分类名称：", "");
            if (name == null) return;
            name = name.Trim();
            if (name.Length == 0) return;
            HashSet<string> known = new HashSet<string>(StringComparer.Ordinal);
            for (int i = 0; i < _catOrder.Count; i++) known.Add(_catOrder[i]);
            for (int i = 0; i < _newCats.Count; i++) known.Add(_newCats[i]);
            if (name == Config.CategoryAll || known.Contains(name))
            {
                MessageBox.Show(this, "「" + name + "」已存在，未重复添加。", "已有分类",
                                MessageBoxButton.OK, MessageBoxImage.Information);
                return;
            }
            _newCats.Add(name);
            _catOrder.Add(name);
            RebuildLayoutRows();
        }

        // ── 页签 3：通用 ────────────────────────────────────────────────────
        private UIElement BuildGeneralPage()
        {
            StackPanel p = new StackPanel();
            p.Margin = new Thickness(4);

            StackPanel gl = new StackPanel();
            _chkLog = new CheckBox();
            _chkLog.Content = "启动时展开「操作日志」";
            _chkLog.FontSize = 12;
            _chkLog.Foreground = MainWindow.Brush("#1e293b");
            _chkLog.Margin = new Thickness(0, 3, 0, 3);
            _chkLog.IsChecked = _cfg.LogVisible;
            _chkLog.ToolTip = "勾选后每次启动都把底部日志区展开";
            gl.Children.Add(_chkLog);

            _chkTray = new CheckBox();
            _chkTray.Content = "关闭窗口时最小化到任务栏（系统托盘），不弹提示（取消勾选 = 直接退出程序）";
            _chkTray.FontSize = 12;
            _chkTray.Foreground = MainWindow.Brush("#1e293b");
            _chkTray.Margin = new Thickness(0, 3, 0, 3);
            _chkTray.IsChecked = _cfg.CloseToTray;
            _chkTray.ToolTip = "勾选：点窗口关闭按钮 = 静默收进任务栏托盘\n真正退出请用托盘图标右键菜单的「退出」\n取消：点关闭按钮 = 直接结束程序";
            gl.Children.Add(_chkTray);

            _chkAuto = new CheckBox();
            _chkAuto.Content = "开机自动启动";
            _chkAuto.FontSize = 12;
            _chkAuto.Foreground = MainWindow.Brush("#1e293b");
            _chkAuto.Margin = new Thickness(0, 3, 0, 3);
            try { _chkAuto.IsChecked = Autostart.Enabled(); } catch { _chkAuto.IsChecked = false; }
            _chkAuto.ToolTip = "写入注册表 HKCU\\Software\\Microsoft\\Windows\\CurrentVersion\\Run，登录 Windows 后自动运行本程序";
            gl.Children.Add(_chkAuto);
            p.Children.Add(Ui.Group("启动 / 关闭", gl));

            // 全局热键
            _hotkeySpec = string.IsNullOrEmpty(_cfg.Hotkey) ? Hotkeys.Default : _cfg.Hotkey;
            StackPanel kl = new StackPanel();
            StackPanel krow = new StackPanel();
            krow.Orientation = Orientation.Horizontal;
            TextBlock klab = Ui.Lbl("快捷键：", 12, Ui.C_LABEL);
            klab.Margin = new Thickness(0, 0, 6, 0);
            klab.VerticalAlignment = VerticalAlignment.Center;
            krow.Children.Add(klab);

            _tbHotkey = new TextBox();
            _tbHotkey.FontSize = 12;
            _tbHotkey.IsReadOnly = true;
            _tbHotkey.Width = 220;
            _tbHotkey.Height = 26;
            _tbHotkey.VerticalContentAlignment = VerticalAlignment.Center;
            _tbHotkey.Background = Brushes.White;
            _tbHotkey.Foreground = Brushes.Black;
            _tbHotkey.Cursor = Cursors.Hand;
            _tbHotkey.Text = PrettyHotkey(_hotkeySpec);
            _tbHotkey.ToolTip = "点这里后直接按下想用的组合键（须含 Ctrl / Shift / Alt / Win 中至少一个）；按 Backspace 恢复默认";
            _tbHotkey.PreviewKeyDown += OnHotkeyKey;
            _tbHotkey.GotKeyboardFocus += delegate { _tbHotkey.Text = "按下组合键…"; };
            _tbHotkey.LostKeyboardFocus += delegate { _tbHotkey.Text = PrettyHotkey(_hotkeySpec); };
            krow.Children.Add(_tbHotkey);

            Button kreset = Ui.Small("恢复默认", delegate
            {
                _hotkeySpec = Hotkeys.Default;
                _tbHotkey.Text = PrettyHotkey(_hotkeySpec);
            });
            kreset.Margin = new Thickness(8, 0, 0, 0);
            kreset.ToolTip = "恢复为 Ctrl+Shift+P";
            krow.Children.Add(kreset);
            kl.Children.Add(krow);
            p.Children.Add(Ui.Group("全局热键", kl));

            // 悬浮球：面板自动收起的秒数（可带一位小数）
            StackPanel bl = new StackPanel();
            StackPanel brow = new StackPanel();
            brow.Orientation = Orientation.Horizontal;
            TextBlock blab = Ui.Lbl("面板自动收起(秒)：", 12, Ui.C_LABEL);
            blab.Margin = new Thickness(0, 0, 6, 0);
            blab.VerticalAlignment = VerticalAlignment.Center;
            brow.Children.Add(blab);

            _tbBallTimeout = new TextBox();
            _tbBallTimeout.FontSize = 12;
            _tbBallTimeout.Width = 70;
            _tbBallTimeout.Height = 26;
            _tbBallTimeout.VerticalContentAlignment = VerticalAlignment.Center;
            _tbBallTimeout.TextAlignment = TextAlignment.Center;
            _tbBallTimeout.Background = Brushes.White;
            _tbBallTimeout.Foreground = Brushes.Black;
            _tbBallTimeout.Text = _cfg.BallTimeout.ToString("0.0", CultureInfo.InvariantCulture);
            _tbBallTimeout.ToolTip = "左键单击悬浮球弹出面板后，面板多久没被点击就自动收起、球回到原处\n"
                                     + "范围 0.5 ~ 60 秒，可带一位小数（如 3.5）";
            _tbBallTimeout.PreviewTextInput += OnBallTimeoutInput;
            brow.Children.Add(_tbBallTimeout);
            bl.Children.Add(brow);
            bl.Children.Add(Ui.Lbl("只影响悬浮球；「悬浮球」本身在托盘图标右键菜单里开关。", 11, Ui.C_TIP));
            p.Children.Add(Ui.Group("悬浮球", bl));

            p.Children.Add(Ui.Lbl("以上设置点「应用」后立即生效（开机自启会直接写注册表；关窗行为、日志展开、全局热键、"
                                   + "悬浮球自动收起时间同时写回配置文件）。",
                                  11, Ui.C_TIP));
            return Scroll(p);
        }

        // ══ 应用 ═══════════════════════════════════════════════════════════
        /// <summary>悬浮球「面板自动收起(秒)」输入框：只允许数字和一个小数点（可带一位小数）。</summary>
        private static void OnBallTimeoutInput(object sender, TextCompositionEventArgs e)
        {
            TextBox tb = sender as TextBox;
            for (int i = 0; i < e.Text.Length; i++)
            {
                char c = e.Text[i];
                if (!char.IsDigit(c) && c != '.' && c != ',') { e.Handled = true; return; }
                if ((c == '.' || c == ',') && tb != null && tb.Text.IndexOf('.') >= 0) { e.Handled = true; return; }
            }
        }

        /// <summary>读秒数输入框：非法（空 / 多个小数点 / 非数字）时退回原配置值，再夹到合法区间。</summary>
        private double ParseBallTimeout()
        {
            if (_tbBallTimeout == null) return Config.BallTimeoutDefault;
            string t = (_tbBallTimeout.Text ?? "").Trim().Replace(',', '.');
            double v;
            if (!double.TryParse(t, NumberStyles.Float, CultureInfo.InvariantCulture, out v))
                v = _cfg.BallTimeout;
            return Config.ClampBallTimeout(v);
        }

        private static string PrettyHotkey(string spec)
        {
            Hotkeys.Parsed p = Hotkeys.Parse(spec);
            return p != null ? p.Pretty : "（未设置）";
        }

        /// <summary>热键输入框：按下组合键就记录（须带修饰键）；Backspace/Delete/Esc 恢复默认。</summary>
        private void OnHotkeyKey(object sender, KeyEventArgs e)
        {
            e.Handled = true;
            Key k = e.Key == Key.System ? e.SystemKey : e.Key;
            if (k == Key.Back || k == Key.Delete || k == Key.Escape)
            {
                _hotkeySpec = Hotkeys.Default;
                _tbHotkey.Text = PrettyHotkey(_hotkeySpec);
                return;
            }
            // 只按修饰键本身时不动
            if (k == Key.LeftCtrl || k == Key.RightCtrl || k == Key.LeftShift || k == Key.RightShift
                || k == Key.LeftAlt || k == Key.RightAlt || k == Key.LWin || k == Key.RWin
                || k == Key.None || k == Key.System) return;

            ModifierKeys mk = Keyboard.Modifiers;
            string spec = "";
            if ((mk & ModifierKeys.Control) != 0) spec += "ctrl+";
            if ((mk & ModifierKeys.Shift) != 0) spec += "shift+";
            if ((mk & ModifierKeys.Alt) != 0) spec += "alt+";
            if ((mk & ModifierKeys.Windows) != 0) spec += "win+";
            if (spec.Length == 0) return;                    // 必须带修饰键
            string tok = Hotkeys.TokenOfVk(KeyInterop.VirtualKeyFromKey(k));
            if (tok.Length == 0) return;                     // 不支持的按键
            spec += tok;
            Hotkeys.Parsed pr = Hotkeys.Parse(spec);
            if (pr == null) return;
            _hotkeySpec = spec;
            _tbHotkey.Text = pr.Pretty;
        }

        private void OnApply()
        {
            Appearance.Clear();
            string[] keys = new string[] { "icon_size", "btn_w", "row_gap", "btn_h", "action_radius", "strip_width" };
            for (int i = 0; i < keys.Length; i++) Appearance[keys[i]] = GetNum(keys[i], Defaults[keys[i]]);

            AppearanceText.Clear();
            int sc = _cboStrip == null ? 0 : Math.Max(0, Math.Min(StripColors.Length - 1, _cboStrip.SelectedIndex));
            AppearanceText["strip_color"] = StripColors[sc][1];

            Layouts.Clear();
            for (int i = 0; i < _rows.Count; i++)
            {
                LayRow r = _rows[i];
                CatLayout l = new CatLayout();
                l.Name = r.Name;
                l.Mode = r.Mode.SelectedIndex == 1 ? "list" : "grid";
                l.Cols = Math.Max(1, Math.Min(16, r.Cols.Value));
                l.Hidden = !(r.Show.IsChecked == true);
                Layouts.Add(l);
            }

            NewCategories.Clear();
            NewCategories.AddRange(_newCats);
            ResetLayout = _resetLayout;
            CategoryOrder.Clear();
            for (int i = 0; i < _catOrder.Count; i++)
                if (_catOrder[i] != Config.CategoryAll) CategoryOrder.Add(_catOrder[i]);

            LogVisible = _chkLog.IsChecked == true;
            CloseToTray = _chkTray.IsChecked == true;
            AutostartOn = _chkAuto.IsChecked == true;
            Hotkey = string.IsNullOrEmpty(_hotkeySpec) ? Hotkeys.Default : _hotkeySpec;
            BallTimeout = ParseBallTimeout();

            Applied = true;
            DialogResult = true;
        }
    }

    /// <summary>极简文本输入框（替代 QInputDialog）。</summary>
    public static class PromptDialog
    {
        public static string Show(Window owner, string title, string label, string initial)
        {
            Window w = new Window();
            w.Title = title;
            w.Owner = owner;
            w.Background = Brushes.White;
            w.Foreground = Brushes.Black;
            w.ShowInTaskbar = false;
            w.WindowStartupLocation = WindowStartupLocation.CenterOwner;
            w.SizeToContent = SizeToContent.Height;
            w.Width = 360;
            w.ResizeMode = ResizeMode.NoResize;
            try { w.FontFamily = new FontFamily("Microsoft YaHei UI"); } catch { }

            StackPanel p = new StackPanel();
            p.Margin = new Thickness(16, 14, 16, 14);
            p.Children.Add(Ui.Lbl(label, 12, Ui.C_LABEL));
            TextBox tb = Ui.Input(initial ?? "", 13);
            tb.Margin = new Thickness(0, 6, 0, 0);
            p.Children.Add(tb);

            string result = null;
            StackPanel btns = new StackPanel();
            btns.Orientation = Orientation.Horizontal;
            btns.HorizontalAlignment = HorizontalAlignment.Right;
            btns.Margin = new Thickness(0, 12, 0, 0);
            btns.Children.Add(Ui.DlgButton("取消", false, delegate { w.DialogResult = false; }));
            btns.Children.Add(Ui.DlgButton("确定", true, delegate { result = tb.Text; w.DialogResult = true; }));
            p.Children.Add(btns);

            w.Content = p;
            w.Loaded += delegate { tb.Focus(); tb.SelectAll(); };
            if (w.ShowDialog() == true) return result;
            return null;
        }
    }
}