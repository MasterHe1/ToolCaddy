using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Effects;
using System.Windows.Shapes;

namespace ToolCaddy
{
    /// <summary>
    /// 桌面悬浮球（用户需求：界面增加一个悬浮球，可关闭，可缩小到侧边）。
    ///
    /// 行为（v5.9.20 按用户要求改版外观）：
    ///   · **外观**：一颗真正的圆球（用户选定的「方案 C」）—— 把程序图标当**圆形画刷**
    ///     填进圆盘（ImageBrush + UniformToFill ⇒ 方形图标被裁成圆的），
    ///     外加一圈细白边和柔和投影；圆盘本身就是命中区（圆内可点、圆外四个角鼠标穿透）。
    ///   · **悬停反馈**：圆盘轻微放大（1.07）+ 白边加粗 = 「亮环」效果。
    ///   · ★ 用户要求：**鼠标移到球上不弹窗，只有左键单击才弹** —— 悬停只做上面的「亮环」
    ///     视觉反馈，不触发面板；面板的弹出 / 收起走单击（见下面的 <c>FinishDrag(click)</c>）。
    ///   · 面板弹出后多久没操作自动收起，由主窗口按配置（ball_timeout，秒）倒计时。
    ///   · 按住左键拖动 = 移动；松手时若离屏幕边缘很近 → 缩小到侧边（只露半个球贴边）；
    ///   · 单击仍然可用（位移很小才算单击 → 显示 / 隐藏面板），保留老习惯；
    ///   · 右键菜单：打开 / 隐藏面板、缩小到侧边 / 恢复正常大小、关闭悬浮球；
    ///   · 位置与「是否已缩小 / 停在哪个边」记在 GeometryStore（ToolCaddy.json），
    ///     关掉悬浮球则由顶层 ball_enabled 键记住。
    ///
    /// ★★ 拖动「不灵敏」的根因与修法（v5.9.17）：
    ///   旧代码用 <c>e.GetPosition(this)</c> 求位移 —— 而 <c>this</c> 就是正在被移动的窗口本身，
    ///   窗口跟着鼠标走 ⇒ 相对坐标几乎不变 ⇒ 算出来的位移只有真实位移的一半，
    ///   手感就是「拖不动 / 跟不上」。现在改成记录**鼠标在屏幕上的设备像素位置**
    ///   （WinForms Cursor.Position），位移只跟真实光标走，跟窗口自己移动无关。
    /// ★★ 拖动 / 悬停互不打架：拖动期间不做悬停反馈；刚拖完（鼠标还压在球上）也不做，
    ///   等鼠标离开再回来才恢复「亮环」。
    /// </summary>
    public class BallWindow : Window
    {
        /// <summary>球直径（DIP）。</summary>
        private const double BALL = 46;
        /// <summary>窗口四周留给描边 / 投影 / 悬停放大的余量，球因此居中（偏移 = PAD）。</summary>
        private const double PAD = 8;
        /// <summary>松手时球心离屏幕边多近算「要贴过去」。</summary>
        private const double SNAP_EDGE = 26;
        /// <summary>拖动位移小于这个值当作「单击」。</summary>
        private const double CLICK_SLOP = 5;

        private readonly MainWindow _owner;
        private readonly Ellipse _disc;          // 悬浮球本体 = 可见的圆盘（同时也是命中区）
        private readonly ToolTip _tip = new ToolTip();
        private bool _branded;                   // 圆盘里填的是程序图标（决定悬停时是否放大）

        private double _scaleX = 1, _scaleY = 1;
        private double _dragScaleX = 1, _dragScaleY = 1;
        private bool _dragging;
        private bool _moved;
        private bool _justDragged;               // 刚拖完：等鼠标离开再恢复「碰到就弹出」
        private Point _cursorStartDev;           // 按下时鼠标在屏幕上的设备像素位置
        private double _dragLeft, _dragTop;
        private bool _closingForReal;

        /// <summary>停靠缩小时贴的边（null = 正常大小）。取值见 SideDock.LEFT / RIGHT / TOP / BOTTOM。</summary>
        public string ShrinkEdge;

        public bool Shrunk { get { return ShrinkEdge != null; } }

