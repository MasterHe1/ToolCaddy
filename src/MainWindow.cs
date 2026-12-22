using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Documents;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Threading;

namespace ToolCaddy
{
    /// <summary>
    /// 主窗口：横向分类标签栏 + 图标网格 / 列表 + 底部工具栏（搜索/管理/日志）。
    /// 外观严格对齐 PyQt5 版 polar_tool.py（见其全局 QSS 与 _GridButton / _ListRow）。
    /// </summary>
    public class MainWindow : Window
    {
        private Config _cfg;
        private readonly SideDock _dock;
        private Tray _tray;

        private Grid _host;                 // 按钮区宿主（绝对定位）
        private ScrollViewer _scroll;
        private StackPanel _tabBar;
        private Grid _manageBar;
        private Border _logBox;
        private Grid _root;                                   // 界面根容器（收起时整片染成指示色）
        private bool _pendingCollapsedLook;                   // 已收起但还没上指示色（等滑入动画跑完）
        private GeometryStore _geo;                           // 窗口 + 悬浮球几何（启动时读一次，改动即写回）
        private BallWindow _ball;                             // 桌面悬浮球（可关；见 SetBallEnabled）
        private RichTextBox _logText;
        private FlowDocument _logDoc;
        private Border _bClearLog;
        private TextBox _search;
        private TextBlock _searchHint;
        private TextBlock _logToggleText;

        private string _active;
        private string _searchText = "";
        private double _lastHostWidth = -1;
        private bool _reallyQuit;
        private bool _hotkeyOk;
        private bool _logOpen;

        // ── 全局热键「弹出」模式 ────────────────────────────────────────────
        // 按热键呼出后：3 秒内没在窗口上点击过 → 自动隐藏；点到窗口外面 → 立即隐藏。
        private const int POPUP_MS = 3000;
        private readonly DispatcherTimer _popupTimer = new DispatcherTimer();
        private bool _popupMode;

        // ── 编辑布局 / 拖动排序状态 ─────────────────────────────────────────
        private bool _layoutMode;
        private Border _bLayout;
        private Border _bResetLayout;
        private TextBlock _layoutText;
        private readonly Dictionary<int, Rect> _btnRects = new Dictionary<int, Rect>();
        private string _curMode = "grid";
        private bool _curAbsolute;
        private int _curCols = 5;
        private List<int> _curOrder = new List<int>();
        private Dictionary<int, int[]> _curCells = new Dictionary<int, int[]>();      // 全局格（写回用）
        private Dictionary<int, int[]> _curHitCells = new Dictionary<int, int[]>();  // 命中/落点用格
        private double _gridBw = 100, _gridBh = 70, _gridGap, _gridRowGap = 10;
        private int _dragIdx = -1;
        private string _dragKind;                    // "grid" | "list"
        private Point _dragStart;
        private bool _dragging;
        private Border _dropHint;

        // ── Ctrl 多选（右键批量操作）────────────────────────────────────────
        // 按住 Ctrl 点按钮 = 选中 / 取消选中；已选中任意一个时右键该按钮 → 批量菜单。
        private readonly HashSet<int> _sel = new HashSet<int>();

        // 分类标签拖动排序
        private readonly Dictionary<string, Rect> _tabRects = new Dictionary<string, Rect>();
        private string _dragTabName;
        private Point _tabDragStart;
        private bool _tabDragging;

        private const int HOTKEY_ID = 0xA501;
        private const int WM_HOTKEY = 0x0312;
        private string _hotkeySpec = Hotkeys.Default;
        private string _hotkeyPretty = "Ctrl+Shift+P";

        // 颜色常量（与 polar_tool.py 的 QSS 一致）
        private const string COL_TAB_BORDER = "#e2e8f0";
        private const string COL_GRID_FG = "#334155";
        private const string COL_MANAGE_FG = "#475569";
        private const string COL_LOG_FG = "#64748b";
        private const string COL_LIST_TITLE = "#1e293b";
        private const string COL_LIST_SUB = "#94a3b8";
        // 与 Python 版 WINDOW_TITLE（core/appinfo.py 的 APP_NAME + APP_VERSION）保持一致
        // 窗口标题：版本号从 AssemblyInfo.cs 的 AssemblyVersion 读 → 单一版本源
        //（上线方案 P0-2.3：exe 的文件属性 / 关于框 / 以后做自动更新比对，都用同一个号）
        private static readonly string WINDOW_TITLE = "ToolCaddy v" + AppVersion();

        /// <summary>程序版本（如 "1.0.0"），单一来源 = src\AssemblyInfo.cs。public：关于窗口也要用。</summary>
        public static string AppVersion()
        {
            try
            {
                Version v = System.Reflection.Assembly.GetExecutingAssembly().GetName().Version;
                if (v != null) return v.Major + "." + v.Minor + "." + v.Build;
            }
            catch { }
            return "0.0.0";
        }

        public MainWindow(Config cfg)
        {
            _cfg = cfg;
            // 全局热键：读配置（设置对话框里可改，缺省 ctrl+shift+p）
            _hotkeySpec = string.IsNullOrEmpty(cfg.Hotkey) ? Hotkeys.Default : cfg.Hotkey;
            try
            {
                Hotkeys.Parsed hp = Hotkeys.Parse(_hotkeySpec);
                if (hp != null) _hotkeyPretty = hp.Pretty;
            }
            catch { }
            // 告知 IconCache 配置目录，以便读取同级的 icon_cache（网址 favicon）
            try { IconCache.SetConfigDir(System.IO.Path.GetDirectoryName(_cfg.SourcePath)); } catch { }
            _dock = new SideDock(this);
            // ★ 收起细条宽度来自配置（设置 → 外观「细条宽度」），必须在 BuildUi 之前落到
            //   SideDock.STRIP，因为指示条宽度与 Collapse() 的落点计算都读它。
            try { SideDock.STRIP = _cfg.App.StripWidth; } catch { }
            // ★ 停靠滑出/滑入动画期间，临时关掉按钮区的鼠标命中：
            //   窗口是在静止的鼠标下面滑过去的，按钮会被连续命中、反复悬停重绘并弹 ToolTip，
            //   和逐帧 SetWindowPos 叠在一起就是「鼠标碰到细条弹出时界面卡顿」。
            //   动画一结束立刻恢复（按钮区不可命中时，拖放仍会冒泡到窗口，不影响拖入建按钮）。
            _dock.BusyChanged += delegate(bool busy)
            {
                if (_host != null) _host.IsHitTestVisible = !busy;
                // ★ 用户要求「不要隐藏动画时就变颜色，等隐藏后变颜色」：
                //   收起动画期间保持原界面外观，等滑动结束（busy=false）这一帧才染成指示色。
                if (!busy && _pendingCollapsedLook)
                {
                    _pendingCollapsedLook = false;
                    ApplyCollapsedLook(true);
                }
            };
            _dock.CollapsedChanged += delegate(bool collapsed)
            {
                if (collapsed) _pendingCollapsedLook = true;   // 收起：推迟到动画结束再上色
                else { _pendingCollapsedLook = false; ApplyCollapsedLook(false); }  // 展开：立即恢复原背景
            };

            Title = WINDOW_TITLE;
            // ★ 用户要求：主窗口**不在任务栏出现**（保持隐藏，靠全局热键 / 托盘呼出）。
            //   ShowInTaskbar=false → WPF 给窗口加 WS_EX_TOOLWINDOW，任务栏不再有按钮
            //   （同时也会从 Alt+Tab 列表移除，符合「后台小工具」定位）。
            //   ⚠ SideDock 不能再切这个样式（会把它加回来）→ 见 SideDock 已移除 SetToolwindow。
            ShowInTaskbar = false;

            // 窗口 / 任务栏图标：读 build.ps1 用 /resource:toolcaddy_icon.ico 打进 exe 的嵌入资源。
            // （不设 Window.Icon 时 WPF 标题栏只显示系统默认图标，与 Python 版不一致）
            try
            {
                System.Windows.Resources.StreamResourceInfo sri =
                    Application.GetResourceStream(new Uri("toolcaddy_icon.ico", UriKind.Relative));
                if (sri != null)
                {
                    System.Windows.Media.Imaging.IconBitmapDecoder dec =
                        new System.Windows.Media.Imaging.IconBitmapDecoder(sri.Stream,
                            System.Windows.Media.Imaging.BitmapCreateOptions.PreservePixelFormat,
                            System.Windows.Media.Imaging.BitmapCacheOption.OnLoad);
                    // 取最接近 32px 的一帧：标题栏(16)由它缩小、任务栏/Alt-Tab(32)正好
                    int best = -1;
                    for (int i = 0; i < dec.Frames.Count; i++)
                    {
                        int d = Math.Abs(dec.Frames[i].PixelWidth - 32);
                        if (best < 0 || d < Math.Abs(dec.Frames[best].PixelWidth - 32)) best = i;
                    }
                    if (best >= 0) Icon = dec.Frames[best];
                }
            }
            catch { }
            GeometryStore geo = _geo = GeometryStore.Load();
            if (geo.Has)
            {
                Width = geo.Width; Height = geo.Height;
                Left = geo.Left; Top = geo.Top;
                WindowStartupLocation = WindowStartupLocation.Manual;
            }
            else
            {
                // 配置里的 window_size 是 Python 版的**客户区**尺寸；WPF 的 Width/Height
                // 含非客户区 → 补上窗口边框，使客户区大小与 Python 版一致。
                Width = _cfg.WindowW; Height = _cfg.WindowH;
                try
                {
                    Thickness f = SystemParameters.WindowNonClientFrameThickness;
                    Width += f.Left + f.Right;
                    Height += f.Top + f.Bottom;
                }
                catch { }
                WindowStartupLocation = WindowStartupLocation.CenterScreen;
            }
            try { FontFamily = new FontFamily(_cfg.App.FontFamily); } catch { }
            Background = Grad(_cfg.App.PageBg1, _cfg.App.PageBg2);

            BuildUi();

            // 拖入 / Ctrl+V 快速建按钮（对齐 Python 版 dropEvent / _paste_to_add）
            AllowDrop = true;
            DragOver += OnWindowDragOver;
            Drop += OnWindowDrop;
            PreviewKeyDown += OnPreviewKeyDown;

            SourceInitialized += OnSourceInitialized;
            Loaded += OnLoaded;
            Closing += OnClosing;

            // 热键「弹出」模式（见 ToggleByHotkey）
            _popupTimer.Interval = TimeSpan.FromMilliseconds(POPUP_MS);
            _popupTimer.Tick += OnPopupTick;
            PreviewMouseDown += OnWindowPreviewMouseDown;
            Deactivated += OnWindowDeactivated;
            // ★ 用户要求：**鼠标悬停在弹出的面板上就不要自动关掉**。
            //   鼠标进到面板里 → 把「面板自动收起」那条倒计时掐掉；离开面板 → 重新起一条。
            //   （点击面板同样会把倒计时掐掉，见 OnWindowPreviewMouseDown。）
            MouseEnter += delegate { if (_ballShown && _ballPopupTimer != null) _ballPopupTimer.Stop(); };
            MouseLeave += delegate { if (_ballShown) StartBallPopupTimer(); };
        }

        // ── 界面 ────────────────────────────────────────────────────────────
        private void BuildUi()
        {
            Grid root = new Grid();
            _root = root;
            root.Background = Grad(_cfg.App.PageBg1, _cfg.App.PageBg2);
            root.Margin = new Thickness(14, 10, 14, 10);
            root.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
            root.RowDefinitions.Add(new RowDefinition { Height = new GridLength(1, GridUnitType.Star) });
            root.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
            root.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });

            // 分类标签栏
            Border tabbar = new Border();
            tabbar.Background = Rgba(0x8C, 0xFF, 0xFF, 0xFF);
            tabbar.BorderBrush = Brush(COL_TAB_BORDER);
            tabbar.BorderThickness = new Thickness(1);
            tabbar.CornerRadius = new CornerRadius(12);
            tabbar.Padding = new Thickness(6, 4, 6, 4);
            _tabBar = new StackPanel { Orientation = Orientation.Horizontal };
            tabbar.Child = _tabBar;
            tabbar.Margin = new Thickness(0, 0, 0, 6);
            Grid.SetRow(tabbar, 0);
            root.Children.Add(tabbar);

            // 按钮区（滚动）
            _scroll = new ScrollViewer();
            _scroll.VerticalScrollBarVisibility = ScrollBarVisibility.Auto;
            _scroll.HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled;
            _scroll.Background = Brushes.Transparent;
            _host = new Grid();
            _host.VerticalAlignment = VerticalAlignment.Top;
            _host.HorizontalAlignment = HorizontalAlignment.Stretch;
            _host.SizeChanged += delegate
            {
                if (Math.Abs(_host.ActualWidth - _lastHostWidth) > 0.5) LayoutButtons();
            };
            _scroll.Content = _host;
            _scroll.Margin = new Thickness(0, 15, 0, 6);
            Grid.SetRow(_scroll, 1);
            root.Children.Add(_scroll);

            // 操作日志（默认折叠；展开时显示在底部工具栏「上方」）
            _logBox = BuildLogBox();
            _logBox.Margin = new Thickness(0, 0, 0, 6);
            Grid.SetRow(_logBox, 2);
            root.Children.Add(_logBox);

            // 底部工具栏（固定在窗口最底部）
            _manageBar = BuildManageBar();
            Grid.SetRow(_manageBar, 3);
            root.Children.Add(_manageBar);

            // ★ 收起成细条时露在屏幕内的只有 STRIP - 8 ≈ 6px（其余是 Windows 隐形缩放边框）。
            //   原来露出来的是界面背景（米色渐变），几乎看不见 → 用户要求「边缘隐藏的位置更明显的
            //   颜色区分」。做法（用户指定）：**收起时把窗口 / 根容器的背景整片换成指示色**，
            //   露在屏幕内的那一小截自然就是指示色了（不再叠一个矩形——根容器有 14px 外边距，
            //   贴边的矩形会被挤到客户区内侧、正好落在屏幕外，白忙一场）。
            Content = root;