        /// <summary>用户从右键菜单里选了「关闭悬浮球」。</summary>
        public event Action ClosedByUser;

        /// <summary>拖动 / 贴边结束后位置有变（主窗口据此持久化几何）。</summary>
        public event Action Moved2;

        public BallWindow(MainWindow owner, Config cfg)
        {
            _owner = owner;

            // 任务管理器按窗口标题列出子项；不给标题会出现一条只有图标的空白项
            Title = "ToolCaddy 悬浮球";
            WindowStyle = WindowStyle.None;
            ResizeMode = ResizeMode.NoResize;
            AllowsTransparency = true;
            // ★ 球**永远不要抢焦点**：面板自动收起时球又 Show() 一次，若按默认 ShowActivated=true
            //   它会把前台从用户正在用的程序（Excel、浏览器…）抢过来 —— 桌面小工具不该干这事。
            //   球不需要键盘焦点（拖动 / 右键菜单 / 单击都由鼠标消息驱动）。
            ShowActivated = false;
            // ★ 背景留 null（不是 Transparent）→ 只有圆球本身可点，四个角的透明区域鼠标穿透，
            //   不会挡住下面窗口的操作。
            Background = null;
            ShowInTaskbar = false;
            Topmost = true;
            SnapsToDevicePixels = true;
            Width = BALL + PAD * 2;
            Height = BALL + PAD * 2;

            // ── 球体：**可见的圆盘**（方案 C）──────────────────────────────
            // ★ 用户选定的新外观：一颗真正的圆球。做法是把程序图标当**圆形画刷**填进圆盘 ——
            //   ImageBrush 默认 Stretch=Fill，这里用 UniformToFill 让方形图标铺满圆盘，
            //   方形图标的圆角与四个角都落在圆外 ⇒ 自动被裁成一颗干净的圆球。
            // ★ 圆盘本身就是命中区：Fill 非 null 所以圆内可点，圆外四个角仍然鼠标穿透。
            _disc = new Ellipse();
            _disc.Width = BALL;
            _disc.Height = BALL;
            _disc.HorizontalAlignment = HorizontalAlignment.Center;
            _disc.VerticalAlignment = VerticalAlignment.Center;
            _disc.Cursor = Cursors.Hand;
            _disc.RenderTransformOrigin = new Point(0.5, 0.5);   // 悬停放大以圆心为基准
            _disc.MouseLeftButtonDown += OnDiscDown;
            _disc.MouseMove += OnDiscMove;
            _disc.MouseLeftButtonUp += OnDiscUp;
            _disc.MouseRightButtonUp += OnDiscRight;
            _disc.MouseEnter += OnDiscEnter;
            _disc.MouseLeave += OnDiscLeave;
            // ★ 用户要求：把（要添加的）文件 / 文件夹 / 程序 / 链接**拖到悬浮球上**，
            //   就打开「添加按钮」的界面 —— 悬浮球模式下面板平时是收起的，屏幕上只有这颗球，
            //   拖到球上是最顺手的入口。
            // ★ 只给**圆盘**开 AllowDrop（圆盘有 Fill，本就是命中区）：圆外四个角照旧鼠标穿透；
            //   落点判定 / 数据解析 / 后续处理全部复用主界面那一套（见下面 OnDiscDrop）。
            _disc.AllowDrop = true;
            _disc.DragEnter += OnDiscDragEnter;
            _disc.DragOver += OnDiscDragOver;
            _disc.DragLeave += OnDiscDragLeave;
            _disc.Drop += OnDiscDrop;

            // 柔和投影：让圆球在浅色桌面上也「浮」得起来
            DropShadowEffect discShadow = new DropShadowEffect();
            discShadow.BlurRadius = 10;
            discShadow.ShadowDepth = 1;
            discShadow.Direction = 270;
            discShadow.Opacity = 0.5;
            discShadow.Color = Colors.Black;

            // ★ v5.9.20 修：不能只信 MainWindow.Icon —— 实测球跑起来时它拿不到内嵌图标
            //   （Application.GetResourceStream 那条路没解析成功），于是圆盘退化成一块纯橙色，
            //   图标里那个白色靶盘图形整丢了。这里改成**自己从程序集里取内嵌的 toolcaddy_icon.ico**，
            //   这条路是实测一定拿得到的；owner.Icon 只当兜底。
            ImageSource ballIcon = LoadAppIcon();
            if (ballIcon == null && owner != null) ballIcon = owner.Icon;

            Grid root = new Grid();
            if (ballIcon != null)
            {
                ImageBrush fill = new ImageBrush(ballIcon);
                fill.Stretch = Stretch.UniformToFill;     // ★ 方形图标裁成圆盘
                _disc.Fill = fill;
                _disc.Stroke = Brushes.White;             // 细白边 = 圆盘的「亮环」
                _disc.StrokeThickness = 1.5;
                _disc.Effect = discShadow;
                _branded = true;
            }
            else
            {
                // 拿不到图标（理论上不会）：退回主题渐变圆盘 + 字母，至少看得见、点得到
                _disc.Fill = MainWindow.Grad(cfg.App.ActionBg1, cfg.App.ActionBg2);
                _disc.Stroke = MainWindow.Brush("#ffffff");
                _disc.StrokeThickness = 2;
                _disc.Effect = discShadow;
            }
            root.Children.Add(_disc);       // 先放圆盘：可见 + 可点
            if (!_branded)
            {
                // ★ 字母必须**后放**，否则会被圆盘整个盖住（老写法就是先放字母 → 根本看不见）
                TextBlock t = new TextBlock();
                t.Text = "T";                            // ToolCaddy 的首字母（老版写的是 P，没跟着改名）
                t.FontSize = 22;
                t.FontWeight = FontWeights.Bold;
                t.Foreground = Brushes.White;
                t.HorizontalAlignment = HorizontalAlignment.Center;
                t.VerticalAlignment = VerticalAlignment.Center;
                t.IsHitTestVisible = false;               // 字母不挡命中，交给下面的圆盘
                root.Children.Add(t);
            }
            Content = root;

            _tip.Content = "左键单击：显示 / 隐藏面板\n把文件 / 文件夹拖到球上：添加按钮\n拖动：移动；拖到屏幕边缘自动贴边缩小\n右键：关闭悬浮球";
            _tip.PlacementTarget = _disc;
            _disc.ToolTip = _tip;

            SourceInitialized += delegate(object s, EventArgs e) { UpdateScale(); };
            Closing += OnClosing;
            Deactivated += delegate { _tip.IsOpen = false; };
        }

        // ── 拖到球上 = 添加按钮（用户要求）──────────────────────────────────

        private void OnDiscDragEnter(object sender, DragEventArgs e)
        {
            SetDragLook(true);
            // 不给出「接受」光标的话，源端 OLE 会判这个落点无效 → Drop 事件根本不触发
            MainWindow.SetDropEffect(e);
        }

        private void OnDiscDragOver(object sender, DragEventArgs e)
        {
            MainWindow.SetDropEffect(e);
        }

        private void OnDiscDragLeave(object sender, DragEventArgs e)
        {
            SetDragLook(false);
        }

        private void OnDiscDrop(object sender, DragEventArgs e)
        {
            SetDragLook(false);
            e.Handled = true;
            if (_owner == null) return;
            // 数据解析（文件 / 文件夹 / 程序 / 系统项 / 网页链接）复用主界面那套
            List<string> items = MainWindow.DropTargets(e.Data);
            if (items == null || items.Count == 0) return;
            // 后续处理也复用主界面那套：先把面板唤回来，再弹「添加按钮」对话框
            _owner.AcceptDropFromBall(items);
        }

        /// <summary>
        /// 拖到球上时的视觉反馈：白环加粗（球本身就是落点）。
        /// ★ 只动 StrokeThickness —— 不去碰悬停那套缩放状态（_scaleX / _scaleY / RenderTransform），
        ///   免得「拖拽反馈」和「悬停亮环」两个动画互相打架。
        /// </summary>
        private void SetDragLook(bool on)
        {
            try { _disc.StrokeThickness = on ? 4 : (_branded ? 1.5 : 2); }
            catch { }
        }