            _active = ResolveInitialCategory();
            RebuildTabs();
        }

        /// <summary>
        /// 收起 / 展开时切换「边缘位置指示色」：收起时把窗口与根容器的背景整片染成
        /// strip_color 纯色（露在屏幕内的那一小截因此变成指示色）；展开时恢复原界面渐变背景。
        /// ★ 用户方案：不再叠矩形指示条 —— 根容器有 14px 外边距，贴边矩形会被挤到客户区内侧，
        ///   恰好落在屏幕外（这就是「设置了颜色却没变」的原因）；改背景最底层最可靠。
        /// </summary>
        private void ApplyCollapsedLook(bool collapsed)
        {
            Brush bg = collapsed
                ? new SolidColorBrush(ParseHex(_cfg.App.StripColor, Color.FromRgb(0xEA, 0x58, 0x0C)))
                : Grad(_cfg.App.PageBg1, _cfg.App.PageBg2);
            Background = bg;
            if (_root != null) _root.Background = bg;
        }

        /// <summary>
        /// 把配置里的「收起细条宽度 / 指示条颜色」落到运行时（设置保存后调用）。
        /// ★ 宽度同时影响 SideDock.Collapse 的落点计算，故写 SideDock.STRIP；
        ///   颜色立即按当前收起/展开态重刷背景（窗口位置下次收起时才会换新宽度）。
        /// </summary>
        private void ApplyStripSettings()
        {
            if (_cfg == null) return;
            SideDock.STRIP = _cfg.App.StripWidth;
            ApplyCollapsedLook(_dock != null && _dock.Collapsed);
        }

        // ── 分类标签栏 ──────────────────────────────────────────────────────
        private string ResolveInitialCategory()
        {
            List<string> tabs = _cfg.VisibleTabs();
            if (tabs.Count > 0) return tabs[0];
            return Config.CategoryAll;
        }

        private void RebuildTabs()
        {
            _tabBar.Children.Clear();
            List<string> tabs = _cfg.VisibleTabs();
            if (_active != null && !tabs.Contains(_active)) _active = tabs.Count > 0 ? tabs[0] : Config.CategoryAll;
            foreach (string name in tabs)
                _tabBar.Children.Add(BuildTab(name, name == _active));
        }

        private Border BuildTab(string name, bool selected)
        {
            Border b = new Border();
            b.CornerRadius = new CornerRadius(8);
            b.Padding = new Thickness(14, 4, 14, 4);
            b.Margin = new Thickness(0, 0, 4, 0);
            b.Cursor = Cursors.Hand;
            TextBlock t = new TextBlock();
            t.Text = name;
            t.FontSize = 12;
            t.FontWeight = FontWeights.SemiBold;
            t.TextTrimming = TextTrimming.CharacterEllipsis;
            b.Child = t;

            if (selected)
            {
                b.Background = Brush(_cfg.App.ActionBg1);
                t.Foreground = Brushes.White;
            }
            else
            {
                b.Background = Brushes.Transparent;
                t.Foreground = Brush(_cfg.App.TabFg);
                b.MouseEnter += delegate { b.Background = Brush(_cfg.App.TabHoverBg); };
                b.MouseLeave += delegate { b.Background = Brushes.Transparent; };
            }
            b.Tag = name;
            bool isAll = name == Config.CategoryAll;

            // 右键：分类管理菜单（「全部」只给「布局方式」）
            b.MouseRightButtonUp += delegate(object s, MouseButtonEventArgs e)
            {
                ShowCategoryMenu(name);
                e.Handled = true;
            };

            // 左键：拖动排序（「全部」不可拖）/ 单击切换
            b.MouseLeftButtonDown += delegate(object s, MouseButtonEventArgs e)
            {
                if (isAll) return;
                _dragTabName = name;
                _tabDragStart = e.GetPosition(this);
                _tabDragging = false;
            };
            b.MouseMove += delegate(object s, MouseEventArgs e)
            {
                if (isAll || _dragTabName != name) return;
                if (e.LeftButton != MouseButtonState.Pressed) return;
                Point p = e.GetPosition(this);
                if (!_tabDragging)
                {
                    if (Math.Abs(p.X - _tabDragStart.X) + Math.Abs(p.Y - _tabDragStart.Y) < 6) return;
                    _tabDragging = true;
                    b.Cursor = Cursors.SizeAll;
                }
            };
            b.MouseLeftButtonUp += delegate(object s, MouseButtonEventArgs e)
            {
                if (isAll) { SwitchCategory(name); return; }
                bool dragged = _tabDragging && _dragTabName == name;
                _tabDragging = false;
                _dragTabName = null;
                b.Cursor = Cursors.Hand;
                if (dragged) DropTabAt(name, e.GetPosition(_tabBar));
                else SwitchCategory(name);
            };
            return b;
        }

        private void SwitchCategory(string name)
        {
            _active = name;
            _searchText = "";
            if (_search != null && _search.Text.Length > 0) _search.Text = "";
            RebuildTabs();
            LayoutButtons();
        }

        // ── 底部工具栏 ──────────────────────────────────────────────────────
        private Grid BuildManageBar()
        {
            Grid g = new Grid();
            g.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });               // 搜索
            g.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            g.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });               // 编辑布局
            g.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });               // 添加按钮
            g.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });               // 重置布局
            g.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });               // 设置
            g.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });               // 关于
            g.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });               // 操作日志
            g.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });               // 清空

            // 搜索框
            Border sb = new Border();
            sb.Width = 150;
            sb.Height = 26;
            sb.Background = Brushes.White;
            sb.BorderBrush = Brush("#cbd5e1");
            sb.BorderThickness = new Thickness(1.5);
            sb.CornerRadius = new CornerRadius(7);
            sb.Padding = new Thickness(8, 0, 8, 0);
            sb.VerticalAlignment = VerticalAlignment.Center;
            Grid sg = new Grid();
            _search = new TextBox();
            _search.BorderThickness = new Thickness(0);
            _search.Background = Brushes.Transparent;
            _search.FontSize = 12;
            _search.Foreground = Brush("#1e293b");
            _search.VerticalContentAlignment = VerticalAlignment.Center;
            _search.MaxLength = 40;
            _search.CaretBrush = Brush("#1e293b");
            _search.TextChanged += delegate
            {
                _searchHint.Visibility = _search.Text.Length == 0 ? Visibility.Visible : Visibility.Collapsed;
                _searchText = _search.Text ?? "";
                // 搜索时退出编辑布局（拖动与分组重排冲突）
                if (_searchText.Length > 0 && _layoutMode) SetLayoutMode(false);
                LayoutButtons();
            };
            _searchHint = new TextBlock();
            _searchHint.Text = "搜索按钮...";
            _searchHint.FontSize = 12;
            _searchHint.Foreground = Brush("#94a3b8");
            _searchHint.VerticalAlignment = VerticalAlignment.Center;
            _searchHint.IsHitTestVisible = false;
            sg.Children.Add(_search);
            sg.Children.Add(_searchHint);
            sb.Child = sg;
            Grid.SetColumn(sb, 0);
            g.Children.Add(sb);

            // 管理按钮
            _bLayout = ManageButton("编辑布局", delegate { ToggleLayoutMode(); });
            Grid.SetColumn(_bLayout, 2); g.Children.Add(_bLayout);
            _layoutText = (TextBlock)_bLayout.Child;
            Border bAdd = ManageButton("添加按钮", delegate { OnAddButton(); });
            Grid.SetColumn(bAdd, 3); g.Children.Add(bAdd);
            _bResetLayout = ManageButton("重置布局", delegate { OnResetLayout(); });
            _bResetLayout.Visibility = Visibility.Collapsed;
            Grid.SetColumn(_bResetLayout, 4); g.Children.Add(_bResetLayout);
            Border bSet = ManageButton("设置", delegate { OnSettings(); });
            Grid.SetColumn(bSet, 5); g.Children.Add(bSet);
            // 关于（发版署名的入口：版本 / 作者 / 邮箱 / 授权摘要）
            Border bAbout = ManageButton("关于", delegate { OnAbout(); });
            Grid.SetColumn(bAbout, 6); g.Children.Add(bAbout);

            // ▶ 操作日志
            Border bLog = new Border();
            bLog.Background = Brushes.Transparent;
            bLog.Padding = new Thickness(2, 4, 0, 4);
            bLog.Margin = new Thickness(6, 0, 0, 0);
            bLog.Cursor = Cursors.Hand;
            bLog.VerticalAlignment = VerticalAlignment.Center;
            _logToggleText = new TextBlock { Text = "▶ 操作日志", FontSize = 11, FontWeight = FontWeights.SemiBold, Foreground = Brush(COL_LOG_FG) };
            bLog.Child = _logToggleText;
            bLog.MouseEnter += delegate { _logToggleText.Foreground = Brush(_cfg.App.ActionBg1); };
            bLog.MouseLeave += delegate { _logToggleText.Foreground = Brush(COL_LOG_FG); };
            bLog.MouseLeftButtonUp += delegate { ToggleLog(); };
            Grid.SetColumn(bLog, 7); g.Children.Add(bLog);

            // 清空（默认隐藏，随日志开合显隐；位于「▶ 操作日志」之后）
            _bClearLog = ClearButton("清空", delegate { ClearLog(); });
            _bClearLog.Visibility = Visibility.Collapsed;
            Grid.SetColumn(_bClearLog, 8); g.Children.Add(_bClearLog);

            return g;
        }

        /// <summary>工具栏里的「清空」按钮（对齐 QSS 里 #btn_clear：透明底、灰字、悬停浅灰）。</summary>
        private Border ClearButton(string text, RoutedEventHandler onClick)
        {
            Border b = new Border();
            b.Background = Brushes.Transparent;
            b.BorderThickness = new Thickness(0);
            b.CornerRadius = new CornerRadius(6);
            b.Padding = new Thickness(10, 4, 10, 4);
            b.Cursor = Cursors.Hand;
            b.VerticalAlignment = VerticalAlignment.Center;
            TextBlock t = new TextBlock { Text = text, FontSize = 11, FontWeight = FontWeights.SemiBold, Foreground = Brush(COL_LOG_FG) };
            b.Child = t;
            b.MouseEnter += delegate { b.Background = Brush("#f1f5f9"); t.Foreground = Brush("#1e293b"); };
            b.MouseLeave += delegate { b.Background = Brushes.Transparent; t.Foreground = Brush(COL_LOG_FG); };
            b.MouseLeftButtonUp += delegate { if (onClick != null) onClick(b, new RoutedEventArgs()); };
            return b;
        }

        private Border ManageButton(string text, RoutedEventHandler onClick)
        {
            Border b = new Border();
            b.Background = Brushes.White;
            b.BorderBrush = Brush(COL_TAB_BORDER);
            b.BorderThickness = new Thickness(1);
            b.CornerRadius = new CornerRadius(8);
            b.Padding = new Thickness(12, 4, 12, 4);
            b.Margin = new Thickness(6, 0, 0, 0);
            b.Cursor = Cursors.Hand;
            b.VerticalAlignment = VerticalAlignment.Center;
            TextBlock t = new TextBlock { Text = text, FontSize = 11, FontWeight = FontWeights.SemiBold, Foreground = Brush(COL_MANAGE_FG) };
            b.Child = t;
            b.MouseEnter += delegate { b.Background = Brush("#f1f5f9"); b.BorderBrush = Brush("#cbd5e1"); t.Foreground = Brush("#1e293b"); };
            b.MouseLeave += delegate { b.Background = Brushes.White; b.BorderBrush = Brush(COL_TAB_BORDER); t.Foreground = Brush(COL_MANAGE_FG); };
            b.MouseLeftButtonUp += delegate { if (onClick != null) onClick(b, new RoutedEventArgs()); };
            return b;
        }

        // ── 添加按钮 ────────────────────────────────────────────────────────
        private void OnAddButton()
        {
            string cur = _active;
            if (string.IsNullOrEmpty(cur) || cur == Config.CategoryAll) cur = Config.DefaultCustomCategory;
            AddButtonDialog dlg = new AddButtonDialog(this, _cfg, cur);
            if (dlg.ShowDialog() != true || dlg.Result == null) return;

            CustomButton b = dlg.Result;
            if (ConfigWriter.AddButton(_cfg, b))
            {
                ReloadConfig();
                RebuildTabs();
                LayoutButtons();
                AppendLog("已添加按钮「" + b.Text + "」→ " + b.Path
                          + "（打开方式：" + (string.IsNullOrEmpty(b.Opener) ? "系统默认" : b.Opener) + "）", "green");
            }
            else
            {
                AppendLog("添加按钮失败：无法写入配置文件（" + _cfg.SourcePath + "）", "red");
            }
        }

        /// <summary>写入 TOML 后重新载入，使界面立刻反映新数据。</summary>
        private void ReloadConfig()
        {
            try
            {
                Config c = Config.Load(_cfg.SourcePath);
                _cfg = c;
                try { FontFamily = new FontFamily(_cfg.App.FontFamily); } catch { }
                // 收起态下背景必须是指示色，不能无条件刷回界面渐变
                ApplyCollapsedLook(_dock != null && _dock.Collapsed);
            }
            catch { }
        }

        // ── 拖入 / Ctrl+V 快速建按钮（对齐 Python 版 dropEvent / _paste_to_add）──
        //   ① 拖文件 / 文件夹 / 程序 / 网址进窗口即建按钮；落在分类标签上就加到那个分类
        //   ② 单个目标 → 弹「添加按钮」对话框（名称/标题/目标预填好，可再改）
        //   ③ 多个目标 → 按默认值一次建好（同路径重复的跳过并提示）
        //   ④ 复制文件 / 复制一段网址后按 Ctrl+V 同 ②③
        private void OnWindowDragOver(object sender, DragEventArgs e)
        {
            SetDropEffect(e);
            // 正在往窗口里拖东西（拖拽不产生窗口上的 MouseDown）→ 别让它 3 秒超时藏掉
            if (_popupMode) StopPopup();
        }

        /// <summary>
        /// 拖入时统一给出光标的「接受」反馈（主界面与「添加按钮」对话框共用）。
        /// ★ 不能无条件写 Copy：若源（从桌面拖「此电脑」这类外壳虚拟项）的 AllowedEffects
        ///   里**没有 Copy**，OLE 会判定这个落点无效 → Drop 事件根本不触发
        ///   （用户报「拖进去打不开创建按钮界面」却连提示都没有）。所以取交集，
        ///   交集为空时才退回源的允许集，保证光标不是禁止符。
        /// </summary>
        internal static void SetDropEffect(DragEventArgs e)
        {
            DragDropEffects eff = e.AllowedEffects & DragDropEffects.Copy;
            if (eff == DragDropEffects.None) eff = e.AllowedEffects;
            if (eff == DragDropEffects.None) eff = DragDropEffects.Copy;
            e.Effects = eff;
            e.Handled = true;
        }

        private void OnWindowDrop(object sender, DragEventArgs e)
        {
            e.Handled = true;
            List<string> items = DropTargets(e.Data);
            if (items.Count == 0)
            {
                string fmts = "";
                try { string[] fs = e.Data.GetFormats(); if (fs != null) fmts = string.Join(" / ", fs); } catch { }
                AppendLog("拖入的内容认不出目标（支持文件 / 文件夹 / 程序 / 系统项 / 网页链接）。"
                          + "也可以复制后在主界面按 Ctrl+V。"
                          + (fmts.Length > 0 ? "　拖入数据格式：" + fmts : ""), "yellow");
                return;
            }
            string cat = DropCategoryAt(e);
            if (string.IsNullOrEmpty(cat)) cat = _active;
            HandleDroppedItems(items, cat);
        }

        /// <summary>
        /// 拖入内容落地：1 个 → 弹「添加按钮」对话框（可改标题 / 分类 / 指定程序…）；
        /// 多个 → 直接按当前分类快速加成一排按钮。
        /// ★ 「拖进主界面」和「拖到悬浮球上」共用这一段（后者见 <see cref="AcceptDropFromBall"/>），
        ///   保证两条入口的行为完全一致。
        /// </summary>
        private void HandleDroppedItems(List<string> items, string cat)
        {
            if (string.IsNullOrEmpty(cat) || cat == Config.CategoryAll) cat = Config.DefaultCustomCategory;
            if (items.Count == 1) { OpenDropDialog(items[0], cat); return; }
            AddItemsQuick(items, cat);
        }

        /// <summary>
        /// 拖到**悬浮球**上的内容，走和「拖进主界面」完全一样的那条路（用户要求）。
        /// ★ 悬浮球模式下面板平时是收起的（屏幕上只有那颗球），所以这里先把面板唤回来，
        ///   再弹「添加按钮」对话框 —— 用户才看得见新按钮落在哪个分类里。
        /// ★ 分类取「当前正显示的标签」，与拖进主界面时按落点标签取分类的规则一致
        ///   （「全部」不是真实分类，兜底到默认自定义分类）。
        /// </summary>
        internal void AcceptDropFromBall(List<string> items)
        {
            if (items == null || items.Count == 0) return;
            if (!IsVisible) ShowWindow();      // 球模式下 = BallShowPanel（面板出来、球让开）
            HandleDroppedItems(items, _active);
        }

        /// <summary>拖放的落点是否砸在某个分类标签上（「全部」不算）。</summary>
        private string DropCategoryAt(DragEventArgs e)
        {
            try
            {
                Point p = e.GetPosition(_tabBar);
                for (int i = 0; i < _tabBar.Children.Count; i++)
                {
                    FrameworkElement fe = _tabBar.Children[i] as FrameworkElement;
                    if (fe == null) continue;
                    Point rp = fe.TranslatePoint(new Point(0, 0), _tabBar);
                    if (p.X >= rp.X && p.X <= rp.X + fe.ActualWidth
                        && p.Y >= rp.Y && p.Y <= rp.Y + fe.ActualHeight)
                    {
                        string nm = fe.Tag as string;
                        if (!string.IsNullOrEmpty(nm) && nm != Config.CategoryAll) return nm;
                    }
                }
            }
            catch { }
            return null;
        }

        /// <summary>
        /// 从拖放数据里解析出「按钮目标」列表。
        /// 逐层处理（与 Python 版 resolve_drop_items 一致）：
        ///   ① CF_HDROP（真文件 / 文件夹）② 外壳 IDList（此电脑 / 回收站 / 开始菜单应用）
        ///   ③ 纯文本（外壳名先解析成路径，网址原样）
        /// </summary>
        internal static List<string> DropTargets(IDataObject d)
        {
            List<string> list = new List<string>();
            if (d == null) return list;
            try
            {
                if (d.GetDataPresent(DataFormats.FileDrop))
                {
                    string[] f = d.GetData(DataFormats.FileDrop) as string[];
                    if (f != null)
                        for (int i = 0; i < f.Length; i++)
                            if (!string.IsNullOrEmpty(f[i])) list.Add(f[i]);
                }
                if (list.Count == 0)
                {
                    // ★ 外壳虚拟项：外壳给的是「Shell IDList Array」而不是 CF_HDROP，
                    //   不认它就会「拖了没反应」（用户报的「此电脑拖不进来」）。
                    List<string> sh = ShellItems.FromData(d);
                    for (int i = 0; i < sh.Count; i++) list.Add(sh[i]);
                }
                if (list.Count == 0)
                {
                    string t = null;
                    try
                    {
                        if (d.GetDataPresent(DataFormats.UnicodeText)) t = d.GetData(DataFormats.UnicodeText) as string;
                        else if (d.GetDataPresent(DataFormats.Text)) t = d.GetData(DataFormats.Text) as string;
                    }
                    catch { }
                    t = (t ?? "").Trim().Trim('"').Trim();
                    if (t.Length > 0) list.Add(NormalizeShellText(t));
                }
            }
            catch { }
            return list;
        }

        /// <summary>剪贴板 / 拖放的纯文本若是外壳名（shell:… / ::{CLSID}），能解析成路径就先解析。</summary>
        private static string NormalizeShellText(string t)
        {
            if (!Launch.IsShellItem(t)) return t;
            string real = ShellItems.ResolveToPath(t);
            return real.Length > 0 ? real : t;   // UWP 这类解析不出的原样保留（照样能启动）
        }

        /// <summary>主界面 Ctrl+V：剪贴板里是文件 / 文件夹 / 网址时，直接快速建按钮。</summary>
        private void OnPreviewKeyDown(object sender, KeyEventArgs e)
        {
            if (e.Key != Key.V || (Keyboard.Modifiers & ModifierKeys.Control) != ModifierKeys.Control) return;
            // 焦点在输入框（搜索框）里 → 交回系统默认粘贴，不当成「建按钮」
            if (Keyboard.FocusedElement is TextBox) return;
            e.Handled = true;
            PasteToAdd();
        }

        private void PasteToAdd()
        {
            List<string> items = new List<string>();
            try
            {
                System.Collections.Specialized.StringCollection fc = Clipboard.GetFileDropList();
                if (fc != null && fc.Count > 0)
                    for (int i = 0; i < fc.Count; i++) items.Add(fc[i]);
            }
            catch { }
            if (items.Count == 0)
            {
                // ★ 外壳虚拟项（此电脑 / 回收站 / 开始菜单应用）复制后剪贴板里装的是
                //   「Shell IDList Array」，GetFileDropList 取不到 → 自己拆 IDList。
                try
                {
                    List<string> sh = ShellItems.FromData(Clipboard.GetDataObject());
                    for (int i = 0; i < sh.Count; i++) items.Add(sh[i]);
                }
                catch { }
            }
            if (items.Count == 0)
            {
                string t = "";
                try { t = Clipboard.GetText(); } catch { }
                t = (t ?? "").Trim().Trim('"').Trim();
                if (t.Length > 0) items.Add(NormalizeShellText(t));
            }
            if (items.Count == 0)
            {
                AppendLog("剪贴板里没有可用的目标：请先复制文件 / 文件夹 / 网址，再按 Ctrl+V", "yellow");
                return;
            }
            string cat = _active;
            if (string.IsNullOrEmpty(cat) || cat == Config.CategoryAll) cat = Config.DefaultCustomCategory;
            if (items.Count == 1) { OpenDropDialog(items[0], cat); return; }
            AddItemsQuick(items, cat);
        }

        /// <summary>单个拖入 / 粘入项 → 弹「添加按钮」对话框（名称/标题/目标预填好）。</summary>
        private void OpenDropDialog(string path, string cat)
        {
            string name = BaseNameOf(path);
            string text = Trunc(StemOf(name), 32);
            CustomButton seed = new CustomButton();
            seed.Text = text.Length > 0 ? text : "按钮";
            seed.Title = Trunc(name, 40);
            seed.Path = path;
            seed.Category = cat;

            AddButtonDialog dlg = new AddButtonDialog(this, _cfg, cat, seed, true);
            if (dlg.ShowDialog() != true || dlg.Result == null) return;
            CustomButton b = dlg.Result;
            if (ConfigWriter.AddButton(_cfg, b))
            {
                ReloadConfig(); RebuildTabs(); LayoutButtons();
                AppendLog("已添加按钮「" + b.Text + "」→ " + b.Path, "green");
            }
            else
            {
                AppendLog("添加按钮失败：无法写入配置文件（" + _cfg.SourcePath + "）", "red");
            }
        }

        /// <summary>多个目标按默认值一次建好（拖入多个 / Ctrl+V 多个共用）；同路径跳过。</summary>
        private void AddItemsQuick(List<string> items, string cat)
        {
            HashSet<string> have = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            for (int i = 0; i < _cfg.Buttons.Count; i++)
            {
                string p = (_cfg.Buttons[i].Path ?? "").Trim();
                if (p.Length > 0) have.Add(p);
            }
            int added = 0, skipped = 0;
            for (int i = 0; i < items.Count; i++)
            {
                string p = (items[i] ?? "").Trim();
                if (p.Length == 0) continue;
                if (have.Contains(p)) { skipped++; continue; }
                string name = BaseNameOf(p);
                string text = Trunc(StemOf(name), 32);
                CustomButton b = new CustomButton();
                b.Text = text.Length > 0 ? text : "按钮";
                b.Title = name;
                b.Path = p;
                b.Args = "";
                b.Category = cat;
                b.Opener = "";
                b.OpenerArgs = "";
                if (ConfigWriter.AddButton(_cfg, b)) { have.Add(p); added++; }
            }
            if (added > 0)
            {
                ReloadConfig(); RebuildTabs(); LayoutButtons();
                string msg = "已添加 " + added + " 个按钮到「" + cat + "」";
                if (skipped > 0) msg += "（另有 " + skipped + " 个已存在，跳过）";
                AppendLog(msg, "green");
            }
            else if (skipped > 0)
            {
                AppendLog("这 " + skipped + " 个目标都已经在列表里了，未重复添加", "yellow");
            }
        }

        /// <summary>目标 → 按钮名（网址取域名）。对齐 Python 版 _base_name_of。</summary>
        internal static string BaseNameOf(string path)
        {
            string s = (path ?? "").Trim();
            if (s.Length == 0) return "";
            if (Launch.IsUrl(s))
            {
                try
                {
                    Uri u = new Uri(Launch.AsUrl(s));
                    if (!string.IsNullOrEmpty(u.Host)) return u.Host;
                }
                catch { }
                return s;
            }
            if (Launch.IsShellItem(s))
            {
                // 外壳虚拟项：先问系统要**本地化显示名** ——
                //   ::{20D04FE0-…} → 「此电脑」（不然按钮名会变成 "{20D04FE…" 这种乱码）
                //   shell:AppsFolder\…Calculator…!App → 「计算器」
                string nm = ShellItems.DisplayName(s);
                if (nm.Length > 0) return nm;
                string seg = s.TrimEnd('\\', '/');
                int a = seg.LastIndexOf('\\');
                int b = seg.LastIndexOf('/');
                int kk = a > b ? a : b;
                seg = kk >= 0 ? seg.Substring(kk + 1) : seg;
                int bang = seg.IndexOf('!');            // shell:AppsFolder\AUMID!AppId
                if (bang >= 0) seg = seg.Substring(0, bang);
                seg = System.Text.RegularExpressions.Regex.Replace(seg, "_[a-z0-9]{13}$", "");
                int dot = seg.LastIndexOf('.');
                if (dot >= 0 && dot < seg.Length - 1) seg = seg.Substring(dot + 1);
                return seg.Length > 0 ? seg : s;
            }
            string t = s.TrimEnd('\\', '/');
            int i = t.LastIndexOf('\\');
            int j = t.LastIndexOf('/');
            int k = i > j ? i : j;
            return k >= 0 ? t.Substring(k + 1) : t;
        }

        /// <summary>去掉扩展名（等价 os.path.splitext(name)[0]）。</summary>
        private static string StemOf(string name)
        {
            string s = name ?? "";
            int d = s.LastIndexOf('.');
            return d > 0 ? s.Substring(0, d) : s;
        }

        private static string Trunc(string s, int n)
        {
            if (s == null) return "";
            return s.Length <= n ? s : s.Substring(0, n);
        }

        // ── 关于 ────────────────────────────────────────────────────────────
        /// <summary>
        /// 「关于 ToolCaddy」：版本 / 作者 / 邮箱 / 授权摘要（发版署名用）。
        /// ★ Owner = this：居中于主窗口；对话框是模态的，关掉之前不会误操作主界面。
        /// </summary>
        private void OnAbout()
        {
            AboutWindow dlg = new AboutWindow(this);
            dlg.ShowDialog();
            AppendLog("查看「关于 ToolCaddy」", "black");
        }

        // ── 设置 ────────────────────────────────────────────────────────────
        private void OnSettings()
        {
            SettingsDialog dlg = new SettingsDialog(this, _cfg);
            if (dlg.ShowDialog() != true || !dlg.Applied) return;

            // 1) 外观（数值 + 文本：细条宽度 / 指示条颜色）
            ConfigWriter.SaveAppearanceNumbers(_cfg, dlg.Appearance);
            ConfigWriter.SaveAppearanceText(_cfg, dlg.AppearanceText);

            // 2) 每分类布局（含「全部」；缺记录的现存分类补默认）
            List<CatLayout> final = new List<CatLayout>();
            HashSet<string> have = new HashSet<string>(StringComparer.Ordinal);
            for (int i = 0; i < dlg.Layouts.Count; i++)
            {
                final.Add(dlg.Layouts[i]);
                have.Add(dlg.Layouts[i].Name);
            }
            List<string> cats = _cfg.SortedCategories();
            for (int i = 0; i < cats.Count; i++)
            {
                if (have.Contains(cats[i])) continue;
                CatLayout l = new CatLayout();
                l.Name = cats[i];
                l.Mode = "grid";
                l.Cols = _cfg.App.GridCols;
                final.Add(l);
                have.Add(cats[i]);
            }
            ConfigWriter.SaveCategoryLayouts(_cfg, final);

            // 3) 重置按钮布局
            if (dlg.ResetLayout)
            {
                ConfigWriter.ResetLayout(_cfg);
                AppendLog("已重置按钮布局（恢复自动排布）", "green");
            }

            // 4) 新增分类
            List<string> extra = new List<string>(_cfg.ExtraCategories);
            bool extraChanged = false;
            for (int i = 0; i < dlg.NewCategories.Count; i++)
            {
                string c = (dlg.NewCategories[i] ?? "").Trim();
                if (c.Length == 0 || c == Config.CategoryAll || extra.Contains(c)) continue;
                extra.Add(c);
                extraChanged = true;
            }
            if (extraChanged) ConfigWriter.SaveExtraCategories(_cfg, extra);

            // 5) 分类顺序（先重载，让 SortedCategories 反映新增分类）
            ReloadConfig();
            HashSet<string> known = new HashSet<string>(StringComparer.Ordinal);
            List<string> knownList = _cfg.SortedCategories();
            for (int i = 0; i < knownList.Count; i++) known.Add(knownList[i]);
            List<string> merged = new List<string>();
            for (int i = 0; i < dlg.CategoryOrder.Count; i++)
                if (known.Contains(dlg.CategoryOrder[i]) && !merged.Contains(dlg.CategoryOrder[i]))
                    merged.Add(dlg.CategoryOrder[i]);
            for (int i = 0; i < _cfg.CategoryOrder.Count; i++)
                if (known.Contains(_cfg.CategoryOrder[i]) && !merged.Contains(_cfg.CategoryOrder[i]))
                    merged.Add(_cfg.CategoryOrder[i]);
            for (int i = 0; i < knownList.Count; i++)
                if (!merged.Contains(knownList[i])) merged.Add(knownList[i]);
            ConfigWriter.SaveCategoryOrder(_cfg, merged);

            // 6) 通用 / 行为
            ConfigWriter.SaveGeneral(_cfg, dlg.LogVisible, dlg.CloseToTray);
            bool autoNow = Autostart.Enabled();
            if (dlg.AutostartOn != autoNow)
            {
                Autostart.Set(dlg.AutostartOn);
                AppendLog(dlg.AutostartOn ? "已开启开机自启（写注册表 HKCU…Run）" : "已关闭开机自启", "blue");
            }

            // 6b) 全局热键：改了才写库 + 重新注册
            if (!string.IsNullOrEmpty(dlg.Hotkey) && dlg.Hotkey != _hotkeySpec)
            {
                _hotkeySpec = dlg.Hotkey;
                ConfigWriter.SaveHotkey(_cfg, _hotkeySpec);
                ApplyHotkey();
                if (_hotkeyOk) AppendLog("全局热键已改为 " + _hotkeyPretty, "green");
                else AppendLog("⚠ 全局热键 " + _hotkeyPretty + " 注册失败：可能已被其它程序占用（不影响其它功能）", "yellow");
            }

            // 6c) 悬浮球「面板自动收起(秒)」：改了才写库；写进 _cfg 后下一次倒计时就用新值
            double ballSec = Config.ClampBallTimeout(dlg.BallTimeout);
            if (Math.Abs(ballSec - _cfg.BallTimeout) > 0.001)
            {
                ConfigWriter.SaveBallTimeout(_cfg, ballSec);
                _cfg.BallTimeout = ballSec;
                AppendLog("悬浮球自动收起时间已改为 " + ballSec.ToString("0.0", CultureInfo.InvariantCulture) + " 秒", "green");
            }

            // 7) 重建视图
            ReloadConfig();
            ApplyStripSettings();
            RebuildTabs();
            LayoutButtons();
            AppendLog("已保存设置", "green");
        }

        // ── 编辑布局：开关 / 重置 ───────────────────────────────────────────
        private void SetLayoutMode(bool on)
        {
            _layoutMode = on;
            if (_layoutText != null) _layoutText.Text = on ? "完成布局" : "编辑布局";
            if (_bResetLayout != null)
                _bResetLayout.Visibility = on ? Visibility.Visible : Visibility.Collapsed;
            if (!on) HideDropHint();
        }

        private void ToggleLayoutMode()
        {
            SetLayoutMode(!_layoutMode);
            if (_layoutMode)
            {
                if (_active == Config.CategoryAll)
                {
                    AppendLog("编辑布局（全部）：拖动按钮到目标位置（虚线框实时显示落点）"
                              + " —— 松手后源按钮插到该位次、其余按钮顺延（不是互换）；"
                              + "完成后点「完成布局」。", "blue");
                }
                else
                {
                    AppendLog("编辑布局（" + _active + "）：拖动按钮到本分类的另一个按钮上"
                              + "（虚线框实时显示落点），源按钮插到它的位次、其余顺延；"
                              + "完成后点「完成布局」。", "blue");
                }
            }
            LayoutButtons();
        }

        private void OnResetLayout()
        {
            MessageBoxResult r = MessageBox.Show(this,
                "确定清空所有手工摆放的按钮位置？\n\n按钮本身不会删除，只会回到「自动排布」。",
                "重置布局", MessageBoxButton.YesNo, MessageBoxImage.Question);
            if (r != MessageBoxResult.Yes) return;
            if (ConfigWriter.ResetLayout(_cfg))
            {
                ReloadConfig();
                RebuildTabs();
                LayoutButtons();
                AppendLog("已重置按钮布局（恢复自动排布）", "green");
            }
            else AppendLog("重置布局失败：无法写入配置文件（" + _cfg.SourcePath + "）", "red");
        }

        // ── 拖动排序：落点计算 / 虚线预览 ───────────────────────────────────
        private void AttachGridDrag(FrameworkElement el, int index)
        {
            if (!_layoutMode) return;
            el.Cursor = Cursors.SizeAll;
            el.MouseLeftButtonDown += delegate(object s, MouseButtonEventArgs e)
            {
                _dragKind = "grid"; _dragIdx = index;
                _dragStart = e.GetPosition(this); _dragging = false;
            };
            el.MouseMove += delegate(object s, MouseEventArgs e)
            {
                if (_dragKind != "grid" || _dragIdx != index) return;
                if (e.LeftButton != MouseButtonState.Pressed) return;
                Point p = e.GetPosition(this);
                if (!_dragging)
                {
                    if (Math.Abs(p.X - _dragStart.X) + Math.Abs(p.Y - _dragStart.Y) < 6) return;
                    _dragging = true;
                    AppendLog("开始拖动「" + _cfg.Buttons[index].Display + "」…", "blue");
                }
                ShowDropHintAtCell(CellAtHost(e.GetPosition(_host)));
            };
            el.MouseLeftButtonUp += delegate(object s, MouseButtonEventArgs e)
            {
                if (_dragKind != "grid" || _dragIdx != index) return;
                int src = _dragIdx;
                bool moved = _dragging;
                _dragIdx = -1; _dragging = false;
                HideDropHint();
                if (!moved) return;
                int[] cell = CellAtHost(e.GetPosition(_host));
                if (cell == null) { AppendLog("松开的位置不在网格上，按钮位置未改变", "yellow"); return; }
                ReorderGrid(src, cell);
            };
        }

        private void AttachListDrag(FrameworkElement el, int index)
        {
            if (!_layoutMode) return;
            el.Cursor = Cursors.SizeAll;
            el.MouseLeftButtonDown += delegate(object s, MouseButtonEventArgs e)
            {
                _dragKind = "list"; _dragIdx = index;
                _dragStart = e.GetPosition(this); _dragging = false;
                // ★ WPF 不像 Qt 有「隐式鼠标抓取」：按下后若不 Capture，鼠标一离开本行，
                //   后续事件（含 MouseLeftButtonUp）就只发给鼠标当时所在的那个元素，
                //   源行的 up 处理器永远收不到 → 列表里按钮根本拖不动
                //   （用户报「列表模式下按钮不能拖动」「网页按钮不能拖动」）。
                //   网格按钮能拖，是因为 GridButton.OnMouseLeftButtonDown 里已经 CaptureMouse()。
                try { el.CaptureMouse(); } catch { }
            };
            el.MouseMove += delegate(object s, MouseEventArgs e)
            {
                if (_dragKind != "list" || _dragIdx != index) return;
                if (e.LeftButton != MouseButtonState.Pressed) return;
                Point p = e.GetPosition(this);
                if (!_dragging)
                {
                    if (Math.Abs(p.X - _dragStart.X) + Math.Abs(p.Y - _dragStart.Y) < 6) return;
                    _dragging = true;
                    AppendLog("开始拖动「" + _cfg.Buttons[index].Display + "」…（列表：拖到目标行松手即插入，其余顺延）", "blue");
                }
                ShowDropHintAtRect(IndexAtHost(e.GetPosition(_host)));
            };
            el.MouseLeftButtonUp += delegate(object s, MouseButtonEventArgs e)
            {
                if (_dragKind != "list" || _dragIdx != index) return;
                int src = _dragIdx;
                bool moved = _dragging;
                _dragIdx = -1; _dragging = false;
                HideDropHint();
                try { if (el.IsMouseCaptured) el.ReleaseMouseCapture(); } catch { }
                if (!moved) return;
                int dst = IndexAtHost(e.GetPosition(_host));
                if (dst < 0) { AppendLog("松开的位置不在列表条目上，顺序未改变", "yellow"); return; }
                ReorderList(src, dst);
            };
        }

        /// <summary>宿主坐标 → 网格格子 (row, col)；不在网格上返回 null。</summary>
        private int[] CellAtHost(Point p)
        {
            for (int i = 0; i < _curOrder.Count; i++)
            {
                int idx = _curOrder[i];
                Rect r;
                if (!_btnRects.TryGetValue(idx, out r)) continue;
                if (p.X >= r.X && p.X <= r.X + r.Width && p.Y >= r.Y && p.Y <= r.Y + r.Height)
                {
                    int[] c;
                    if (_curHitCells.TryGetValue(idx, out c)) return c;
                }
            }
            if (!_layoutMode || _curMode != "grid") return null;
            if (p.X < 0 || p.Y < 0) return null;
            double stepX = _gridBw + _gridGap;
            double stepY = _gridBh + _gridRowGap;
            if (stepX <= 0) stepX = _gridBw;
            if (stepY <= 0) stepY = _gridBh;
            double fcol = Math.Floor(p.X / stepX);
            double frow = Math.Floor(p.Y / stepY);
            if (fcol < 0) fcol = 0;
            if (frow < 0) frow = 0;
            if (fcol > 15) fcol = 15;
            if (frow > 5000) frow = 5000;
            int col = (int)fcol, row = (int)frow;
            if (_curCols > 0 && col >= _curCols) col = _curCols - 1;
            return new int[] { row, col };
        }

        /// <summary>宿主坐标 → 命中的按钮下标（列表视图用）；没命中返回 -1。</summary>
        private int IndexAtHost(Point p)
        {
            for (int i = 0; i < _curOrder.Count; i++)
            {
                int idx = _curOrder[i];
                Rect r;
                if (!_btnRects.TryGetValue(idx, out r)) continue;
                if (p.X >= r.X && p.X <= r.X + r.Width && p.Y >= r.Y && p.Y <= r.Y + r.Height) return idx;
            }
            return -1;
        }

        private void EnsureDropHint()
        {
            if (_host == null) return;
            _dropHint = new Border();
            _dropHint.BorderBrush = Brush("#6366f1");
            _dropHint.BorderThickness = new Thickness(2);
            _dropHint.CornerRadius = new CornerRadius(10);
            SolidColorBrush bg = new SolidColorBrush(Color.FromArgb(0x2E, 0x63, 0x66, 0xF1));
            bg.Freeze();
            _dropHint.Background = bg;
            _dropHint.IsHitTestVisible = false;
            _dropHint.HorizontalAlignment = HorizontalAlignment.Left;
            _dropHint.VerticalAlignment = VerticalAlignment.Top;
            _dropHint.Visibility = Visibility.Collapsed;
            _host.Children.Add(_dropHint);
            Panel.SetZIndex(_dropHint, 999);
        }

        private void ShowDropHint(Rect r)
        {
            if (_dropHint == null) return;
            _dropHint.Margin = new Thickness(r.X, r.Y, 0, 0);
            _dropHint.Width = r.Width;
            _dropHint.Height = r.Height;
            _dropHint.Visibility = Visibility.Visible;
        }

        private void HideDropHint()
        {
            if (_dropHint != null) _dropHint.Visibility = Visibility.Collapsed;
        }

        /// <summary>把落点格子画成虚线预览框；空格子则从任一按钮外推。</summary>
        private void ShowDropHintAtCell(int[] cell)
        {
            if (cell == null || !_layoutMode) { HideDropHint(); return; }
            for (int i = 0; i < _curOrder.Count; i++)
            {
                int idx = _curOrder[i];
                int[] c;
                if (!_curHitCells.TryGetValue(idx, out c)) continue;
                if (c[0] != cell[0] || c[1] != cell[1]) continue;
                Rect r;
                if (_btnRects.TryGetValue(idx, out r)) { ShowDropHint(r); return; }
            }
            if (_curOrder.Count == 0) { HideDropHint(); return; }
            int a = _curOrder[0];
            Rect ar; int[] ac;
            if (!_btnRects.TryGetValue(a, out ar) || !_curHitCells.TryGetValue(a, out ac)) { HideDropHint(); return; }
            double x = ar.X + (cell[1] - ac[1]) * (_gridBw + _gridGap);
            double y = ar.Y + (cell[0] - ac[0]) * (_gridBh + _gridRowGap);
            ShowDropHint(new Rect(x, y, _gridBw, _gridBh));
        }

        private void ShowDropHintAtRect(int index)
        {
            if (index < 0 || !_layoutMode) { HideDropHint(); return; }
            Rect r;
            if (_btnRects.TryGetValue(index, out r)) ShowDropHint(r);
            else HideDropHint();
        }

        // ── 排序落库（插入顺延，非互换）─────────────────────────────────────
        private void ReorderGrid(int src, int[] cell)
        {
            List<int> members = new List<int>(_curOrder);
            int srcPos = members.IndexOf(src);
            if (srcPos < 0) return;
            int idx;
            if (_curAbsolute)
            {
                idx = 0;
                for (int i = 0; i < members.Count; i++)
                {
                    int[] c;
                    if (!_curCells.TryGetValue(members[i], out c)) continue;
                    if (c[0] < cell[0] || (c[0] == cell[0] && c[1] < cell[1])) idx++;
                }
            }
            else
            {
                idx = cell[0] * _curCols + cell[1];
            }
            if (idx < 0) idx = 0;
            if (idx > members.Count) idx = members.Count;
            members.RemoveAt(srcPos);
            if (idx > members.Count) idx = members.Count;
            members.Insert(idx, src);

            List<int[]> slots = new List<int[]>();
            for (int i = 0; i < members.Count; i++)
            {
                int[] c;
                if (_curCells.TryGetValue(members[i], out c)) slots.Add(c);
            }
            slots.Sort(delegate(int[] a, int[] b)
            {
                if (a[0] != b[0]) return a[0].CompareTo(b[0]);
                return a[1].CompareTo(b[1]);
            });

            string label = src >= 0 && src < _cfg.Buttons.Count ? _cfg.Buttons[src].Display : ("#" + src);
            List<int> done = new List<int>();
            List<long[]> newCells = new List<long[]>();
            for (int i = 0; i < members.Count && i < slots.Count; i++)
            {
                done.Add(members[i]);
                newCells.Add(new long[] { slots[i][0], slots[i][1] });
            }
            if (done.Count == 0) return;
            if (ConfigWriter.SetButtonPositions(_cfg, done, newCells))
            {
                ReloadConfig();
                LayoutButtons();
                AppendLog("布局排序：已把「" + label + "」移到第 " + (idx + 1) + " 位（其余按钮顺延）", "green");
            }
            else AppendLog("保存按钮位置失败：无法写入配置文件", "red");
        }

        private void ReorderList(int src, int dst)
        {
            if (src == dst || src < 0 || dst < 0) return;
            string label = src < _cfg.Buttons.Count ? _cfg.Buttons[src].Display : ("#" + src);
            if (ConfigWriter.MoveButton(_cfg, src, dst))
            {
                ReloadConfig();
                LayoutButtons();
                AppendLog("列表排序：已把「" + label + "」移到第 " + (dst + 1) + " 位（其余按钮顺延）", "green");
            }
            else AppendLog("保存按钮顺序失败：无法写入配置文件", "red");
        }

        // ── 按钮右键菜单（编辑 / 更换图标 / 恢复图标 / 打开文件位置 / 删除）──
        private void AttachButtonMenu(FrameworkElement el, int idx)
        {
            el.MouseRightButtonUp += delegate(object s, MouseButtonEventArgs e)
            {
                // 已多选、且右键的正是选中项 → 批量菜单；否则保持单选默认菜单。
                if (_sel.Count > 1 && _sel.Contains(idx)) ShowMultiMenu();
                else ShowButtonMenu(idx);
                e.Handled = true;
            };
        }

        // ── 多选状态 ────────────────────────────────────────────────────────
        private void ToggleSel(int idx)
        {
            if (_sel.Contains(idx)) _sel.Remove(idx);
            else _sel.Add(idx);
        }

        /// <summary>清空多选并（在需要时）重绘按钮，把选中高亮擦掉。</summary>
        private void ClearSel()
        {
            if (_sel.Count == 0) return;
            _sel.Clear();
            LayoutButtons();
        }

        private List<int> SelectedIndexes()
        {
            List<int> r = new List<int>(_sel);
            r.Sort();
            return r;
        }

        /// <summary>
        /// 按钮左键：按住 Ctrl 是切换选中；否则正常启动（若之前有多选，先清掉再启动）。
        /// </summary>
        private void OnButtonLeft(CustomButton b, int idx)
        {
            if ((Keyboard.Modifiers & ModifierKeys.Control) != 0)
            {
                ToggleSel(idx);
                LayoutButtons();
                AppendLog((_sel.Contains(idx) ? "已选中：" : "取消选中：") + b.Display, "blue");
                return;
            }
            if (_sel.Count > 0) { _sel.Clear(); LayoutButtons(); return; }
            LaunchButton(b);
        }

        private static ContextMenu NewMenu()
        {
            ContextMenu menu = new ContextMenu();
            menu.Background = Brushes.White;
            menu.Foreground = Brush("#334155");
            menu.BorderBrush = Brush("#e2e8f0");
            menu.BorderThickness = new Thickness(1);
            menu.Padding = new Thickness(4);
            menu.FontSize = 12;
            return menu;
        }

        private void ShowButtonMenu(int idx)
        {
            if (idx < 0 || idx >= _cfg.Buttons.Count) return;
            CustomButton b = _cfg.Buttons[idx];
            ContextMenu menu = NewMenu();

            MenuItem edit = MenuItem0("编辑按钮…");
            edit.Click += delegate { EditButtonFlow(idx); };
            menu.Items.Add(edit);
            menu.Items.Add(new Separator());

            MenuItem ic = MenuItem0("更换图标…");
            ic.ToolTip = "可选图片（png / ico / jpg / bmp…）直接当图标，也可选 exe / dll 取它自带的图标";
            ic.Click += delegate { PickIconFlow(idx); };
            menu.Items.Add(ic);

            MenuItem ric = MenuItem0("恢复图标");
            ric.ToolTip = string.IsNullOrEmpty(b.Icon)
                ? "重新解析目标当前的图标 —— 目标程序图标改过后点这个刷新"
                : "清除自定义图标，恢复为系统关联图标";
            ric.Click += delegate { ResetIconFlow(idx); };
            menu.Items.Add(ric);

            bool localOk = !string.IsNullOrEmpty(LocalExistingPath(b.Path));
            MenuItem loc = MenuItem0("打开文件位置");
            loc.IsEnabled = localOk;
            if (!localOk) loc.ToolTip = "当前目标不是已存在的本地文件";
            loc.Click += delegate { OpenFileLocationFlow(idx); };
            menu.Items.Add(loc);

            menu.Items.Add(new Separator());
            MenuItem del = MenuItem0("删除此按钮");
            del.Click += delegate { RemoveButtonFlow(idx); };
            menu.Items.Add(del);

            menu.PlacementTarget = this;
            menu.Placement = System.Windows.Controls.Primitives.PlacementMode.MousePoint;
            menu.IsOpen = true;
        }

        // ── 多选批量菜单 ────────────────────────────────────────────────────
        private void ShowMultiMenu()
        {
            List<int> idxs = SelectedIndexes();
            if (idxs.Count == 0) return;
            ContextMenu menu = NewMenu();

            MenuItem open = MenuItem0("打开");
            open.Click += delegate { OpenSelectedFlow(idxs); };
            menu.Items.Add(open);

            MenuItem loc = MenuItem0("打开文件位置");
            bool anyLocal = false;
            for (int i = 0; i < idxs.Count; i++)
                if (!string.IsNullOrEmpty(LocalExistingPath(_cfg.Buttons[idxs[i]].Path))) { anyLocal = true; break; }
            loc.IsEnabled = anyLocal;
            if (!anyLocal) loc.ToolTip = "选中的按钮目标都不是已存在的本地文件 / 文件夹";
            loc.Click += delegate { OpenLocationSelectedFlow(idxs); };
            menu.Items.Add(loc);

            menu.Items.Add(new Separator());
            MenuItem cat = MenuItem0("更改分类…");
            cat.Click += delegate { ChangeCategorySelectedFlow(idxs); };
            menu.Items.Add(cat);

            MenuItem ric = MenuItem0("恢复图标");
            ric.ToolTip = "把选中按钮的自定义图标清掉，恢复为系统关联图标";
            ric.Click += delegate { ResetIconSelectedFlow(idxs); };
            menu.Items.Add(ric);

            menu.Items.Add(new Separator());
            MenuItem del = MenuItem0("删除按钮");
            del.Click += delegate { RemoveSelectedFlow(idxs); };
            menu.Items.Add(del);

            menu.PlacementTarget = this;
            menu.Placement = System.Windows.Controls.Primitives.PlacementMode.MousePoint;
            menu.IsOpen = true;
        }

        /// <summary>批量操作收尾：清空多选 + 重载配置 + 重建分类栏 + 重排按钮。</summary>
        private void AfterBatch(bool rebuildTabs)
        {
            _sel.Clear();
            ReloadConfig();
            if (rebuildTabs) RebuildTabs();
            LayoutButtons();
        }

        private void OpenSelectedFlow(List<int> idxs)
        {
            // ★ 批量启动同样丢到后台线程（见 LaunchInBackground），别在界面线程上等 ShellExecute
            List<CustomButton> list = new List<CustomButton>();
            for (int i = 0; i < idxs.Count; i++)
            {
                int idx = idxs[i];
                if (idx < 0 || idx >= _cfg.Buttons.Count) continue;
                list.Add(_cfg.Buttons[idx]);
            }
            LaunchInBackground(list, true);
        }

        private void OpenLocationSelectedFlow(List<int> idxs)
        {
            int n = 0;
            for (int i = 0; i < idxs.Count; i++)
            {
                int idx = idxs[i];
                if (idx < 0 || idx >= _cfg.Buttons.Count) continue;
                string local = LocalExistingPath(_cfg.Buttons[idx].Path);
                if (string.IsNullOrEmpty(local)) continue;
                try
                {
                    System.Diagnostics.Process.Start("explorer.exe", "/select,\"" + local + "\"");
                    AppendLog("已打开文件位置：" + local, "blue");
                    n++;
                }
                catch (Exception ex) { AppendLog("打开文件位置失败：" + ex.Message, "red"); }
            }
            if (n == 0) AppendLog("选中的按钮没有可定位的本地文件 / 文件夹", "yellow");
            ClearSel();
        }

        private void ChangeCategorySelectedFlow(List<int> idxs)
        {
            List<string> cats = _cfg.SortedCategories();
            if (cats.Count == 0) cats.Add(Config.DefaultCustomCategory);
            string cur = _cfg.Buttons[idxs[0]].Category;
            string picked = Prompt.Pick(this, "更改分类",
                "把选中的 " + idxs.Count + " 个按钮改到哪个分类？", cats,
                string.IsNullOrEmpty(cur) ? cats[0] : cur);
            if (picked == null) return;
            picked = picked.Trim();
            if (picked.Length == 0) return;
            if (ConfigWriter.SetButtonsCategory(_cfg, idxs, picked))
            {
                AfterBatch(true);
                AppendLog("已把 " + idxs.Count + " 个按钮改到分类「" + picked + "」", "green");
            }
            else AppendLog("更改分类失败：无法写入配置文件", "red");
        }

        private void ResetIconSelectedFlow(List<int> idxs)
        {
            if (ConfigWriter.ResetButtonsIcon(_cfg, idxs))
            {
                IconCache.Clear();
                AfterBatch(false);
                AppendLog("已恢复 " + idxs.Count + " 个按钮的默认图标（系统关联）", "green");
            }
            else AppendLog("恢复图标失败：无法写入配置文件", "red");
        }

        private void RemoveSelectedFlow(List<int> idxs)
        {
            string msg = "确定删除选中的 " + idxs.Count + " 个按钮？\n\n"
                       + "（删除后可用「添加按钮」重新加回来，配置文件会先自动备份）";
            if (MessageBox.Show(this, msg, "删除按钮", MessageBoxButton.YesNo, MessageBoxImage.Question)
                != MessageBoxResult.Yes) return;

            // 先把要删的路径记下来：删完索引就错位了，缓存清理要用原来的路径
            List<string> paths = new List<string>();
            for (int i = 0; i < idxs.Count; i++)
                if (idxs[i] >= 0 && idxs[i] < _cfg.Buttons.Count) paths.Add(_cfg.Buttons[idxs[i]].Path);

            if (ConfigWriter.RemoveButtons(_cfg, idxs))
            {
                int cleared = 0;
                for (int i = 0; i < paths.Count; i++) cleared += IconCache.DropCached(paths[i]);
                AfterBatch(true);
                AppendLog("已删除 " + idxs.Count + " 个按钮"
                    + (cleared > 0 ? "，并清掉 " + cleared + " 个图标缓存" : ""), "yellow");
            }
            else AppendLog("删除按钮失败：无法写入配置文件", "red");
        }

        /// <summary>
        /// 本地已存在的文件 / 文件夹 → 规范化路径；网址 / 外壳虚拟项 / 不存在 → null。
        /// ★ 对齐 Python 版 _local_existing_path，原实现有两个坑（用户报「打开文件位置使用不了」）：
        ///   · **网络共享（UNC）不能做本地预检**：File.Exists 在不可达共享上会卡十几秒，
        ///     而右键菜单是**构建时**就要判启用/置灰的 → 会把菜单弹出整个卡住。
        ///     直接放行、交给 explorer 去试（错不了）；
        ///   · **文件夹也要算**：以前只认 File.Exists，文件夹按钮的「打开文件位置」一直是灰的；
        ///     explorer /select, 对文件夹同样有效。
        /// </summary>
        private static string LocalExistingPath(string path)
        {
            string s = (path ?? "").Trim();
            if (s.Length == 0) return null;
            if (Launch.IsUrl(s) || Launch.IsShellItem(s)) return null;
            if (Launch.IsNetPath(s)) return s;          // UNC：不预检，交给 explorer
            if (Launch.IsBareName(s))
            {
                // 纯文件名（notepad.exe）→ 按 PATH 找真实文件，"打开文件位置" 才可用
                return Launch.ResolveOnPath(s);
            }
            try
            {
                if (System.IO.File.Exists(s) || System.IO.Directory.Exists(s))
                    return System.IO.Path.GetFullPath(s);
            }
            catch { }
            return null;
        }

        private void EditButtonFlow(int idx)
        {
            if (idx < 0 || idx >= _cfg.Buttons.Count) return;
            CustomButton b = _cfg.Buttons[idx];
            AddButtonDialog dlg = new AddButtonDialog(this, _cfg, CategoryOf(b), b);
            if (dlg.ShowDialog() != true) return;
            CustomButton r = dlg.Result;
            if (ConfigWriter.UpdateButton(_cfg, idx, r))
            {
                ReloadConfig();
                RebuildTabs();
                LayoutButtons();
                AppendLog("已更新按钮「" + r.Text + "」→ " + r.Path
                          + "（打开方式：" + (string.IsNullOrEmpty(r.Opener) ? "系统默认" : r.Opener) + "）", "green");
            }
            else AppendLog("更新按钮失败：无法写入配置文件", "red");
        }

        private void PickIconFlow(int idx)
        {
            if (idx < 0 || idx >= _cfg.Buttons.Count) return;
            Microsoft.Win32.OpenFileDialog dlg = new Microsoft.Win32.OpenFileDialog();
            dlg.Title = "选择按钮图标（图片 / ico / exe 都行；取消 = 不改动）";
            dlg.Filter = "图片 / 图标文件 (*.png;*.ico;*.jpg;*.jpeg;*.bmp;*.gif;*.webp)"
                       + "|*.png;*.ico;*.jpg;*.jpeg;*.bmp;*.gif;*.webp"
                       + "|可执行程序 / 图标库 (*.exe;*.dll;*.ico)|*.exe;*.dll;*.ico"
                       + "|所有文件 (*.*)|*.*";
            if (dlg.ShowDialog(this) != true) return;
            string path = dlg.FileName;
            if (string.IsNullOrEmpty(path) || !System.IO.File.Exists(path))
            {
                AppendLog("图标源不可用：" + path, "yellow");
                return;
            }
            if (ConfigWriter.SetButtonIcon(_cfg, idx, path))
            {
                IconCache.Clear();
                ReloadConfig();
                LayoutButtons();
                AppendLog("已为该按钮指定图标源：" + path, "green");
            }
            else AppendLog("保存图标源失败：无法写入配置文件", "red");
        }

        private void ResetIconFlow(int idx)
        {
            if (idx < 0 || idx >= _cfg.Buttons.Count) return;
            bool had = !string.IsNullOrEmpty(_cfg.Buttons[idx].Icon);
            if (ConfigWriter.SetButtonIcon(_cfg, idx, ""))
            {
                IconCache.Clear();
                ReloadConfig();
                LayoutButtons();
                AppendLog(had ? "已恢复该按钮的默认图标（系统关联）"
                              : "已按当前目标重新解析图标（程序图标改过后点这个刷新）", "green");
            }
            else AppendLog("恢复图标失败：无法写入配置文件", "red");
        }

        private void OpenFileLocationFlow(int idx)
        {
            if (idx < 0 || idx >= _cfg.Buttons.Count) return;
            string local = LocalExistingPath(_cfg.Buttons[idx].Path);
            if (string.IsNullOrEmpty(local))
            {
                AppendLog("当前按钮的目标是网址 / 不存在的路径，无法打开位置", "yellow");
                return;
            }
            try
            {
                // ★ 路径必须加引号：UNC / 含空格的路径不加引号会被 explorer 截断，
                //   表现为「点了没反应」或打开了错误的位置。
                System.Diagnostics.Process.Start("explorer.exe", "/select,\"" + local + "\"");
                AppendLog("已打开文件位置：" + local, "blue");
            }
            catch (Exception ex) { AppendLog("打开文件位置失败：" + ex.Message, "red"); }
        }

        private void RemoveButtonFlow(int idx)
        {
            if (idx < 0 || idx >= _cfg.Buttons.Count) return;
            CustomButton b = _cfg.Buttons[idx];
            string msg = "确定删除自定义按钮「" + b.Text + "」？\n\n目标程序：" + b.Path;
            if (MessageBox.Show(this, msg, "删除按钮", MessageBoxButton.YesNo, MessageBoxImage.Question)
                != MessageBoxResult.Yes) return;
            if (ConfigWriter.RemoveButton(_cfg, idx))
            {
                // 用户要求：删掉链接这类按钮时，把它在 icon_cache 里的图标缓存一并删除
                int cleared = IconCache.DropCached(b.Path);
                ReloadConfig();
                RebuildTabs();
                LayoutButtons();
                AppendLog("已删除按钮「" + b.Text + "」"
                    + (cleared > 0 ? "，并清掉它的 " + cleared + " 个图标缓存" : ""), "yellow");
            }
            else AppendLog("删除按钮失败：无法写入配置文件", "red");
        }

        // ── 分类：右键菜单（重命名 / 新增 / 布局方式 / 删除）────────────────
        private List<string> GatherCategories()
        {
            return _cfg.SortedCategories();
        }

        private static MenuItem MenuItem0(string header)
        {
            MenuItem m = new MenuItem();
            m.Header = header;
            m.Foreground = Brush("#334155");
            m.Background = Brushes.Transparent;
            return m;
        }

        private void ShowCategoryMenu(string name)
        {
            bool isAll = name == Config.CategoryAll;
            ContextMenu menu = NewMenu();

            if (!isAll)
            {
                MenuItem ren = MenuItem0("重命名分类…");
                ren.Click += delegate { RenameCategoryFlow(name); };
                menu.Items.Add(ren);
                MenuItem add = MenuItem0("新增分类…");
                add.Click += delegate { AddCategoryFlow(); };
                menu.Items.Add(add);
            }

            MenuItem sub = MenuItem0("布局方式");
            CatLayout cur = _cfg.LayoutOf(name);
            string curMode = (cur != null && !string.IsNullOrEmpty(cur.Mode)) ? cur.Mode : "grid";
            MenuItem g = MenuItem0("图标网格");
            g.IsCheckable = true; g.IsChecked = curMode != "list";
            g.Click += delegate { SetCategoryLayout(name, "grid"); };
            MenuItem l = MenuItem0("列表（多列并排）");
            l.IsCheckable = true; l.IsChecked = curMode == "list";
            l.Click += delegate { SetCategoryLayout(name, "list"); };
            sub.Items.Add(g); sub.Items.Add(l);
            menu.Items.Add(sub);

            if (!isAll)
            {
                menu.Items.Add(new Separator());
                MenuItem del = MenuItem0("删除此分类");
                del.Click += delegate { DeleteCategoryFlow(name); };
                menu.Items.Add(del);
            }

            menu.PlacementTarget = this;
            menu.Placement = System.Windows.Controls.Primitives.PlacementMode.MousePoint;
            menu.IsOpen = true;
        }

        /// <summary>当前所有分类的布局（含「全部」与仅有布局小节没有按钮的分类）。</summary>
        private List<CatLayout> CurrentLayoutsList()
        {
            List<string> names = new List<string>();
            names.Add(Config.CategoryAll);
            List<string> cats = GatherCategories();
            for (int i = 0; i < cats.Count; i++)
                if (cats[i] != Config.CategoryAll && !names.Contains(cats[i])) names.Add(cats[i]);
            foreach (KeyValuePair<string, CatLayout> kv in _cfg.Layouts)
                if (!names.Contains(kv.Key)) names.Add(kv.Key);

            List<CatLayout> list = new List<CatLayout>();
            for (int i = 0; i < names.Count; i++)
            {
                CatLayout src = _cfg.LayoutOf(names[i]);
                CatLayout c = new CatLayout();
                c.Name = names[i];
                c.Mode = (src != null && !string.IsNullOrEmpty(src.Mode)) ? src.Mode : "grid";
                c.Cols = (src != null && src.Cols > 0) ? src.Cols : _cfg.App.GridCols;
                c.Hidden = (src != null && src.Hidden);
                list.Add(c);
            }
            return list;
        }

        private void RenameCategoryFlow(string oldName)
        {
            string newName = PromptDialog.Show(this, "重命名分类", "新名称：", oldName);
            if (newName == null) return;
            newName = newName.Trim();
            if (newName.Length == 0 || newName == oldName) return;
            if (newName == Config.CategoryAll || GatherCategories().Contains(newName))
            {
                AppendLog("分类「" + newName + "」已存在，未改名", "yellow");
                return;
            }
            if (ConfigWriter.RenameCategory(_cfg, oldName, newName))
            {
                string was = _active;
                ReloadConfig();
                if (was == oldName) _active = newName;
                RebuildTabs();
                LayoutButtons();
                AppendLog("分类「" + oldName + "」已重命名为「" + newName + "」", "green");
            }
            else AppendLog("重命名分类失败：无法写入配置文件", "red");
        }

        private void AddCategoryFlow()
        {
            string newName = PromptDialog.Show(this, "新增分类", "分类名称：", "");
            if (newName == null) return;
            newName = newName.Trim();
            if (newName.Length == 0) return;
            if (newName == Config.CategoryAll || GatherCategories().Contains(newName))
            {
                AppendLog("分类「" + newName + "」已存在", "yellow");
                return;
            }
            List<string> extra = new List<string>(_cfg.ExtraCategories);
            extra.Add(newName);
            ConfigWriter.SaveExtraCategories(_cfg, extra);
            List<string> order = new List<string>(_cfg.CategoryOrder);
            if (order.Count > 0)
            {
                order.Add(newName);
                ConfigWriter.SaveCategoryOrder(_cfg, order);
            }
            ReloadConfig();
            RebuildTabs();
            AppendLog("已新增分类「" + newName + "」（可在里面添加按钮）", "green");
        }

        private void DeleteCategoryFlow(string name)
        {
            if (name == Config.CategoryAll)
            {
                AppendLog("「全部」是固定分类，不可删除", "yellow");
                return;
            }
            List<string> cats = GatherCategories();
            List<string> left = new List<string>();
            for (int i = 0; i < cats.Count; i++) if (cats[i] != name) left.Add(cats[i]);
            string fallback = left.Count > 0 ? left[0] : Config.DefaultCustomCategory;

            int n = 0;
            for (int i = 0; i < _cfg.Buttons.Count; i++)
                if (CategoryOf(_cfg.Buttons[i]) == name) n++;

            string msg = "确定删除分类「" + name + "」？";
            if (n > 0)
                msg += "\n\n该分类下的 " + n + " 个按钮不会被删除，它们会转到分类「" + fallback + "」。";
            if (MessageBox.Show(this, msg, "删除分类", MessageBoxButton.YesNo, MessageBoxImage.Question)
                != MessageBoxResult.Yes) return;

            if (ConfigWriter.RemoveCategory(_cfg, name, fallback))
            {
                ReloadConfig();
                if (_active == name) _active = Config.CategoryAll;
                RebuildTabs();
                LayoutButtons();
                AppendLog("已删除分类「" + name + "」", "yellow");
            }
            else AppendLog("删除分类失败：无法写入配置文件", "red");
        }

        private void SetCategoryLayout(string name, string mode)
        {
            string m = string.Equals(mode, "list", StringComparison.OrdinalIgnoreCase) ? "list" : "grid";
            List<CatLayout> list = CurrentLayoutsList();
            CatLayout cur = null;
            for (int i = 0; i < list.Count; i++) if (list[i].Name == name) { cur = list[i]; break; }
            int curCols = cur != null ? cur.Cols : 0;
            string curMode = cur != null ? cur.Mode : "grid";
            int cols;
            if (m == curMode && curCols > 0) cols = curCols;      // 布局没变 → 保留列数
            else if (m == "list") cols = 1;                        // 网格 → 列表：经典单列
            else if (curCols > 0) cols = curCols;                  // 列表 → 网格：沿用列数
            else cols = _cfg.App.GridCols;
            if (cols < 1) cols = 1;
            if (cols > 16) cols = 16;
            if (cur == null)
            {
                cur = new CatLayout();
                cur.Name = name;
                list.Add(cur);
            }
            cur.Mode = m;
            cur.Cols = cols;

            if (ConfigWriter.SaveCategoryLayouts(_cfg, list))
            {
                ReloadConfig();
                RebuildTabs();
                LayoutButtons();
                AppendLog("分类「" + name + "」布局：" + (m == "list" ? "列表" : "图标网格") + "（" + cols + " 列）", "green");
            }
            else AppendLog("设置分类布局失败：无法写入配置文件", "red");
        }

        // ── 分类标签拖动排序 ────────────────────────────────────────────────
        private void DropTabAt(string srcName, Point pInTabBar)
        {
            string target = null;
            for (int i = 0; i < _tabBar.Children.Count; i++)
            {
                Border b = _tabBar.Children[i] as Border;
                if (b == null) continue;
                string n = b.Tag as string;
                if (n == null || n == Config.CategoryAll || n == srcName) continue;
                Point pos = b.TransformToAncestor(_tabBar).Transform(new Point(0, 0));
                Rect r = new Rect(pos.X, pos.Y, b.ActualWidth, b.ActualHeight);
                if (r.Contains(pInTabBar)) { target = n; break; }
            }
            if (target == null) return;
            List<string> order = GatherCategories();
            if (!order.Contains(srcName) || !order.Contains(target)) return;
            order.Remove(srcName);
            order.Insert(order.IndexOf(target), srcName);
            if (ConfigWriter.SaveCategoryOrder(_cfg, order))
            {
                ReloadConfig();
                RebuildTabs();
                AppendLog("分类顺序已调整：「" + srcName + "」移到「" + target + "」之前", "blue");
            }
        }

        private Border BuildLogBox()
        {
            Border b = new Border();
            b.Background = Rgba(0xD9, 0xFF, 0xFF, 0xFF);
            b.BorderBrush = Brush(COL_TAB_BORDER);
            b.BorderThickness = new Thickness(1);
            b.CornerRadius = new CornerRadius(12);
            b.Padding = new Thickness(8);
            b.Height = 160;
            b.Visibility = Visibility.Collapsed;

            _logDoc = new FlowDocument();
            _logDoc.PagePadding = new Thickness(0);
            _logDoc.FontFamily = new FontFamily("Consolas, Microsoft YaHei UI");

            _logText = new RichTextBox();
            _logText.IsReadOnly = true;
            _logText.Background = Brushes.Transparent;
            _logText.BorderThickness = new Thickness(0);
            _logText.Foreground = Brush(COL_LIST_TITLE);
            _logText.FontFamily = new FontFamily("Consolas, Microsoft YaHei UI");
            _logText.FontSize = 12;
            _logText.VerticalScrollBarVisibility = ScrollBarVisibility.Auto;
            _logText.HorizontalScrollBarVisibility = ScrollBarVisibility.Auto;
            _logText.Document = _logDoc;
            _logText.IsDocumentEnabled = true;
            _logText.ContextMenu = BuildLogMenu();
            b.Child = _logText;
            return b;
        }

        /// <summary>日志框右键菜单：复制 / 全选 / 清空（白底深字，对齐 Python 版）。</summary>
        private ContextMenu BuildLogMenu()
        {
            ContextMenu menu = NewMenu();
            MenuItem copy = MenuItem0("复制");
            copy.Click += delegate { _logText.Copy(); };
            menu.Items.Add(copy);

            MenuItem sel = MenuItem0("全选");
            sel.Click += delegate { _logText.SelectAll(); };
            menu.Items.Add(sel);

            menu.Items.Add(new Separator());
            MenuItem clr = MenuItem0("清空");
            clr.Click += delegate { ClearLog(); };
            menu.Items.Add(clr);
            return menu;
        }

        private void ClearLog()
        {
            if (_logDoc == null) return;
            _logDoc.Blocks.Clear();
        }

        private void ToggleLog()
        {
            ApplyLogVisible(!_logOpen);
            ConfigWriter.SaveGeneral(_cfg, _logOpen, null);   // 对齐 Python _toggle_log：记住开合状态
        }

        /// <summary>只切换显示，不写配置（启动时按配置恢复用）。</summary>
        private void ApplyLogVisible(bool open)
        {
            _logOpen = open;
            _logBox.Visibility = open ? Visibility.Visible : Visibility.Collapsed;
            _logToggleText.Text = open ? "▼ 操作日志" : "▶ 操作日志";
            if (_bClearLog != null)
                _bClearLog.Visibility = open ? Visibility.Visible : Visibility.Collapsed;
        }

        private static Brush LogColor(string color)
        {
            switch (color)
            {
                case "green": return Brush("#059669");
                case "blue": return Brush("#2563eb");
                case "yellow": return Brush("#d97706");
                case "red": return Brush("#dc2626");
                default: return Brush("#1e293b");
            }
        }

        private void AppendLog(string msg)
        {
            AppendLog(msg, "black");
        }

        private void AppendLog(string msg, string color)
        {
            if (_logDoc == null) return;
            Paragraph p = new Paragraph(new Run(msg));
            p.Margin = new Thickness(0);
            p.Foreground = LogColor(color);
            _logDoc.Blocks.Add(p);
            // 最多保留 1000 行（对齐 Python 的 setMaximumBlockCount(1000)）
            while (_logDoc.Blocks.Count > 1000)
                _logDoc.Blocks.Remove(_logDoc.Blocks.FirstBlock);
            _logText.ScrollToEnd();
        }

        private void LaunchButton(CustomButton b)
        {
            // ★ 改到后台线程启动（见 LaunchInBackground 的说明）：
            //   从前这里是 `bool ok = Launch.Run(b);` 同步跑在界面线程上，打开文件夹 ——
            //   尤其是共享盘 UNC 路径 —— 会让界面线程卡住，面板收不掉也画不动，
            //   再叠上「延迟抢前台」的补抢就会留下纯黑窗面。
            List<CustomButton> one = new List<CustomButton>();
            one.Add(b);
            LaunchInBackground(one, false);
        }

        /// <summary>
        /// 在**后台线程**里启动按钮目标，跑完回界面线程记日志、成功则让面板让开。
        /// ★ 为什么不能像从前那样在界面线程上同步 Launch.Run：
        ///   打开文件夹（尤其 <c>\\server\share\...</c> 这种共享盘）走的是 ShellExecute，
        ///   要让资源管理器去解析路径，界面线程会被卡住（本机实测可达数秒）——这段时间里
        ///   面板既收不掉也重画不了，再叠上「延迟抢前台」那条路（见 ForceForeground 的说明）
        ///   就会在屏幕上留下一整块纯黑窗面（用户报的「点击（局域网的）文件夹也变黑了」）。
        ///   现在界面线程只负责收发消息与收面板，启动与日志都交给后台，界面全程可响应。
        /// ▲ 用独立 STA 线程而不是线程池：ShellExecute（含 UAC 的 runas 提权）是 Shell API，
        ///   跑在 STA 线程上才是常规做法，线程池线程是 MTA。
        /// ★ 失败时保持面板可见（与从前一致），好让用户看到红色失败提示。
        /// </summary>
        private void LaunchInBackground(List<CustomButton> list, bool batch)
        {
            if (list == null || list.Count == 0) return;
            // ★ 启动期间不再补抢前台：目标程序 / 打开的文件夹会抢走前台，这是用户想要的；
            //   若还按「前台抖动期」补抢，不但会把刚打开的文件夹的焦点抢回来，
            //   还会把 ForceForeground 延迟重投一次（那正是黑屏那一环，见 ForceForeground）。
            _ballRefg = 0;
            System.Threading.Thread t = new System.Threading.Thread(delegate()
            {
                int okCount = 0;
                for (int i = 0; i < list.Count; i++)
                {
                    CustomButton b = list[i];
                    bool r = Launch.Run(b);
                    if (r) okCount++;
                    // 变量在循环体内声明 ⇒ 每轮都是新的捕获（C# 5 的闭包语义）
                    string msg = LaunchLog(r, b);
                    string col = r ? "green" : "red";
                    BeginInvokeSafe(delegate { AppendLog(msg, col); });
                }
                if (okCount <= 0) return;
                BeginInvokeSafe(delegate
                {
                    if (batch) ClearSel();
                    PopupHide();       // 球模式下内部转 BallHidePanel，见 PopupHide
                });
            });
            t.IsBackground = true;
            try { t.SetApartmentState(System.Threading.ApartmentState.STA); } catch { }
            t.Start();
        }

        /// <summary>从后台线程回界面线程执行（窗口已关 / Dispatcher 已停时静默忽略）。</summary>
        private void BeginInvokeSafe(Action act)
        {
            try { Dispatcher.BeginInvoke(DispatcherPriority.Normal, act); } catch { }
        }

        /// <summary>启动日志：失败时把原因带上（如 UAC 被取消、PATH 里找不到程序）。</summary>
        private static string LaunchLog(bool ok, CustomButton b)
        {
            string s = (ok ? "已启动" : "启动失败") + "：" + b.Display + "  (" + b.Path + ")";
            string why = Launch.LastError;
            if (!ok && !string.IsNullOrEmpty(why)) s += "  —— " + why;
            return s;
        }

        // ── 按钮区布局 ──────────────────────────────────────────────────────
        private void LayoutButtons()
        {
            if (_host == null) return;
            _lastHostWidth = _host.ActualWidth;
            _host.Children.Clear();
            _dropHint = null;
            _btnRects.Clear();
            _curCells.Clear();
            _curHitCells.Clear();
            _curOrder.Clear();

            double avail = _host.ActualWidth > 1 ? _host.ActualWidth : (_cfg.WindowW - 28);

            if (_searchText != null && _searchText.Length > 0)
            {
                _curMode = "grid";
                _curAbsolute = false;
                RenderSearch(avail);
                EnsureDropHint();
                return;
            }

            string mode = "grid";
            int cols = _cfg.App.GridCols;
            CatLayout lay = _cfg.LayoutOf(_active);
            if (lay != null)
            {
                if (!string.IsNullOrEmpty(lay.Mode)) mode = lay.Mode;
                if (lay.Cols > 0) cols = lay.Cols;
            }
            if (mode == "list" && (lay == null || lay.Cols <= 0)) cols = 1;
            if (cols < 1) cols = 1;
            if (cols > 16) cols = 16;

            _curMode = mode;
            _curAbsolute = _active == Config.CategoryAll;
            _curCols = cols;

            List<CustomButton> all = _cfg.Buttons;
            List<int> mine = OwnersOf(_active, all);

            if (mode == "list") RenderList(avail, all, mine, cols);
            else RenderGrid(avail, all, mine, cols, _active == Config.CategoryAll, null);
            EnsureDropHint();
            EnsureEmptyHint();
        }

        /// <summary>
        /// 当前分类一个按钮都没有时，给一条引导语。
        /// ★ 上线方案 P0-2.1：新人首次打开（或新建了空分类）时界面是全空的，
        ///   只说「工具就绪」等于让人对着白板发呆 —— 直接把下一步写出来。
        /// </summary>
        private void EnsureEmptyHint()
        {
            if (_host == null) return;
            if (_searchText != null && _searchText.Length > 0) return;   // 搜索无结果另有提示
            if (_curOrder.Count > 0) return;
            TextBlock t = new TextBlock();
            t.Text = "还没有按钮 —— 点右上角「管理」→「添加按钮」，\n"
                   + "或直接把文件 / 程序 / 网址拖进这个窗口（复制后按 Ctrl+V 也行）。";
            t.FontSize = 12;
            t.Foreground = Brush(COL_LIST_SUB);
            t.TextAlignment = TextAlignment.Center;
            t.Margin = new Thickness(10, 26, 10, 0);
            t.IsHitTestVisible = false;
            _host.Children.Add(t);
        }

        private List<int> OwnersOf(string cat, List<CustomButton> all)
        {
            List<int> r = new List<int>();
            for (int i = 0; i < all.Count; i++)
            {
                if (cat == Config.CategoryAll) { r.Add(i); continue; }
                if (CategoryOf(all[i]) == cat) r.Add(i);
            }
            return r;
        }

        private string CategoryOf(CustomButton b)
        {
            return string.IsNullOrEmpty(b.Category) ? Config.DefaultCustomCategory : b.Category;
        }

        // 网格：图标在上 / 文字在下，按钮宽按可用宽度均布（复刻 grid_fill）
        private void RenderGrid(double avail, List<CustomButton> all, List<int> mine, int ncols, bool absolute, string headerText)
        {
            double bw = _cfg.App.BtnW > 10 ? _cfg.App.BtnW : 100;
            double bh = Math.Max(_cfg.App.BtnH, _cfg.App.IconSize + 26);
            double gap = 0;
            if (ncols > 1)
            {
                double raw = Math.Floor((avail - 4.0 * (ncols - 1)) / ncols);
                bw = Math.Min(bw, Math.Max(20, raw));
                gap = Math.Max(0, Math.Floor((avail - ncols * bw) / (ncols - 1)));
            }
            else bw = Math.Max(20, bw);

            Dictionary<int, int[]> cells = ComputeCells(all, ncols);
            List<int> ordered = new List<int>(mine);
            ordered.Sort(delegate(int a, int b)
            {
                int[] ka, kb;
                cells.TryGetValue(a, out ka); cells.TryGetValue(b, out kb);
                int ra = ka != null ? ka[0] : 0, ca = ka != null ? ka[1] : 0;
                int rb = kb != null ? kb[0] : 0, cb = kb != null ? kb[1] : 0;
                if (ra != rb) return ra.CompareTo(rb);
                return ca.CompareTo(cb);
            });

            _gridBw = bw; _gridBh = bh; _gridGap = gap;
            _gridRowGap = _cfg.App.RowGap > 0 ? _cfg.App.RowGap : 1;
            _curCells = cells;
            _curOrder = ordered;
            // ★ 命中 / 落点用的格子要分两套（复刻 Python）：
            //   · Python 的 `cell_at` 在**分类视图**里返回的是「紧凑虚拟格」i/ncols,i%ncols，
            //     而 `move_button` 里 `idx = dst_cell[0]*ncols + dst_cell[1]` 正是拿这个紧凑
            //     序号当插入位次（写回配置用的却是 `_layout_cells` 的**全局格**）。
            //   · 若命中格也用全局格，分类视图里落点算出的 idx 会超出本分类按钮数、被夹到
            //     末尾 → 用户报「第 3 个拖到第 8 个，放置后却成了第 9 位」。
            if (absolute)
            {
                _curHitCells = cells;      // 「全部」视图：紧凑 == 绝对，直接用全局格
            }
            else
            {
                Dictionary<int, int[]> compact = new Dictionary<int, int[]>();
                for (int i = 0; i < ordered.Count; i++)
                    compact[ordered[i]] = new int[] { i / ncols, i % ncols };
                _curHitCells = compact;
            }

            // 编辑布局时尾部多留 2 行空区，方便把按钮拖到末尾
            int extraRows = _layoutMode ? 2 : 0;

            double y = 0;
            if (headerText != null)
            {
                _host.Children.Add(HeaderLabel(headerText, y));
                y += bh + _cfg.App.RowGap;
            }

            if (absolute)
            {
                // 「全部」视图：按格子绝对摆放（保留空洞）
                for (int k = 0; k < ordered.Count; k++)
                {
                    int[] cell;
                    if (!cells.TryGetValue(ordered[k], out cell)) continue;
                    double x = cell[1] * (bw + gap);
                    double yy = cell[0] * (bh + _cfg.App.RowGap);
                    AddGridButton(all[ordered[k]], ordered[k], x, yy, bw, bh);
                }
                int rows = 0;
                HashSet<int> rs = new HashSet<int>();
                foreach (int[] c in cells.Values) rs.Add(c[0]);
                foreach (int r in rs) if (r + 1 > rows) rows = r + 1;
                _host.Height = Math.Max((rows + extraRows) * (bh + _cfg.App.RowGap) - _cfg.App.RowGap, bh);
                return;
            }

            // 分类视图：按 cells 先后顺序，从左上角紧凑重排
            int n = ordered.Count;
            for (int i = 0; i < n; i++)
            {
                int r = i / ncols, c = i % ncols;
                double x = c * (bw + gap);
                double yy = y + r * (bh + _cfg.App.RowGap);
                AddGridButton(all[ordered[i]], ordered[i], x, yy, bw, bh);
            }
            int nrows = (n + ncols - 1) / ncols + extraRows;
            double used = headerText != null ? (bh + _cfg.App.RowGap + Math.Max(nrows, 0) * (bh + _cfg.App.RowGap)) : Math.Max(nrows, 1) * (bh + _cfg.App.RowGap);
            _host.Height = Math.Max(used - _cfg.App.RowGap, bh);
        }

        private void AddGridButton(CustomButton b, int idx, double x, double y, double bw, double bh)
        {
            GridButton gb = MakeGridButton(b, bw, bh, idx);
            _btnRects[idx] = new Rect(x, y, bw, bh);
            AttachGridDrag(gb, idx);
            Place(gb, x, y);
        }

        // 列表：多列并排，每行「图标 + 标题 + 目标路径」
        private void RenderList(double avail, List<CustomButton> all, List<int> mine, int ncols)
        {
            double rowH = Math.Max(34, _cfg.App.BtnH - 8);
            double gap = 4;
            double rowW = rowH > 0 ? Math.Max(120, Math.Floor((avail - gap * (ncols - 1)) / ncols)) : 120;
            for (int i = 0; i < mine.Count; i++)
            {
                int r = i / ncols, c = i % ncols;
                double x = c * (rowW + gap);
                double y = r * (rowH + gap);
                AddListRow(all[mine[i]], mine[i], x, y, rowW, rowH);
            }
            int nrows = (mine.Count + ncols - 1) / ncols;
            _host.Height = Math.Max(nrows * (rowH + gap) - gap, rowH);
        }

        private void AddListRow(CustomButton b, int idx, double x, double y, double w, double h)
        {
            Border row = BuildListRow(b, w, h, idx);
            _btnRects[idx] = new Rect(x, y, w, h);
            _curOrder.Add(idx);
            AttachListDrag(row, idx);
            Place(row, x, y);
        }

        // 搜索结果：按分类分组（标题 + 命中）
        private void RenderSearch(double avail)
        {
            string q = (_searchText ?? "").ToLowerInvariant();
            string mode = "grid";
            int cols = _cfg.App.GridCols;
            CatLayout lay = _cfg.LayoutOf(_active);
            if (lay != null)
            {
                if (!string.IsNullOrEmpty(lay.Mode)) mode = lay.Mode;
                if (lay.Cols > 0) cols = lay.Cols;
            }
            if (mode == "list" && (lay == null || lay.Cols <= 0)) cols = 1;
            if (cols < 1) cols = 1;
            bool listMode = mode == "list";

            double bw = _cfg.App.BtnW > 10 ? _cfg.App.BtnW : 100;
            double bh = Math.Max(_cfg.App.BtnH, _cfg.App.IconSize + 26);
            double ggap = 0;
            if (cols > 1)
            {
                double raw = Math.Floor((avail - 4.0 * (cols - 1)) / cols);
                bw = Math.Min(bw, Math.Max(20, raw));
                ggap = Math.Max(0, Math.Floor((avail - cols * bw) / (cols - 1)));
            }
            double rowH = Math.Max(34, _cfg.App.BtnH - 8);
            double rowW = Math.Max(120, Math.Floor((avail - 4.0 * (cols - 1)) / cols));

            List<CustomButton> all = _cfg.Buttons;
            List<string> cats = _cfg.SortedCategories();
            HashSet<string> known = new HashSet<string>(cats, StringComparer.Ordinal);

            double y = 0;
            const double headH = 24;   // 分组小标题占高（紧跟其下就是按钮行）
            foreach (string cat in cats)
            {
                List<int> hits = new List<int>();
                for (int i = 0; i < all.Count; i++)
                    if (CategoryOf(all[i]) == cat && Match(all[i], q)) hits.Add(i);
                _host.Children.Add(HeaderLabel(cat, y));
                y += headH;
                if (listMode)
                {
                    for (int i = 0; i < hits.Count; i++)
                    {
                        int r = i / cols, c = i % cols;
                        Place(BuildListRow(all[hits[i]], rowW, rowH, hits[i]), c * (rowW + 4), y + r * (rowH + 4));
                    }
                    int nrows = (hits.Count + cols - 1) / cols;
                    y += (nrows > 0 ? nrows * (rowH + 4) : 0);
                }
                else
                {
                    for (int i = 0; i < hits.Count; i++)
                    {
                        int r = i / cols, c = i % cols;
                        Place(MakeGridButton(all[hits[i]], bw, bh, hits[i]), c * (bw + ggap), y + r * (bh + _cfg.App.RowGap));
                    }
                    int nrows = (hits.Count + cols - 1) / cols;
                    if (nrows > 0) y += nrows * (bh + _cfg.App.RowGap);
                }
            }
            // 不在分类栏里的分类（隐藏分类）也补一组
            Dictionary<string, List<int>> rest = new Dictionary<string, List<int>>(StringComparer.Ordinal);
            for (int i = 0; i < all.Count; i++)
            {
                if (known.Contains(CategoryOf(all[i]))) continue;
                if (!Match(all[i], q)) continue;
                List<int> l;
                string c = CategoryOf(all[i]);
                if (!rest.TryGetValue(c, out l)) { l = new List<int>(); rest[c] = l; }
                l.Add(i);
            }
            foreach (KeyValuePair<string, List<int>> kv in rest)
            {
                _host.Children.Add(HeaderLabel(kv.Key, y));
                y += headH;
                for (int i = 0; i < kv.Value.Count; i++)
                {
                    int r = i / cols, c = i % cols;
                    Place(MakeGridButton(all[kv.Value[i]], bw, bh, kv.Value[i]), c * (bw + ggap), y + r * (bh + _cfg.App.RowGap));
                }
                int nrows = (kv.Value.Count + cols - 1) / cols;
                if (nrows > 0) y += nrows * (bh + _cfg.App.RowGap);
            }
            _host.Height = Math.Max(y - _cfg.App.RowGap, bh);
        }

        private static bool Match(CustomButton b, string q)
        {
            string hay = ((b.Text ?? "") + " " + (b.Title ?? "") + " " + (b.Path ?? "") + " "
                          + (b.Args ?? "") + " " + (b.Opener ?? "") + " " + (b.OpenerArgs ?? "")).ToLowerInvariant();
            return hay.Contains(q);
        }

        private TextBlock HeaderLabel(string text, double y)
        {
            TextBlock t = new TextBlock();
            t.Text = text;
            t.FontSize = 12;
            t.FontWeight = FontWeights.Bold;
            t.Foreground = Brush(COL_LOG_FG);
            t.HorizontalAlignment = HorizontalAlignment.Left;
            t.VerticalAlignment = VerticalAlignment.Top;
            t.Margin = new Thickness(0, y, 0, 0);
            return t;
        }

        private void Place(FrameworkElement el, double x, double y)
        {
            el.HorizontalAlignment = HorizontalAlignment.Left;
            el.VerticalAlignment = VerticalAlignment.Top;
            el.Margin = new Thickness(x, y, 0, 0);
            _host.Children.Add(el);
        }

        // ── 网格按钮（图标上 / 文字下，像素级定位）──────────────────────────
        private GridButton MakeGridButton(CustomButton b, double bw, double bh, int idx)
        {
            ImageSource icon = IconFor(b);
            double isz = Math.Max(16, Math.Min(96, _cfg.App.IconSize));
            Action onClick = null;
            if (!_layoutMode) onClick = delegate { OnButtonLeft(b, idx); };
            GridButton gb = new GridButton(
                b.Text, icon, isz, _cfg.App.FontFamilyBtn, _cfg.App.ActionRadius, b.Display,
                onClick);
            gb.Width = bw;
            gb.Height = bh;
            gb.Selected = _sel.Contains(idx);
            AttachButtonMenu(gb, idx);
            return gb;
        }

        // ── 列表行 ──────────────────────────────────────────────────────────
        private Border BuildListRow(CustomButton b, double width, double height, int idx)
        {
            string bg1 = StyleColor(b, "bg1", _cfg.App.CustomBg1);
            string bg2 = StyleColor(b, "bg2", _cfg.App.CustomBg2);
            string fg = StyleColor(b, "fg", _cfg.App.CustomFg);

            Border row = new Border();
            row.Width = width;
            row.Height = height;
            row.CornerRadius = new CornerRadius(8);
            bool sel = _sel.Contains(idx);
            row.Background = sel ? Brush("#dbeafe") : Rgba(0xD9, 0xFF, 0xFF, 0xFF);
            row.BorderBrush = sel ? Brush("#2563eb") : Brush(COL_TAB_BORDER);
            row.BorderThickness = new Thickness(sel ? 2 : 1);
            row.Cursor = Cursors.Hand;
            row.ToolTip = b.Display;

            Grid inner = new Grid();
            inner.Margin = new Thickness(8, 4, 12, 4);
            inner.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            inner.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });

            double isz = Math.Max(28, height - 12);
            ImageSource icon = IconFor(b);
            FrameworkElement ic;
            if (icon != null)
            {
                Image im = new Image();
                im.Source = icon;
                im.Width = isz; im.Height = isz; im.Stretch = Stretch.Uniform;
                im.VerticalAlignment = VerticalAlignment.Center;
                RenderOptions.SetBitmapScalingMode(im, BitmapScalingMode.HighQuality);
                ic = im;
            }
            else
            {
                Border blk = new Border();
                blk.Width = isz; blk.Height = isz;
                blk.CornerRadius = new CornerRadius(6);
                blk.Background = Grad(bg1, bg2);
                string lbl = b.Text ?? "?";
                if (lbl.Length > 4) lbl = lbl.Substring(0, 4);
                TextBlock bt = new TextBlock { Text = lbl, Foreground = Brush(fg), FontSize = 14, FontWeight = FontWeights.Bold };
                bt.HorizontalAlignment = HorizontalAlignment.Center;
                bt.VerticalAlignment = VerticalAlignment.Center;
                blk.Child = bt;
                ic = blk;
            }
            Grid.SetColumn(ic, 0);
            inner.Children.Add(ic);

            StackPanel col = new StackPanel { VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(10, 0, 0, 0) };
            TextBlock title = new TextBlock();
            title.Text = b.Display;
            title.Foreground = Brush(COL_LIST_TITLE);
            title.FontSize = 13;
            title.FontWeight = FontWeights.SemiBold;
            title.TextTrimming = TextTrimming.CharacterEllipsis;
            col.Children.Add(title);
            string sub = b.Path ?? "";
            // ★ 网址也一并显示「用什么程序打开」：以前这里排除网址，是因为网址的 opener
            //   根本不起作用（见 Launch.RunInner）；现在已经真的生效了，就该显示出来。
            if (!string.IsNullOrEmpty(b.Opener)) sub = sub + "   ·   " + b.Opener;
            if (sub.Length > 0)
            {
                TextBlock st = new TextBlock();
                st.Text = sub;
                st.Foreground = Brush(COL_LIST_SUB);
                st.FontSize = 11;
                st.TextTrimming = TextTrimming.CharacterEllipsis;
                col.Children.Add(st);
            }
            Grid.SetColumn(col, 1);
            inner.Children.Add(col);
            row.Child = inner;

            if (!_layoutMode) row.MouseLeftButtonUp += delegate { OnButtonLeft(b, idx); };
            AttachButtonMenu(row, idx);
            return row;
        }

        // ── 图标：覆盖源优先；网址没缓存就异步抓 favicon，抓完重建布局 ─────
        private readonly object _favLock = new object();
        private readonly HashSet<string> _favFetching = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

        private ImageSource IconFor(CustomButton b)
        {
            ImageSource src = string.IsNullOrEmpty(b.Icon)
                ? IconCache.Get(b.Path) : IconCache.GetOverride(b.Icon);
            // 网址且当前没图标 → 发起一次异步 favicon 抓取（去重，避免布局反复重建）
            if (src == null && string.IsNullOrEmpty(b.Icon) && Launch.IsUrl(b.Path))
            {
                string url = Launch.AsUrl(b.Path);
                lock (_favLock)
                {
                    if (_favFetching.Contains(url)) return null;
                    _favFetching.Add(url);
                }
                IconCache.FetchUrlFaviconAsync(url, delegate(ImageSource img)
                {
                    if (img != null)
                        Dispatcher.BeginInvoke(new Action(delegate { RefreshIconsAfterFetch(url); }));
                    else
                        lock (_favLock) { _favFetching.Remove(url); }
                });
            }
            return src;
        }

        /// <summary>favicon 抓到后：清空该键的进程缓存，再重建按钮区（就地刷新该网址按钮）。</summary>
        private void RefreshIconsAfterFetch(string url)
        {
            lock (_favLock) { _favFetching.Remove(url); }
            IconCache.Clear();
            LayoutButtons();
        }

        private string StyleColor(CustomButton b, string key, string def)
        {
            if (b.Style != null)
            {
                object o;
                if (b.Style.TryGetValue(key, out o) && o != null)
                {
                    string s = o as string;
                    if (s != null && s.Length > 0) return s;
                }
            }
            return def;
        }

        // ── 格子计算（复刻 _layout_cells：手工位置优先、否则行优先补位）──────
        private static Dictionary<int, int[]> ComputeCells(List<CustomButton> all, int ncols)
        {
            Dictionary<int, HashSet<int>> occ = new Dictionary<int, HashSet<int>>();
            Dictionary<int, int[]> cells = new Dictionary<int, int[]>();

            Action<int> ensure = delegate(int r)
            {
                if (!occ.ContainsKey(r)) occ[r] = new HashSet<int>();
            };
            Func<int, int[]> take = delegate(int startRow)
            {
                int r = startRow;
                while (true)
                {
                    ensure(r);
                    for (int c = 0; c < ncols; c++)
                        if (!occ[r].Contains(c)) { occ[r].Add(c); return new int[] { r, c }; }
                    r++;
                    if (r > 100000) return null;
                }
            };

            List<int> pend = new List<int>();
            for (int i = 0; i < all.Count; i++)
            {
                int[] pos = NormPos(all[i], ncols);
                if (pos != null)
                {
                    ensure(pos[0]);
                    if (!occ[pos[0]].Contains(pos[1])) { occ[pos[0]].Add(pos[1]); cells[i] = pos; continue; }
                }
                pend.Add(i);
            }
            foreach (int i in pend)
            {
                int[] got = take(0);
                if (got != null) cells[i] = got;
            }
            return cells;
        }

        private static int[] NormPos(CustomButton b, int ncols)
        {
            if (b.Pos == null || b.Pos.Length < 2) return null;
            long r = b.Pos[0], c = b.Pos[1];
            if (r >= 0 && c >= 0 && c < ncols) return new int[] { (int)r, (int)c };
            return null;
        }

        // ── 生命周期 ────────────────────────────────────────────────────────
        private void OnSourceInitialized(object sender, EventArgs e)
        {
            IntPtr hwnd = new WindowInteropHelper(this).Handle;
            HwndSource src = HwndSource.FromHwnd(hwnd);
            if (src != null) src.AddHook(Hook);
            ApplyHotkey();
        }

        /// <summary>按当前 <see cref="_hotkeySpec"/> 重新注册全局热键（改动设置后调用）。</summary>
        private void ApplyHotkey()
        {
            IntPtr hwnd = new WindowInteropHelper(this).Handle;
            if (hwnd == IntPtr.Zero) return;
            try { UnregisterHotKey(hwnd, HOTKEY_ID); } catch { }
            Hotkeys.Parsed p = Hotkeys.Parse(_hotkeySpec);
            if (p == null)
            {
                _hotkeyOk = false;
                return;
            }
            _hotkeyPretty = p.Pretty;
            _hotkeyOk = RegisterHotKey(hwnd, HOTKEY_ID, p.Mods, p.Vk);
        }

        private IntPtr Hook(IntPtr hwnd, int msg, IntPtr wParam, IntPtr lParam, ref bool handled)
        {
            if (msg == WM_HOTKEY && wParam.ToInt32() == HOTKEY_ID)
            {
                ToggleByHotkey();
                handled = true;
            }
            return IntPtr.Zero;
        }

        private void OnLoaded(object sender, RoutedEventArgs e)
        {
            // ★ 用户要求：悬浮球与窗口侧边停靠**互斥** —— 悬浮球功能打开就关掉窗口侧边停靠，
            //   悬浮球关掉才支持侧边停靠。运行时从托盘菜单切换同样即时生效（见 SetBallEnabled）。
            _ballMode = _cfg.BallEnabled;
            if (_ballMode)
            {
                _dock.Disarm();
                ShowBall();
                // 悬浮球模式下**面板默认不露面**（球才是唯一的入口），左键单击球 / 按热键
                // 才在屏幕边上弹出来。这里在 Loaded（首帧渲染之前）藏掉，不会闪一下。
                Hide();
            }
            else _dock.Start();
            _tray = new Tray(ToggleVisible, OpenConfigFolder, ReallyQuit, Title, SetBallEnabled, _cfg.BallEnabled, OnAbout);
            LayoutButtons();
            if (_cfg.LogVisible) ApplyLogVisible(true);      // 配置里 log_visible=true 时启动即展开
            AppendLog("工具就绪。", "black");
            // 对齐 Python 版 GlobalHotkey 的语义：热键被别的程序抢先注册时静默降级，但要提示
            if (_hotkeyOk)
                AppendLog("全局热键就绪：" + _hotkeyPretty + " 呼出 / 隐藏窗口", "green");
            else
                AppendLog("⚠ 全局热键 " + _hotkeyPretty + " 注册失败：可能已被其它程序占用（不影响其它功能）", "yellow");
        }

        private void OnClosing(object sender, System.ComponentModel.CancelEventArgs e)
        {
            if (!_reallyQuit && _cfg.CloseToTray)
            {
                e.Cancel = true;
                SaveGeo();
                // ★★ 悬浮球模式下点标题栏 ✕ / Alt+F4 也是「收起面板」，必须走 BallHidePanel：
                //   从前这里是一句裸 Hide() —— 面板没了，可 _ballShown 还是 true、悬浮球不回来，
                //   用户要等 ball_timeout（默认 3 秒）那条倒计时才把球放回来，看起来就是
                //   「主界面关闭了，悬浮球没第一时间显示出来恢复」。
                //   与 PopupHide 的修法同一道理（见 PopupHide 的注释）。
                if (_ballMode) { BallHidePanel(); return; }
                Hide();
                return;
            }
            SaveGeo();
        }

        // ── 公共操作 ────────────────────────────────────────────────────────
        public void ToggleVisible()
        {
            // ★ 悬浮球模式：面板没有"侧边停靠 / 收细条"那套状态，热键与托盘菜单只是开关。
            if (_ballMode) { BallToggle(); return; }
            // ★ 侧边停靠「收起成细条」态：此时 IsVisible==true 且非最小化，若按老逻辑会走 Hide()
            //   把它整个藏起来（也是用户报「按热键界面没出现」的一种情形）。收起态下热键应当是
            //   「呼出」——先还原到展开位置再抢前台，而不是隐藏。
            if (_dock != null && _dock.Collapsed) { ShowWindow(); return; }
            if (IsVisible && WindowState != WindowState.Minimized) { StopPopup(); Hide(); }
            else ShowWindow();
        }

        /// <summary>
        /// 全局热键：“呼出”时进入「弹出」模式 —— 3 秒内没在窗口上点击过就自动隐藏，
        /// 或者点到窗口外面的任何位置也立即隐藏；再次按热键仍然是隐藏/呼出切换。
        /// </summary>
        public void ToggleByHotkey()
        {
            if (_ballMode) { BallToggle(); return; }        // 悬浮球模式：见 ToggleVisible
            if (_dock != null && _dock.Collapsed) { ShowWindow(); StartPopup(); return; }
            if (IsVisible && WindowState != WindowState.Minimized) { StopPopup(); Hide(); }
            else { ShowWindow(); StartPopup(); }
        }

        /// <summary>
        /// 弹出」模式：只有**贴边停靠**时才 3 秒自动消失。
        /// ★ 用户要求：「侧边停靠时快捷键激活 3 秒消失，不是侧边停靠的不用 3 秒消失」——
        ///   自由摆放（没挨着屏幕边）的面板，呼出后就一直留着，等用户再按热键或点到别处才隐藏。
        /// </summary>
        private void StartPopup()
        {
            _popupMode = true;
            _popupTimer.Stop();
            if (_dock != null && _dock.Edge != null) _popupTimer.Start();
        }

        private void StopPopup()
        {
            _popupMode = false;
            _popupTimer.Stop();
        }

        /// <summary>「弹出」期间在本窗口上按过鼠标 → 用户已在操作，取消自动隐藏。</summary>
        private void OnWindowPreviewMouseDown(object sender, MouseButtonEventArgs e)
        {
            if (_popupMode) StopPopup();
            // ★ 悬浮球叫出来的面板：在面板上按下 = 用户正要操作 → 掐掉「3 秒没点击自动退出」
            //   那条倒计时，面板留在原地；等鼠标离开面板时，MouseLeave 会再起一条 3 秒收起计时。
            if (_ballShown && _ballPopupTimer != null) _ballPopupTimer.Stop();
        }

        /// <summary>3 秒到点：没被点击过就隐藏。</summary>
        private void OnPopupTick(object sender, EventArgs e)
        {
            _popupTimer.Stop();
            if (!_popupMode) return;
            // 开着对话框（用户正在操作）时不隐藏；稍后再看一次
            if (OwnedWindows.Count > 0)
            {
                _popupTimer.Start();
                return;
            }
            PopupHide();
        }

        /// <summary>窗口失去激活（点到界面之外）→ 立即隐藏。</summary>
        private void OnWindowDeactivated(object sender, EventArgs e)
        {
            if (OwnedWindows.Count > 0) return;    // 打开了自己的对话框，不算"点到外面"
            if (ForegroundIsMine()) return;        // 自己进程的右键菜单等弹层抢了焦点
            // ★ 悬浮球模式：点到别的程序（或某个按钮把目标程序拉起来了）→ 面板收起、球回来
            if (_ballShown)
            {
                // ★ 用户报「别的程序在前台时按热键呼出 → 一整块黑」：
                //   刚 Show() 完的这一瞬间是「前台抖动期」—— Show() 抢前台时，系统可能先
                //   把激活判给别的窗口、随后才判回来（或被对方反复抢走），这一刻本窗口刚被
                //   映射出来、内容还没画完，用户看到的就是一块黑窗面，而紧接着这里的
                //   BallHidePanel() 又把它收掉 → 面板等于"闪一下就没了/压根是黑的"。
                //   故抖动期内**绝不收面板**（只是不抢前台而已），等抖动过去再按正常逻辑收；
                //   抢前台最多补 2 次，避免和对方窗口来回抢。
                if ((DateTime.Now - _ballShownAt).TotalMilliseconds < BALL_FG_GRACE_MS)
                {
                    if (_ballRefg > 0)
                    {
                        _ballRefg--;
                        try { Dispatcher.BeginInvoke(DispatcherPriority.Normal, new Action(ForceForeground)); }
                        catch { }
                    }
                    return;
                }
                BallHidePanel(); return;
            }
            if (!_popupMode) return;
            PopupHide();
        }

        /// <summary>
        /// 「弹出」模式下的隐藏（**只服务于热键那条路**：悬浮球模式下侧边停靠已被关掉，
        /// 面板的收放走 <see cref="BallHidePanel"/>）。按老规矩收尾：贴边停靠态收回到细条
        /// （保留细条，不然用户找不回面板），否则把窗口整个藏起来。
        /// </summary>
        private void PopupHide()
        {
            StopPopup();
            // ★★ 悬浮球模式：面板的收放**必须走 BallHidePanel**，不能走下面那条裸 Hide()。
            //   裸 Hide() 会把状态撕成两半 —— 面板看不见了，可 _ballShown 还是 true：
            //   悬浮球不会回来、面板的 Topmost 没撤、倒计时还在跑，
            //   之后按热键 / 点球会「错一拍」（第一下只把球放回来，第二下才弹面板）。
            //   这正是用户问的「关闭 / 隐藏代码是不是有逻辑冲突」。
            if (_ballMode) { BallHidePanel(); return; }
            if (_dock != null && _dock.Edge != null) { _dock.CollapseNow(); return; }
            Hide();
        }

        /// <summary>当前前台窗口是否属于本进程（区分"自己的右键菜单"与"点到别的程序"）。</summary>
        private static bool ForegroundIsMine()
        {
            IntPtr h = GetForegroundWindow();
            if (h == IntPtr.Zero) return false;
            uint pid;
            try { GetWindowThreadProcessId(h, out pid); } catch { return false; }
            return pid == (uint)Process.GetCurrentProcess().Id;
        }

        public void ShowWindow()
        {
            // ★ 悬浮球模式：必须走 BallShowPanel —— 它会把悬浮球藏起来、记好 _ballShown、
            //   挂上「面板自动收起」倒计时，并强制重画一帧。从前这里直接 Show()，于是
            //   「再启动一份程序 → 单实例把已有窗口叫出来」这条路在球模式下会把面板叫出来
            //   **而悬浮球还留在屏幕上**，也不重画 —— 实测这正是用户截图里那个
            //   「面板整片黑 + 橙色悬浮球还压在面板右边缘」的状态。
            if (_ballMode) { BallShowPanel(); return; }
            if (_dock != null) _dock.ExpandForShow();     // 收起态 → 先还原到展开位置
            Show();
            if (WindowState == WindowState.Minimized) WindowState = WindowState.Normal;
            _dock.NotifyShown();
            ForceForeground();
        }

        /// <summary>
        /// 强行把窗口带到前台。
        /// ★ 为什么不能只用 Activate() / 裸 SetForegroundWindow()：Windows 有「前台锁」——
        ///   当本进程不是当前前台进程时，裸调 SetForegroundWindow 会被系统拒绝，只会让任务栏
        ///   按钮闪一下（正是用户报的「快捷键激活只是任务栏亮了下，界面没出现」）。
        ///   标准解法（Win32）：先用 AttachThreadInput 把本线程挂到当前前台线程的输入队列上，
        ///   此时 SetForegroundWindow 被系统视为「同一输入线程」而获准，随后立刻解除挂接；
        ///   再配 AllowSetForegroundWindow(ASFW_ANY) 兜底。
        /// </summary>
        private void ForceForeground()
        {
            // ★★ 绝不对「已经隐藏」的窗口动 Win32 显示状态 —— 这是「点击打开文件夹后主界面
            //    变黑、而且看着像没关掉」的根因：
            //    · 点按钮启动程序 / 打开文件夹 → 目标程序抢前台 → 本窗口收到 Deactivated；
            //    · 「前台抖动期」那条路（见 OnWindowDeactivated）会把 ForceForeground 用
            //      BeginInvoke **延迟**重投一次（补抢前台）；
            //    · 而同一轮里 LaunchButton 成功后会 PopupHide() / BallHidePanel() 把面板 Hide() 掉；
            //    · 于是那条**延迟的** ForceForeground 在面板已隐藏之后才执行，里面的
            //      ShowWindow(SW_RESTORE) + SetWindowPos(SWP_SHOWWINDOW) 又把窗口从 Win32 层面
            //      重新显示出来 —— 可 WPF 仍认为窗口是隐藏的，不会为它渲染任何内容 ⇒
            //      屏幕上就是「纯黑客户区 + 正常标题栏」，用户看到的就是「面板变黑了、没关闭」。
            //    故：窗口不在显示态时直接返回（IsVisible 与 Visibility 任一为隐藏即返回）。
            if (!IsVisible || Visibility != Visibility.Visible) return;
            IntPtr hwnd = new WindowInteropHelper(this).Handle;
            if (hwnd == IntPtr.Zero) return;
            IntPtr fg = GetForegroundWindow();
            uint fgThread = 0;
            if (fg != IntPtr.Zero) fgThread = GetWindowThreadProcessId(fg, IntPtr.Zero);
            uint myThread = GetCurrentThreadId();
            try { AllowSetForegroundWindow(ASFW_ANY); } catch { }
            bool attached = false;
            if (fgThread != 0 && fgThread != myThread)
            {
                try { attached = AttachThreadInput(fgThread, myThread, true); } catch { }
            }
            try
            {
                ShowWindowNative(hwnd, SW_RESTORE);
                SetForegroundWindow(hwnd);
                // ★ 这里**不带 SWP_SHOWWINDOW**：显示 / 隐藏一律由 WPF 的 Show() / Hide() 决定，
                //   混进来会把已隐藏的窗口重新显出来（见本方法开头的说明）。
                SetWindowPos(hwnd, HWND_TOP, 0, 0, 0, 0,
                    SWP_NOMOVE | SWP_NOSIZE | SWP_NOACTIVATE);
                Activate();      // 此刻已是前台，WPF 层再把键盘焦点也切过来
            }
            finally
            {
                if (attached) { try { AttachThreadInput(fgThread, myThread, false); } catch { } }
            }
        }

        /// <summary>
        /// 开关桌面悬浮球（托盘菜单「显示悬浮球」/ 悬浮球右键「关闭悬浮球」都走这里）。
        /// 开 / 关都写回顶层 ball_enabled，下次启动按它决定是否出现。
        /// ★ 用户要求：**悬浮球与窗口侧边停靠互斥** —— 打开悬浮球就关掉窗口侧边停靠，
        ///   关掉悬浮球才启用侧边停靠。这里就是那个总闸（运行时切换立即生效）。
        /// </summary>
        public void SetBallEnabled(bool on)
        {
            try
            {
                if (_cfg.BallEnabled != on)
                {
                    ConfigWriter.SaveBallEnabled(_cfg, on);
                    _cfg.BallEnabled = on;
                }
            }
            catch { }
            if (_tray != null) _tray.SetBallChecked(on);
            _ballMode = on;
            if (on)
            {
                if (_dock != null) _dock.Disarm();     // 悬浮球开着 → 侧边停靠整套关掉
                // ★ 侧边停靠模式下面板可能正开着（或者是留着一条细条）→ 一律收起来：
                //   悬浮球模式下「球」才是面板的唯一入口，开球之后面板不该继续占着屏幕
                //   （Disarm 已把「收起态」标记撤掉，但窗口本身还停在那条边的位置上）。
                // ★ 球模式下面板正开着（_ballShown=true）时必须走 BallHidePanel：它会把球放回
                //   原位、把 _ballShown 归位；裸 Hide() 会留下「面板没了、球也不回来」的撕裂态
                //   —— 与 PopupHide / OnClosing 是同一类坑（例如「面板弹着时又从托盘菜单点了一次
                //   『显示悬浮球』」就会走到这里）。
                if (_ballShown) BallHidePanel();
                else if (IsVisible) { StopPopup(); Hide(); }
                ShowBall();
                return;
            }
            // 关掉悬浮球：先把面板收起来（此刻 _ballMode 已是 false，球不会被重新放出来），
            // 再把球藏掉，最后**恢复侧边停靠**。
            BallHidePanel();
            if (_ball != null)
            {
                if (_ballPopupTimer != null) _ballPopupTimer.Stop();
                SaveGeo();                             // 藏之前先把位置记下来
                try { _ball.Hide(); } catch { }
            }
            if (_dock != null) _dock.Start();          // 悬浮球关掉 → 侧边停靠回来
        }

        /// <summary>显示悬浮球（首次会创建，并按 GeometryStore 里的记录恢复位置与贴边状态）。</summary>
        private void ShowBall()
        {
            if (_ball == null)
            {
                try
                {
                    _ball = new BallWindow(this, _cfg);
                    _ball.Moved2 += OnBallMoved;
                    _ball.ClosedByUser += delegate { SetBallEnabled(false); };
                    // ★ 用户要求：**鼠标移到球上不弹窗，只有左键单击才弹**（悬停只做放大"亮环"
                    //   的视觉反馈，见 BallWindow）。单击 → BallWindow.FinishDrag(true) →
                    //   ToggleVisible() → BallToggle()，这里不再订阅 HoverEnter / HoverLeave。
                    _ball.RestoreFrom(_geo);
                }
                catch { _ball = null; return; }
            }
            if (!_ball.IsVisible) _ball.Show();
        }

        // ── 悬浮球：左击弹出面板、超时没操作自动收回边缘 ─────────────────────
        /// <summary>
        /// 「多久没操作就自动收起」的毫秒数 —— 来自设置里的「悬浮球 › 面板自动收起(秒)」
        /// （顶层 ball_timeout，可带一位小数）。面板弹出后的倒计时读这里，
        /// 改设置后下一次计时立即按新值走。
        /// </summary>
        private int BallTimeoutMs()
        {
            double s = (_cfg != null) ? _cfg.BallTimeout : Config.BallTimeoutDefault;
            return (int)Math.Round(Config.ClampBallTimeout(s) * 1000.0);
        }

        /// <summary>面板弹出后「超时没落到面板上」的倒计时（到点就把面板收起、球放回来）。</summary>
        private DispatcherTimer _ballPopupTimer;

        /// <summary>
        /// 悬浮球模式（= 配置里的 ball_enabled）。开 / 关都会在运行时立即生效：
        /// 开 → 关掉侧边停靠，面板只由悬浮球（和热键）在屏幕边上唤出；
        /// 关 → 恢复侧边停靠（贴边 + 收细条那套），悬浮球隐藏。
        /// </summary>
        private bool _ballMode;

        /// <summary>
        /// 悬浮球模式下，面板此刻正显示在屏幕边上。显示期间悬浮球是隐藏的（用户要求）。
        /// </summary>
        private bool _ballShown;

        /// <summary>面板本次被呼出的时刻 + 还会重抢几次前台（「前台抖动期」用，见 OnWindowDeactivated）。</summary>
        private DateTime _ballShownAt = DateTime.MinValue;
        private int _ballRefg;

        /// <summary>
        /// 面板刚呼出后的「前台抖动期」毫秒数：这段窗口内即使收到 Deactivated 也**不收面板**
        /// （见 OnWindowDeactivated）——否则刚 Show() 出来、内容还没画完的窗口会被立刻收掉，
        /// 用户看到的就是"一块黑窗面闪一下 / 界面根本不出现"。
        /// </summary>
        private const int BALL_FG_GRACE_MS = 1200;

        /// <summary>
        /// 面板上下至少留出的边距 —— 用户要求「左右靠边显示弹窗上下不要太靠近屏幕边缘」。
        /// </summary>
        private const double EDGE_MARGIN = 40;

        /// <summary>
        /// 把面板摆到**悬浮球旁边**（用户要求「以悬浮球为基准显示界面，不要都是靠边」）：
        /// · 从哪一侧展开看球停在屏幕哪半边：球在右半边 → 面板从球的**左侧**展开；左半边 → 从**右侧**。
        /// · 面板贴着球的那条竖边与球的那条竖边对齐 ⇒ 球在屏幕边上时面板自然也就靠到那条边
        ///   （顺带满足了前面「弹窗自动靠边」的要求）；球停在桌面中间时面板就待在球旁边，
        ///   不再硬贴到屏幕边上去。
        /// · 垂直方向以球为参照居中，上下各留 <see cref="EDGE_MARGIN"/>，不贴住屏幕上下边缘。
        /// · 最后统一夹回工作区，保证面板整体可见。
        /// ★ 全程用 DIP 算，直接设 WPF 的 Left/Top —— 悬浮球模式下侧边停靠已被 Disarm()
        ///   整个关掉，不用再绕 SideDock 那套"真实像素 + SetWindowPos"的换算。
        /// </summary>
        private void PlacePanelNearBall()
        {
            if (_ball == null) return;
            // ★ 尺寸取值顺序：先用布局算出来的实际尺寸；还没测量过（ActualWidth/Height 为 0，
            //   悬浮球模式下窗口在 OnLoaded 就被 Hide() 掉了，首次呼出时可能还没走过布局）
            //   就退回 WPF 的 Width/Height —— 否则这里直接 return，面板会留在上一次的位置
            //   甚至默认位置，看起来就像"没弹出来 / 弹错了地方"。
            double w = ActualWidth, h = ActualHeight;
            if (w <= 0 || double.IsNaN(w)) w = Width;
            if (h <= 0 || double.IsNaN(h)) h = Height;
            if (w <= 0 || h <= 0 || double.IsNaN(w) || double.IsNaN(h)) return;
            Rect ball = _ball.BallRectDip();
            Rect wa = _ball.WorkAreaDip();

            // 球心落在屏幕右半边 → 面板朝左展开（面板右边贴着球的右边），否则朝右展开
            bool openLeft = (ball.Left + ball.Width / 2) >= (wa.Left + wa.Right) / 2;
            double x = openLeft ? ball.Right - w : ball.Left;

            double y = ball.Top + ball.Height / 2 - h / 2;   // 以球为参照居中
            double minY = wa.Top + EDGE_MARGIN;
            double maxY = wa.Bottom - EDGE_MARGIN - h;
            if (maxY < minY) { maxY = minY = wa.Top; }       // 面板比工作区还高：退化成贴工作区顶
            if (y < minY) y = minY;
            if (y > maxY) y = maxY;

            // 兜底：面板比工作区还宽（窄屏）时至少别越界
            if (x + w > wa.Right) x = wa.Right - w;
            if (x < wa.Left) x = wa.Left;
            if (y + h > wa.Bottom) y = wa.Bottom - h;
            if (y < wa.Top) y = wa.Top;

            Left = x; Top = y;
        }

        /// <summary>
        /// 悬浮球叫出面板：显示到**球旁边**、**悬浮球同时隐藏**（用户要求）。
        /// 收起时（<see cref="BallHidePanel"/>）球再回到原位。
        /// ★ 这里不走 ShowWindow()：那条路会碰 SideDock（ExpandForShow / NotifyShown），
        ///   而悬浮球模式下侧边停靠已被 Disarm() 整个关掉。
        /// </summary>
        private void BallShowPanel()
        {
            if (!_ballMode || _ballShown) return;
            _ballShown = true;
            _ballShownAt = DateTime.Now;              // 「前台抖动期」计时起点（见 OnWindowDeactivated）
            _ballRefg = 2;
            PlacePanelNearBall();                     // 先挪一次：窗口若还留着上次的位置，能少闪一下
            Show();
            if (WindowState == WindowState.Minimized) WindowState = WindowState.Normal;
            PlacePanelNearBall();                     // Show() 之后再摆一次：首次显示时尺寸刚算出来
            ForceRepaint();                           // ★ 修「呼出后整片发黑」：见 ForceRepaint 注释
            if (_dock != null) _dock.SetTopmost(true);
            if (_ball != null && _ball.IsVisible) { try { _ball.Hide(); } catch { } }
            ForceForeground();
            StartBallPopupTimer();
        }

        /// <summary>
        /// 悬浮球模式呼出面板后的「强制重画」兜底。
        /// ★ 用户报的缺陷：「悬浮球模式下，快捷键激活界面会不显示、界面都是黑色」。
        ///   根因：悬浮球模式下窗口是在 OnLoaded（**第一帧还没渲染**）里被 Hide() 掉的，
        ///   之后再 Show() 时，WPF / DWM 的合成目标有可能停在"从未画过"的空面上 ——
        ///   界面上看到的就是一整块黑，内容一个也看不见（尺寸、位置其实都正常）。
        ///   修法：Show() 之后强制走一遍布局 + **重挂一次背景画刷**（背景被替换 ⇒ 一定会重绘）
        ///   + 让可视树 InvalidateVisual，把合成目标推到最新一帧。
        /// ★ 顺带把收起指示色还原成正常界面配色：万一先前被 SideDock 染成了 strip_color
        ///   （或残留了 pending 标记），这里统一按当前真实状态重刷。
        /// </summary>
        private void ForceRepaint()
        {
            try
            {
                UpdateLayout();
                ApplyCollapsedLook(_dock != null && _dock.Collapsed);
                InvalidateVisual();
                if (_root != null) _root.InvalidateVisual();
                // ★ 再让 WPF 当场把这一帧画出来：按 Render 优先级往队列里插一个空回调，
                //   它排在本次 InvalidateVisual 触发的渲染回调之后执行 —— 等它返回时这一帧
                //   已经画好了，窗口不会先露出还没画过内容的"空窗面"（用户看到的就是一片黑）。
                Dispatcher.Invoke(DispatcherPriority.Render, new Action(delegate { }));
                // ★ 最后再补一道保险：把窗口尺寸来回拨 1 像素，逼 DWM/WPF 走一次完整的
                //   「尺寸变化 → 重绘」流程。WPF 窗口"显示出来一片黑、动一下尺寸就正常了"
                //   是老问题，这就是那句"动一下尺寸"的程序化版本；1 像素肉眼看不出来，
                //   而且本方法只在悬浮球模式下被调用（侧边停靠那套动画不受影响）。
                double w = Width, h = Height;
                if (w > 1 && h > 1 && !double.IsNaN(w) && !double.IsNaN(h)
                    && WindowState == WindowState.Normal)
                {
                    Width = w + 1; Height = h + 1; UpdateLayout();
                    Width = w; Height = h; UpdateLayout();
                }
            }
            catch { }
        }

        /// <summary>收起悬浮球叫出来的面板，并**把悬浮球放回原位**（显示期间它一直躲着）。</summary>
        private void BallHidePanel()
        {
            if (!_ballShown) return;
            _ballShown = false;
            if (_ballPopupTimer != null) _ballPopupTimer.Stop();
            StopPopup();
            if (_dock != null) _dock.SetTopmost(false);
            Hide();
            // 球回到原位（鼠标此刻可能正压在那儿，但悬停已经不弹窗了，不会来回闪）
            if (_ballMode && _ball != null && !_ball.IsVisible)
            {
                try { _ball.Show(); } catch { }
                // ★ Show() 只是把球的窗口显示出来，**球的内容要等下一帧才画**（球是分层窗口：
                //   允许透明 + 背景为 null，首帧渲染是异步的）。这里当场推一帧，保证
                //   「面板一收起，球立刻出现在原位」，而不是先空一下再冒出来 ——
                //   用户报的「悬浮球没第一时间显示出来恢复」里也有这一层。
                try { Dispatcher.Invoke(DispatcherPriority.Render, new Action(delegate { })); } catch { }
            }
        }

        /// <summary>悬浮球模式下的热键 / 托盘菜单：就只是「显示面板 / 收起面板」的开关。</summary>
        private void BallToggle()
        {
            if (_ballShown) BallHidePanel();
            else BallShowPanel();
        }

        /// <summary>
        /// 悬浮球叫出的面板：起一条「面板自动收起(秒)」倒计时（用户要求「悬浮球激活后没点击自动退出」，
        /// 时长在设置里可调）。★ 用户要求：**鼠标还悬停在面板上就不要关** —— 到点时先看
        /// <see cref="UIElement.IsMouseOver"/>，鼠标在面板里就把倒计时推后重来（真正的收起发生在
        /// 鼠标离开面板之后，见 MouseLeave）；在面板上点过一下也会把这条倒计时掐掉
        /// （见 OnWindowPreviewMouseDown），面板就一直留着。
        /// ★ 开着自家对话框（设置 / 关于）时同样不关：鼠标此时落在对话框上，主窗口会先收到
        ///   MouseLeave 而重新起计时，若不拦就会「正点着设置，面板却在下面被收走」。
        /// </summary>
        private void StartBallPopupTimer()
        {
            if (_ballPopupTimer == null)
            {
                _ballPopupTimer = new DispatcherTimer();
                _ballPopupTimer.Tick += delegate
                {
                    _ballPopupTimer.Stop();
                    if (!_ballShown) return;
                    // 鼠标正悬在面板上、或用户正在操作我们自己的对话框 → 不关，再等一轮
                    if (IsMouseOver || OwnedWindows.Count > 0) { _ballPopupTimer.Start(); return; }
                    BallHidePanel();
                };
            }
            _ballPopupTimer.Stop();
            _ballPopupTimer.Interval = TimeSpan.FromMilliseconds(BallTimeoutMs());
            _ballPopupTimer.Start();
        }

        public void ReallyQuit()
        {
            _reallyQuit = true;
            try { if (_tray != null) _tray.Dispose(); } catch { }
            try { if (_ball != null) _ball.CloseForReal(); } catch { }
            Application.Current.Shutdown();
        }

        /// <summary>托盘「打开配置文件夹」：打开当前配置文件所在目录（对齐 Python 的 os.startfile(cfgmod.app_dir())）。</summary>
        public void OpenConfigFolder()
        {
            try
            {
                string dir = System.IO.Path.GetDirectoryName(_cfg.SourcePath);
                if (string.IsNullOrEmpty(dir) || !System.IO.Directory.Exists(dir))
                {
                    AppendLog("配置文件夹不存在：" + dir, "yellow");
                    return;
                }
                Process.Start("explorer.exe", "\"" + dir + "\"");
            }
            catch (Exception ex) { AppendLog("打开配置文件夹失败：" + ex.Message, "red"); }
        }

        private void SaveGeo()
        {
            try
            {
                if (_geo == null) _geo = new GeometryStore();
                // ★ 悬浮球模式：面板位置是每次弹出时按球在哪一侧现算的，跟侧边停靠几何无关。
                //   这里**不写**窗口几何，免得把用户真正的停靠位置（左侧 / 顶部那条）冲掉，
                //   导致之后关掉悬浮球时找不回原来的边缘位置（两套互不干涉）。
                if (!_ballMode)
                {
                    SideDock.RECT r = _dock.GetRestoreRect();
                    // GetWindowRect 已是物理像素；配置里存的是 WPF 的 DIP → 除以缩放系数
                    DpiScale dpi = VisualTreeHelper.GetDpi(this);
                    double sx = dpi.DpiScaleX > 0 ? dpi.DpiScaleX : 1.0;
                    double sy = dpi.DpiScaleY > 0 ? dpi.DpiScaleY : 1.0;
                    _geo.Left = r.Left / sx;
                    _geo.Top = r.Top / sy;
                    _geo.Width = r.Width / sx;
                    _geo.Height = r.Height / sy;
                    _geo.Edge = _dock.Edge;
                }
                // 悬浮球：位置与贴边状态（关掉悬浮球时窗口对象还在，位置照样记得住）
                if (_ball != null && _ball.PosX >= 0)
                {
                    _geo.BallX = _ball.PosX;
                    _geo.BallY = _ball.PosY;
                    _geo.BallShrunk = _ball.Shrunk;
                    _geo.BallEdge = _ball.ShrinkEdge;
                }
                _geo.Save();
            }
            catch { }
        }

        /// <summary>悬浮球拖动 / 贴边结束后持久化（两处几何写同一个 json，一次写完）。</summary>
        public void OnBallMoved()
        {
            SaveGeo();
        }

        // ── 颜色/字体辅助 ───────────────────────────────────────────────────
        public static Brush Brush(string hex)
        {
            return new SolidColorBrush(ParseHex(hex, Colors.Black));
        }

        public static Brush Grad(string c1, string c2)
        {
            LinearGradientBrush g = new LinearGradientBrush();
            g.StartPoint = new Point(0, 0);
            g.EndPoint = new Point(0, 1);
            g.GradientStops.Add(new GradientStop(ParseHex(c1, Colors.Gray), 0));
            g.GradientStops.Add(new GradientStop(ParseHex(c2, Colors.Gray), 1));
            return g;
        }

        private static SolidColorBrush Rgba(byte a, byte r, byte g, byte b)
        {
            SolidColorBrush s = new SolidColorBrush(Color.FromArgb(a, r, g, b));
            s.Freeze();
            return s;
        }

        public static Color ParseHex(string s, Color def)
        {
            if (string.IsNullOrEmpty(s)) return def;
            s = s.Trim();
            if (s.StartsWith("#")) s = s.Substring(1);
            if (s.Length == 3)
                s = "" + s[0] + s[0] + s[1] + s[1] + s[2] + s[2];
            if (s.Length != 6) return def;
            try
            {
                byte r = Convert.ToByte(s.Substring(0, 2), 16);
                byte g = Convert.ToByte(s.Substring(2, 2), 16);
                byte b = Convert.ToByte(s.Substring(4, 2), 16);
                return Color.FromRgb(r, g, b);
            }
            catch { return def; }
        }

        // ── 前台授权：热键呼出窗口时把本窗口抢到最前（绕开 Windows 前台锁）────────
        private const int SW_RESTORE = 9;
        private const int ASFW_ANY = -1;
        private const uint SWP_NOSIZE = 0x0001;
        private const uint SWP_NOMOVE = 0x0002;
        private const uint SWP_NOACTIVATE = 0x0010;
        private const uint SWP_SHOWWINDOW = 0x0040;
        private static readonly IntPtr HWND_TOP = new IntPtr(0);

        [DllImport("user32.dll")]
        private static extern IntPtr GetForegroundWindow();

        [DllImport("user32.dll")]
        private static extern uint GetWindowThreadProcessId(IntPtr hWnd, IntPtr lpdwProcessId);

        [DllImport("user32.dll")]
        private static extern void GetWindowThreadProcessId(IntPtr hWnd, out uint lpdwProcessId);

        [DllImport("kernel32.dll")]
        private static extern uint GetCurrentThreadId();

        [DllImport("user32.dll")]
        private static extern bool AttachThreadInput(uint idAttach, uint idAttachTo, bool fAttach);

        [DllImport("user32.dll")]
        private static extern bool AllowSetForegroundWindow(int dwProcessId);

        [DllImport("user32.dll")]
        private static extern bool SetForegroundWindow(IntPtr hWnd);

        [DllImport("user32.dll", EntryPoint = "ShowWindow")]
        private static extern bool ShowWindowNative(IntPtr hWnd, int nCmdShow);

        [DllImport("user32.dll", SetLastError = true)]
        private static extern bool SetWindowPos(IntPtr hWnd, IntPtr hWndInsertAfter,
            int X, int Y, int cx, int cy, uint uFlags);

        [System.Runtime.InteropServices.DllImport("user32.dll")]
        private static extern bool RegisterHotKey(IntPtr hWnd, int id, uint fsModifiers, int vk);

        [System.Runtime.InteropServices.DllImport("user32.dll", SetLastError = true)]
        private static extern bool UnregisterHotKey(IntPtr hWnd, int id);
    }

    /// <summary>网格按钮：图标固定顶部 y=4 水平居中，文字固定底部（底边 = 高-4）。</summary>
    public class GridButton : FrameworkElement
    {
        private readonly string _text;
        private ImageSource _icon;
        private readonly double _iconSize;
        private readonly Typeface _typeface;
        private double _radius;
        private readonly Action _onClick;
        private readonly Brush _fg = new SolidColorBrush(Color.FromRgb(0x33, 0x41, 0x55));
        private bool _hover, _press, _selected;

        /// <summary>是否处于「Ctrl 多选」选中态：选中时画蓝框 + 淡蓝底。</summary>
        public bool Selected
        {
            get { return _selected; }
            set { if (_selected != value) { _selected = value; InvalidateVisual(); } }
        }

        /// <summary>设置 / 替换图标（设置页预览用）。</summary>
        public ImageSource Icon
        {
            get { return _icon; }
            set { _icon = value; InvalidateVisual(); }
        }

        /// <summary>设置圆角（设置页预览用）。</summary>
        public double Radius
        {
            get { return _radius; }
            set { _radius = value; InvalidateVisual(); }
        }

        public GridButton(string text, ImageSource icon, double iconSize, string fontFamily,
                          double radius, string tip, Action onClick)
        {
            _text = text ?? "";
            _icon = icon;
            _iconSize = iconSize;
            _radius = radius;
            _onClick = onClick;
            try
            {
                _typeface = new Typeface(new FontFamily(fontFamily), FontStyles.Normal, FontWeights.Bold, FontStretches.Normal);
            }
            catch { _typeface = new Typeface("Microsoft YaHei UI"); }
            Cursor = Cursors.Hand;
            if (!string.IsNullOrEmpty(tip)) ToolTip = tip;
            RenderOptions.SetBitmapScalingMode(this, BitmapScalingMode.HighQuality);
        }

        protected override void OnRender(DrawingContext dc)
        {
            double w = ActualWidth, h = ActualHeight;
            if (w <= 0 || h <= 0) return;

            // 鼠标移到哪个按钮上就把哪个按钮**整块高亮**（用户要求：能一眼看出当前指向的是哪个）
            if (_hover || _press || _selected)
            {
                Color c;
                if (_selected)
                    c = Color.FromRgb(0xDB, 0xEA, 0xFE);            // 选中：淡蓝底
                else if (_press)
                    c = Color.FromRgb(0xCB, 0xD5, 0xE1);            // 按下：更深一档
                else
                    c = Color.FromRgb(0xE2, 0xE8, 0xF0);            // 悬停：浅灰蓝高亮块
                dc.DrawRoundedRectangle(new SolidColorBrush(c), null,
                    new Rect(1, 1, w - 2, h - 2), _radius, _radius);
                if (_selected)
                    dc.DrawRoundedRectangle(null,
                        new Pen(new SolidColorBrush(Color.FromRgb(0x25, 0x63, 0xEB)), 2),
                        new Rect(1, 1, w - 2, h - 2), _radius, _radius);
            }
            else
            {
                // 透明矩形：保证空白区域也能命中鼠标
                dc.DrawRectangle(Brushes.Transparent, null, new Rect(0, 0, w, h));
            }

            if (_icon != null)
            {
                double ix = (w - _iconSize) / 2.0;
                dc.DrawImage(_icon, new Rect(ix, 4, _iconSize, _iconSize));
            }

            if (_text.Length > 0)
            {
                double dpi = VisualTreeHelper.GetDpi(this).PixelsPerDip;
                FormattedText ft = new FormattedText(_text, CultureInfo.CurrentCulture,
                    FlowDirection.LeftToRight, _typeface, 12, _fg, dpi);
                ft.TextAlignment = TextAlignment.Center;
                ft.Trimming = TextTrimming.CharacterEllipsis;
                ft.MaxTextWidth = w;
                double y = h - 4 - ft.Height;
                dc.DrawText(ft, new Point(0, y));
            }
        }

        protected override void OnMouseEnter(MouseEventArgs e) { _hover = true; InvalidateVisual(); base.OnMouseEnter(e); }
        protected override void OnMouseLeave(MouseEventArgs e) { _hover = false; _press = false; InvalidateVisual(); base.OnMouseLeave(e); }
        protected override void OnMouseLeftButtonDown(MouseButtonEventArgs e) { _press = true; InvalidateVisual(); CaptureMouse(); base.OnMouseLeftButtonDown(e); }
        protected override void OnMouseLeftButtonUp(MouseButtonEventArgs e)
        {
            _press = false; InvalidateVisual();
            if (IsMouseCaptured) ReleaseMouseCapture();
            if (_onClick != null) _onClick();
            base.OnMouseLeftButtonUp(e);
        }
    }
}