        /// <summary>
        /// 取程序里内嵌的 toolcaddy_icon.ico（build.ps1 用 /resource:... 打进 exe）。
        /// 选**最大的一帧**：球要缩到 46px，用 256 那帧缩放比 32 那帧干净得多。
        /// ★ 为什么自己取、不直接用 Window.Icon —— 见构造函数里的说明。
        /// </summary>
        private static ImageSource LoadAppIcon()
        {
            try
            {
                using (System.IO.Stream st = System.Reflection.Assembly.GetExecutingAssembly()
                           .GetManifestResourceStream("toolcaddy_icon.ico"))
                {
                    if (st == null) return null;
                    System.Windows.Media.Imaging.IconBitmapDecoder dec =
                        new System.Windows.Media.Imaging.IconBitmapDecoder(st,
                            System.Windows.Media.Imaging.BitmapCreateOptions.PreservePixelFormat,
                            System.Windows.Media.Imaging.BitmapCacheOption.OnLoad);
                    if (dec.Frames.Count == 0) return null;
                    int best = 0;
                    for (int i = 1; i < dec.Frames.Count; i++)
                        if (dec.Frames[i].PixelWidth > dec.Frames[best].PixelWidth) best = i;
                    return dec.Frames[best];
                }
            }
            catch { return null; }
        }

        // ── 位置 / 贴边 ─────────────────────────────────────────────────────

        /// <summary>按记忆恢复位置与贴边状态；没有记忆就放到主屏右侧、垂直略偏上的位置。</summary>
        public void RestoreFrom(GeometryStore geo)
        {
            if (geo != null && geo.BallShrunk && !string.IsNullOrEmpty(geo.BallEdge))
            {
                // ★ 贴边只决定「垂直于那条边」的坐标，**平行方向的位置必须沿用记忆值**：
                //   旧写法先 Left=Top=0 再 ApplyShrink，而 ApplyShrink 对 TOP/BOTTOM 边只改
                //   Top —— 于是贴在上/下边的球每次启动都被扔到屏幕最左边（x=0）：用户把球
                //   拖到右上角，下次启动它却出现在左上角（也正是"边缘隐藏位置失效"的一种）。
                Left = geo.BallX; Top = geo.BallY;
                ShrinkEdge = geo.BallEdge;
                ApplyShrink();
                // 平行方向再夹回工作区：记忆值可能因为换分辨率 / 拔掉显示器而落到屏幕外
                Rect wa = WorkAreaDip();
                if (ShrinkEdge == SideDock.TOP || ShrinkEdge == SideDock.BOTTOM)
                {
                    if (Left < wa.Left) Left = wa.Left;
                    if (Left + Width > wa.Right) Left = wa.Right - Width;
                }
                else
                {
                    if (Top < wa.Top) Top = wa.Top;
                    if (Top + Height > wa.Bottom) Top = wa.Bottom - Height;
                }
                return;
            }
            if (geo != null && geo.BallX >= 0 && geo.BallY >= 0)
            {
                Left = geo.BallX;
                Top = geo.BallY;
            }
            else
            {
                double w = Width, h = Height;
                Rect wa = WorkAreaDip();
                Left = wa.Right - w - 24;
                Top = wa.Top + (wa.Height - h) * 0.28;
            }
            ShrinkEdge = null;
            ClampToWork();
        }

        /// <summary>把窗口挪到「球心正好压在指定边」的位置：球一半露在屏幕内。</summary>
        private void ApplyShrink()
        {
            Rect wa = WorkAreaDip();
            if (ShrinkEdge == SideDock.LEFT) Left = wa.Left - Width / 2;
            else if (ShrinkEdge == SideDock.RIGHT) Left = wa.Right - Width / 2;
            else if (ShrinkEdge == SideDock.TOP) Top = wa.Top - Height / 2;
            else if (ShrinkEdge == SideDock.BOTTOM) Top = wa.Bottom - Height / 2;
        }

        /// <summary>完全放进工作区（不缩小时用）。</summary>
        private void ClampToWork()
        {
            Rect wa = WorkAreaDip();
            if (Left < wa.Left) Left = wa.Left;
            if (Top < wa.Top) Top = wa.Top;
            if (Left + Width > wa.Right) Left = wa.Right - Width;
            if (Top + Height > wa.Bottom) Top = wa.Bottom - Height;
        }

        /// <summary>球窗口自身在屏幕上的矩形（DIP）—— 供主窗口把面板摆在球旁边时定位。</summary>
        public Rect BallRectDip()
        {
            return new Rect(Left, Top, Width, Height);
        }

        /// <summary>球所在显示器的工作区（DIP）。</summary>
        public Rect WorkAreaDip()
        {
            UpdateScale();
            double cx = (Left + Width / 2) * _scaleX;
            double cy = (Top + Height / 2) * _scaleY;
            System.Drawing.Rectangle wa;
            try
            {
                System.Windows.Forms.Screen sc = System.Windows.Forms.Screen.FromPoint(
                    new System.Drawing.Point((int)Math.Round(cx), (int)Math.Round(cy)));
                wa = sc.WorkingArea;
            }
            catch
            {
                return SystemParameters.WorkArea;
            }
            return new Rect(wa.Left / _scaleX, wa.Top / _scaleY, wa.Width / _scaleX, wa.Height / _scaleY);
        }

        private void UpdateScale()
        {
            try
            {
                PresentationSource src = PresentationSource.FromVisual(this);
                if (src != null && src.CompositionTarget != null)
                {
                    Matrix m = src.CompositionTarget.TransformToDevice;
                    if (m.M11 > 0) _scaleX = m.M11;
                    if (m.M22 > 0) _scaleY = m.M22;
                }
            }
            catch { }
        }

        /// <summary>松手：位移大 → 贴边 / 落位；位移小 → 当单击。</summary>
        private void FinishDrag(bool click)
        {
            if (click)
            {
                if (_owner != null) _owner.ToggleVisible();
                return;
            }
            _justDragged = true;
            UpdateScale();
            double bcx = Left + Width / 2;
            double bcy = Top + Height / 2;
            Rect wa = WorkAreaDip();
            double dl = bcx - wa.Left;
            double dr = wa.Right - bcx;
            double dt = bcy - wa.Top;
            double db = wa.Bottom - bcy;
            double d = Math.Min(Math.Min(dl, dr), Math.Min(dt, db));
            if (d <= SNAP_EDGE)
            {
                if (d == dl) ShrinkEdge = SideDock.LEFT;
                else if (d == dr) ShrinkEdge = SideDock.RIGHT;
                else if (d == dt) ShrinkEdge = SideDock.TOP;
                else ShrinkEdge = SideDock.BOTTOM;
                ApplyShrink();
            }
            else
            {
                ShrinkEdge = null;
                ClampToWork();
            }
            if (Moved2 != null) Moved2();
        }

        // ── 鼠标：悬停 ──────────────────────────────────────────────────────

        private void OnDiscEnter(object sender, MouseEventArgs e)
        {
            if (_dragging || _justDragged) return;
            // ★ 悬停反馈（方案 C 的「亮环」）：整颗圆盘轻微放大 + 白边加粗。
            //   放大以圆心为基准（RenderTransformOrigin 已设 0.5,0.5），所以球不会跑偏。
            //   没图标时（退回渐变盘）不做放大，免得那颗兜底球看起来在抖。
            if (_branded)
            {
                _disc.RenderTransform = new ScaleTransform(1.07, 1.07);
                _disc.StrokeThickness = 3.0;
            }
        }

        private void OnDiscLeave(object sender, MouseEventArgs e)
        {
            _justDragged = false;
            if (_dragging) return;
            if (_branded)
            {
                _disc.RenderTransform = null;                  // 还原为不缩放
                _disc.StrokeThickness = 1.5;                   // 白边回到常态粗细
            }
        }

        // ── 鼠标：拖动 ──────────────────────────────────────────────────────

        private void OnDiscDown(object sender, MouseButtonEventArgs e)
        {
            _dragging = true;
            _moved = false;
            System.Drawing.Point cp = System.Windows.Forms.Cursor.Position;
            _cursorStartDev = new Point(cp.X, cp.Y);
            _dragLeft = Left;
            _dragTop = Top;
            // 拖动全程用按下这一刻的缩放系数换算（中途不刷新），保证位移单调、不抖
            UpdateScale();
            _dragScaleX = _scaleX;
            _dragScaleY = _scaleY;
            if (_dragScaleX <= 0) _dragScaleX = 1;
            if (_dragScaleY <= 0) _dragScaleY = 1;
            _tip.IsOpen = false;
            try { _disc.CaptureMouse(); } catch { }
            e.Handled = true;
        }

        private void OnDiscMove(object sender, MouseEventArgs e)
        {
            if (!_dragging) return;
            // ★ 位移取「鼠标在屏幕上的真实位置」之差，与窗口自身移动无关（旧写法按窗口相对坐标
            //   求差，窗口跟着鼠标走 ⇒ 只算出一半位移，用户感觉拖不动）。
            System.Drawing.Point cp = System.Windows.Forms.Cursor.Position;
            double dx = (cp.X - _cursorStartDev.X) / _dragScaleX;
            double dy = (cp.Y - _cursorStartDev.Y) / _dragScaleY;
            if (!_moved && Math.Abs(dx) + Math.Abs(dy) > CLICK_SLOP) _moved = true;
            if (!_moved) return;
            ShrinkEdge = null;          // 一开始拖就脱离贴边态
            Left = _dragLeft + dx;
            Top = _dragTop + dy;
            e.Handled = true;
        }

        private void OnDiscUp(object sender, MouseButtonEventArgs e)
        {
            if (!_dragging) return;
            _dragging = false;
            try { _disc.ReleaseMouseCapture(); } catch { }
            FinishDrag(!_moved);
            e.Handled = true;
        }

        private void OnDiscRight(object sender, MouseButtonEventArgs e)
        {
            if (_dragging) return;
            ContextMenu cm = new ContextMenu();
            MenuItem miOpen = new MenuItem();
            miOpen.Header = "打开 / 隐藏面板";
            miOpen.Click += delegate { if (_owner != null) _owner.ToggleVisible(); };
            MenuItem miShrink = new MenuItem();
            miShrink.Header = Shrunk ? "恢复正常大小" : "缩小到侧边";
            miShrink.Click += delegate
            {
                if (Shrunk) { ShrinkEdge = null; ClampToWork(); }
                else { ShrinkNearestEdge(); }
                if (Moved2 != null) Moved2();
            };
            MenuItem miClose = new MenuItem();
            miClose.Header = "关闭悬浮球";
            miClose.Click += delegate { if (ClosedByUser != null) ClosedByUser(); };

            cm.Items.Add(miOpen);
            cm.Items.Add(miShrink);
            cm.Items.Add(new Separator());
            cm.Items.Add(miClose);
            cm.PlacementTarget = _disc;
            cm.Placement = System.Windows.Controls.Primitives.PlacementMode.MousePoint;
            cm.IsOpen = true;
            e.Handled = true;
        }

        /// <summary>右键「缩小到侧边」：贴到当时最近的那条边。</summary>
        private void ShrinkNearestEdge()
        {
            UpdateScale();
            double bcx = Left + Width / 2;
            double bcy = Top + Height / 2;
            Rect wa = WorkAreaDip();
            double dl = bcx - wa.Left;
            double dr = wa.Right - bcx;
            double dt = bcy - wa.Top;
            double db = wa.Bottom - bcy;
            double d = Math.Min(Math.Min(dl, dr), Math.Min(dt, db));
            if (d == dl) ShrinkEdge = SideDock.LEFT;
            else if (d == dr) ShrinkEdge = SideDock.RIGHT;
            else if (d == dt) ShrinkEdge = SideDock.TOP;
            else ShrinkEdge = SideDock.BOTTOM;
            ApplyShrink();
        }

        /// <summary>供主窗口读回当前状态写进 GeometryStore。</summary>
        public double PosX { get { return double.IsNaN(Left) ? -1 : Left; } }
        public double PosY { get { return double.IsNaN(Top) ? -1 : Top; } }

        /// <summary>真正退出程序时才允许关掉这个窗口（否则 Alt+F4 会把它误关）。</summary>
        public void CloseForReal()
        {
            _closingForReal = true;
            try { Close(); } catch { }
        }

        private void OnClosing(object sender, CancelEventArgs e)
        {
            if (!_closingForReal) e.Cancel = true;
        }
    }
}
