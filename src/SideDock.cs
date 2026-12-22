using System;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Interop;
using System.Windows.Threading;

namespace ToolCaddy
{
    /// <summary>QQ 式侧边停靠 / 自动隐藏（复刻 Python 版 SideDock 语义）。</summary>
    public class SideDock
    {
        public const string LEFT = "left", RIGHT = "right", TOP = "top", BOTTOM = "bottom";

        private const double SNAP_DIST = 18;
        /// <summary>
        /// 收起态窗口留在屏幕外的「细条」宽度（**真实窗口矩形**，不是可见宽度）。
        /// ★ 这里面约 8px 是 Windows 的隐形缩放边框 ⇒ 屏幕内真正**看得见**的只有
        ///   STRIP - 8；原来 STRIP=10 时只剩 2px，几乎看不见（用户要求「边缘隐藏的位置
        ///   更明显的颜色区分」）→ 调到 14（可见约 6px），由主窗口把它画成指示条。
        /// ★ 由配置项 strip_width 驱动（设置 → 外观 可改），故不能再是 const：
        ///   主窗口启动时 / 应用设置后写这里即可全局生效。
        /// </summary>
        public static double STRIP = 14;
        private const int HIDE_DELAY = 700;
        private const int SLIDE_MS = 170;
        private const int POLL_MS = 50;
        private const int SETTLE_MS = 220;
        private const int ARM_DELAY = 900;

        private readonly Window _win;
        private IntPtr _hwnd;

        public string Edge = null;
        private bool _collapsed;
        private POINT _expanded;
        private bool _hasExpanded;
        private POINT _aim;
        private bool _hasAim;
        private bool _armed;
        private double _guardUntil;
        private bool _needEnter;

        private readonly DispatcherTimer _poll = new DispatcherTimer();
        private readonly DispatcherTimer _hide = new DispatcherTimer();
        private readonly DispatcherTimer _settle = new DispatcherTimer();
        private readonly DispatcherTimer _arm = new DispatcherTimer();
        private readonly DispatcherTimer _anim = new DispatcherTimer();

        private POINT _animFrom, _animTo;
        private double _animStart;
        private bool _animating;

        /// <summary>
        /// 滑出 / 滑入动画的起止（true = 开始滑动，false = 滑动结束）。
        /// ★ 为什么需要：窗口是「在**静止的鼠标下面**滑出去」的，按钮会一连串收到
        ///   MouseEnter/Leave、反复做悬停重绘、还会弹 ToolTip，叠加逐帧 SetWindowPos
        ///   → 用户报的「鼠标碰到细条激活主界面时，弹出过程鼠标碰到按钮导致卡顿」。
        ///   主窗口据此在滑动期间临时关掉按钮区的鼠标命中。
        /// </summary>
        public event Action<bool> BusyChanged;
        private bool _busy;

        /// <summary>
        /// 收起 / 展开状态变化（true = 已收起成细条）。主窗口据此显示 / 隐藏边缘指示条
        /// （收起态只有几个像素露在屏幕内，得给个明显颜色的标记，用户才知道往哪碰）。
        /// </summary>
        public event Action<bool> CollapsedChanged;

        private void SetCollapsed(bool v)
        {
            if (_collapsed == v) return;
            _collapsed = v;
            if (CollapsedChanged != null) { try { CollapsedChanged(v); } catch { } }
        }

        private void SetBusy(bool b)
        {
            if (_busy == b) return;
            _busy = b;
            if (BusyChanged != null) { try { BusyChanged(b); } catch { } }
        }

        public SideDock(Window win)
        {
            _win = win;
            _poll.Interval = TimeSpan.FromMilliseconds(POLL_MS);
            _poll.Tick += delegate { OnPoll(); };
            _hide.Interval = TimeSpan.FromMilliseconds(HIDE_DELAY);
            _hide.Tick += delegate { _hide.Stop(); Collapse(); };
            _settle.Interval = TimeSpan.FromMilliseconds(SETTLE_MS);
            _settle.Tick += delegate { OnSettle(); };
            _arm.Interval = TimeSpan.FromMilliseconds(ARM_DELAY);
            _arm.Tick += delegate { _arm.Stop(); Arm(); };
            _anim.Interval = TimeSpan.FromMilliseconds(15);
            _anim.Tick += delegate { AnimTick(); };

            _win.SourceInitialized += delegate(object s, EventArgs e)
            {
                _hwnd = new WindowInteropHelper(_win).Handle;
                DisableAeroSnap();
            };
            _win.LocationChanged += delegate { OnMoved(); };
            _win.SizeChanged += delegate { OnMoved(); };
        }

        private static double NowMs() { return (double)DateTime.UtcNow.Ticks / 10000.0; }

        /// <summary>
        /// ★ 用户要求：**悬浮球与窗口侧边停靠互斥** —— 悬浮球功能打开就关掉侧边停靠，
        ///   悬浮球关掉才支持侧边停靠。关掉时把全部定时器停掉并清空停靠状态，同时
        ///   <see cref="Enabled"/> 给下面每个入口都加一道闸，保证贴边吸附（TrySnap）、
        ///   鼠标离开自动收细条（OnPoll/OnSettle）、细条悬停唤出、贴边收展整套彻底让路。
        /// （旧版用的是 _parked"借用期间暂停"，那套连同 ParkAt/Unpark 已按新交互删掉：
        ///   悬浮球模式下面板不再有"停在哪条边、收成细条"这种状态需要保留。）
        /// </summary>
        public bool Enabled = true;

        public void Start()
        {
            Enabled = true;      // 悬浮球关掉后走这里，重新启用侧边停靠
            _arm.Stop();
            _arm.Start();
            SetBusy(false);      // 兜底：上次动画被中途打断时别把按钮区留在"点不动"状态
        }

        /// <summary>关掉侧边停靠（悬浮球打开时调用，见 <see cref="Start"/> 的反向操作）。</summary>
        public void Disarm()
        {
            Enabled = false;
            _armed = false;
            _poll.Stop(); _settle.Stop(); _hide.Stop(); _anim.Stop(); _arm.Stop();
            _animating = false;
            SetBusy(false);
            SetTopmost(false);
            SetCollapsed(false);     // 顺带撤掉边缘指示色（CollapsedChanged → 主窗口）
            Edge = null;
            _hasExpanded = false;
            _hasAim = false;
            _needEnter = true;
        }

        /// <summary>窗口再次显示时调用：重新要求"鼠标先进入窗口"才允许收起。</summary>
        public void NotifyShown()
        {
            if (_armed)
            {
                _needEnter = true;
                if (!_poll.IsEnabled) _poll.Start();
            }
        }

        /// <summary>是否处于「收起成细条」态（主窗口据此决定热键是"呼出"而非"隐藏"）。</summary>
        public bool Collapsed { get { return _collapsed; } }

        /// <summary>
        /// 从收起态还原到展开位置（供全局热键「呼出」用）。
        /// ★ 与 <see cref="Expand"/> 的区别：**不置顶**（置顶只允许在鼠标悬停弹出期间，
        ///   停靠态必须回普通 z 序）；并顺手重置「需鼠标进入才允许再收起」的门闩。
        /// </summary>
        public void ExpandForShow()
        {
            if (!Enabled || !_collapsed) return;
            SetCollapsed(false);
            SetTopmost(false);
            if (_hasExpanded) MoveTo(_expanded.X, _expanded.Y);
        }

        /// <summary>
        /// 立即收起到细条（供全局热键「弹出」模式超时 / 点到别处时用）。
        /// ★ 贴边停靠态下不能直接 Hide()——那会把整条细条也一起藏掉，用户就再也
        ///   找不到这个面板了；正确的做法是回到「只留一条细条」的停靠收起态。
        /// </summary>
        public void CollapseNow()
        {
            if (!Enabled || Edge == null) return;
            _hide.Stop();
            if (!_collapsed) Collapse();
        }

        /// <summary>用于持久化几何：收起时返回展开态的真实矩形（像素）。</summary>
        public RECT GetRestoreRect()
        {
            if (_collapsed && _hasExpanded) return RectFromExpanded();
            return WinRect();
        }

        /// <summary>由 _expanded（展开位置）+ 当前窗口尺寸拼出的真实矩形。</summary>
        private RECT RectFromExpanded()
        {
            RECT wr = WinRect();
            RECT r = new RECT();
            r.Left = _expanded.X; r.Top = _expanded.Y;
            r.Right = r.Left + wr.Width; r.Bottom = r.Top + wr.Height;
            return r;
        }

        public void PrepareClose()
        {
            _poll.Stop(); _settle.Stop(); _hide.Stop(); _anim.Stop(); _arm.Stop();
            _animating = false;
            SetBusy(false);
            SetTopmost(false);
            if (_collapsed && _hasExpanded) MoveTo(_expanded.X, _expanded.Y);
            SetCollapsed(false);
            Edge = null;
            _hasExpanded = false;
            _hasAim = false;
        }

        private void Arm()
        {
            _armed = true;
            // ★ 启动后必须先等鼠标进过一次窗口才允许自动收起（修复"一启动就消失"）
            _needEnter = true;
            TrySnap();
            _poll.Start();
        }

        private void OnMoved()
        {
            if (!Enabled) return;
            if (_armed && NowMs() >= _guardUntil)
            {
                _settle.Stop();
                _settle.Start();
            }
        }

        private void OnSettle()
        {
            // ★ DispatcherTimer 默认是"重复"的，而 Python 版 _settle 是 setSingleShot(True)：
            //   必须一进来就 Stop，否则 TrySnap 每 220ms 跑一次、每次都 _hide.Stop()，
            //   700ms 的收起定时器永远到不了点 → "贴边永不收起"。
            _settle.Stop();
            if (!Enabled || !_armed || Skip() || _collapsed) return;
            if ((GetAsyncKeyState(0x01) & 0x8000) != 0) { _settle.Start(); return; }
            TrySnap();
        }

        private void OnPoll()
        {
            // ★ Enabled=false（悬浮球模式）：侧边停靠整套是关掉的，这里直接让路。
            if (!Enabled || !_armed || Skip() || Edge == null) return;
            if (_animating) return;
            POINT pos = Cursor();
            RECT wr = WinRect();
            if (_collapsed)
            {
                if (HitStrip(pos)) { _hide.Stop(); Expand(); }
            }
            else if (pos.X >= wr.Left - 4 && pos.X <= wr.Right + 4 && pos.Y >= wr.Top - 4 && pos.Y <= wr.Bottom + 4)
            {
                _needEnter = false;
                _hide.Stop();
            }
            else if (_needEnter)
            {
                _hide.Stop();
            }
            else if (!_hide.IsEnabled)
            {
                _hide.Start();
            }
        }

        private void TrySnap()
        {
            if (!Enabled || _collapsed) return;
            RECT avail = Avail();
            RECT wr = WinRect();
            if (wr.Width <= 0 || wr.Height <= 0) return;
            SetTopmost(false);

            string edge;
            double d = NearestEdge(wr, avail, out edge);

            if (d > SNAP_DIST) { Edge = null; _hasExpanded = false; return; }
            Edge = edge;

            int l = wr.Left, t = wr.Top;
            if (edge == LEFT) l = avail.Left;
            else if (edge == RIGHT) l = avail.Right - wr.Width + 1;
            else if (edge == TOP) t = avail.Top;
            else t = avail.Bottom - wr.Height + 1;

            if (l != wr.Left || t != wr.Top) MoveTo(l, t);
            _expanded = new POINT(l, t);
            _hasExpanded = true;
            _hide.Stop();
        }

        /// <summary>窗口矩形到工作区四条边的最近距离，并给出对应的那条边（d 即该距离）。</summary>
        private static double NearestEdge(RECT wr, RECT avail, out string edge)
        {
            double dl = wr.Left - avail.Left;
            double dr = avail.Right - wr.Right;
            double dt = wr.Top - avail.Top;
            double db = avail.Bottom - wr.Bottom;
            double d = Math.Min(Math.Min(dl, dr), Math.Min(dt, db));
            if (d == dl) edge = LEFT; else if (d == dr) edge = RIGHT; else if (d == dt) edge = TOP; else edge = BOTTOM;
            return d;
        }

        private void Collapse()
        {
            if (!Enabled || Edge == null || _collapsed || Skip()) return;
            RECT avail = Avail();
            RECT wr = WinRect();
            int l = wr.Left, t = wr.Top;
            if (Edge == RIGHT) l = avail.Right - (int)STRIP + 1;
            else if (Edge == LEFT) l = avail.Left - wr.Width + (int)STRIP;
            else if (Edge == BOTTOM) t = avail.Bottom - (int)STRIP + 1;
            else t = avail.Top - wr.Height + (int)STRIP;

            _expanded = new POINT(wr.Left, wr.Top);
            _hasExpanded = true;
            SetCollapsed(true);
            SetTopmost(false);
            SlideTo(l, t);
        }

        private void Expand()
        {
            if (!_collapsed) return;
            SetCollapsed(false);
            SetTopmost(true);
            if (_hasExpanded) SlideTo(_expanded.X, _expanded.Y);
        }

        /// <summary>
        /// 是否碰到「细条」（收起态下的唤出触发区）= **鼠标是否落在窗口真正露在屏幕内的那一截上**。
        /// ★ 为什么不能再用「离屏幕边 N 像素」的固定阈值：原来写 STRIP + 4 = 14px，
        ///   而收起态露在屏幕内的可见部分其实只有 STRIP - 8（隐形缩放边框占了 8px）
        ///   → 鼠标离可见细条还有十几像素就把面板弹出来了（用户报「离屏幕边缘还有很大距离
        ///   就激活了，影响其他界面的操作」）。
        ///   现在直接取**客户区 ∩ 工作区**：触发区永远等于"看得见的那一截"，
        ///   视觉和手感永远一致，边框厚度怎么变都不会跑偏。
        /// </summary>
        private bool HitStrip(POINT pos)
        {
            RECT s = VisibleStrip();
            return pos.X >= s.Left && pos.X < s.Right && pos.Y >= s.Top && pos.Y < s.Bottom;
        }

        /// <summary>
        /// 收起态下窗口**真正露在屏幕内**的那一条（屏幕坐标）。
        /// ★ 收起态露出来的不是窗口矩形的最外沿（那圈是 Windows 隐形缩放边框，看不见），
        ///   而是**客户区靠屏幕内侧的那一边**（LEFT 停靠时 = 客户区最右边，RIGHT 停靠时 = 最左边）。
        ///   所以必须用 GetClientRect + ClientToScreen 取客户区，再与工作区求交。
        /// </summary>
        public RECT VisibleStrip()
        {
            RECT av = Avail();
            RECT r = ClientScreen();
            if (r.Left < av.Left) r.Left = av.Left;
            if (r.Top < av.Top) r.Top = av.Top;
            if (r.Right > av.Right) r.Right = av.Right;
            if (r.Bottom > av.Bottom) r.Bottom = av.Bottom;
            if (r.Right < r.Left) r.Right = r.Left;
            if (r.Bottom < r.Top) r.Bottom = r.Top;
            return r;
        }

        /// <summary>客户区（含标题栏下方全部）在屏幕坐标下的矩形。</summary>
        private RECT ClientScreen()
        {
            RECT out0 = new RECT();
            if (_hwnd == IntPtr.Zero) return out0;
            RECT cr;
            if (!GetClientRect(_hwnd, out cr)) return out0;
            POINT tl = new POINT(0, 0);
            if (!ClientToScreen(_hwnd, ref tl)) return out0;
            out0.Left = tl.X; out0.Top = tl.Y;
            out0.Right = tl.X + (cr.Right - cr.Left);
            out0.Bottom = tl.Y + (cr.Bottom - cr.Top);
            return out0;
        }

        // ── 坐标换算（一律用真实窗口矩形 GetWindowRect）─────────────────────
        private void Guard(int ms) { _guardUntil = NowMs() + ms; }

        public RECT WinRect()
        {
            RECT r = new RECT();
            if (_hwnd != IntPtr.Zero) GetWindowRect(_hwnd, out r);
            return r;
        }

        private RECT Avail()
        {
            MONITORINFO mi = new MONITORINFO();
            mi.cbSize = Marshal.SizeOf(typeof(MONITORINFO));
            IntPtr hmon = MonitorFromWindow(_hwnd, MONITOR_DEFAULTTONEAREST);
            if (hmon != IntPtr.Zero && GetMonitorInfo(hmon, ref mi)) return mi.rcWork;
            RECT r = new RECT();
            r.Left = 0; r.Top = 0;
            r.Right = (int)SystemParameters.PrimaryScreenWidth;
            r.Bottom = (int)SystemParameters.PrimaryScreenHeight;
            return r;
        }

        private void MoveTo(int left, int top)
        {
            Guard(400);
            SetWindowPos(_hwnd, IntPtr.Zero, left, top, 0, 0, SWP_NOSIZE | SWP_NOZORDER | SWP_NOACTIVATE);
            _aim = new POINT(left, top); _hasAim = true;
            Fixup();
        }

        private void SlideTo(int left, int top)
        {
            RECT wr = WinRect();
            if (wr.Left == left && wr.Top == top) { _aim = new POINT(left, top); _hasAim = true; Fixup(); return; }
            _aim = new POINT(left, top); _hasAim = true;
            Guard(SLIDE_MS + 400);
            _animFrom = new POINT(wr.Left, wr.Top);
            _animTo = new POINT(left, top);
            _animStart = NowMs();
            _animating = true;
            _anim.Start();
            SetBusy(true);
        }

        private void AnimTick()
        {
            double t = (NowMs() - _animStart) / SLIDE_MS;
            if (t >= 1.0) t = 1.0;
            // InOutQuad
            double e = t < 0.5 ? 2 * t * t : 1 - Math.Pow(-2 * t + 2, 2) / 2;
            int x = (int)Math.Round(_animFrom.X + (_animTo.X - _animFrom.X) * e);
            int y = (int)Math.Round(_animFrom.Y + (_animTo.Y - _animFrom.Y) * e);
            SetWindowPos(_hwnd, IntPtr.Zero, x, y, 0, 0, SWP_NOSIZE | SWP_NOZORDER | SWP_NOACTIVATE);
            if (t >= 1.0)
            {
                _anim.Stop();
                _animating = false;
                SetBusy(false);
                Fixup();
            }
        }

        private void Fixup()
        {
            if (!_hasAim) return;
            RECT wr = WinRect();
            if (wr.Left == _aim.X && wr.Top == _aim.Y) return;
            Guard(400);
            SetWindowPos(_hwnd, IntPtr.Zero, _aim.X, _aim.Y, 0, 0, SWP_NOSIZE | SWP_NOZORDER | SWP_NOACTIVATE);
        }

        private bool Skip()
        {
            try { return _win.WindowState != WindowState.Normal || !_win.IsVisible; }
            catch { return true; }
        }

        // ── Win32 ───────────────────────────────────────────────────────────
        private void DisableAeroSnap()
        {
            if (_hwnd == IntPtr.Zero) return;
            int style = GetWindowLong(_hwnd, GWL_STYLE);
            style &= ~WS_MAXIMIZEBOX;
            SetWindowLong(_hwnd, GWL_STYLE, style);
            SetWindowPos(_hwnd, IntPtr.Zero, 0, 0, 0, 0,
                SWP_NOMOVE | SWP_NOSIZE | SWP_NOZORDER | SWP_NOACTIVATE | SWP_FRAMECHANGED);
        }

        private bool _isTopmost;
        /// <summary>置顶 / 取消置顶（悬浮球模式下由主窗口直接调用）。</summary>
        public void SetTopmost(bool on)
        {
            if (_hwnd == IntPtr.Zero) return;
            // ★ 已是目标 z 序就直接返回：SetWindowPos 会发 WM_WINDOWPOSCHANGED，WPF 会把它
            //   当 LocationChanged 回灌给 OnMoved → TrySnap → SetTopmost …形成死循环，
            //   每圈都 _hide.Stop() 把 700ms 收起定时器饿死，导致"贴边永不收起"。
            if (on == _isTopmost) return;
            _isTopmost = on;
            Guard(400);                     // 兜底：万一仍产生位置事件，也挡在拖动判定之外
            SetWindowPos(_hwnd, on ? HWND_TOPMOST : HWND_NOTOPMOST, 0, 0, 0, 0,
                SWP_NOMOVE | SWP_NOSIZE | SWP_NOACTIVATE);
        }

        private static POINT Cursor()
        {
            POINT p;
            GetCursorPos(out p);
            return p;
        }

        [StructLayout(LayoutKind.Sequential)]
        public struct POINT { public int X; public int Y; public POINT(int x, int y) { X = x; Y = y; } }

        [StructLayout(LayoutKind.Sequential)]
        public struct RECT { public int Left; public int Top; public int Right; public int Bottom;
            public int Width { get { return Right - Left; } } public int Height { get { return Bottom - Top; } } }

        [StructLayout(LayoutKind.Sequential)]
        private struct MONITORINFO
        {
            public int cbSize;
            public RECT rcMonitor;
            public RECT rcWork;
            public uint dwFlags;
        }

        private const int GWL_STYLE = -16;
        private const int WS_MAXIMIZEBOX = 0x00010000;
        private const uint SWP_NOSIZE = 0x0001;
        private const uint SWP_NOMOVE = 0x0002;
        private const uint SWP_NOZORDER = 0x0004;
        private const uint SWP_NOACTIVATE = 0x0010;
        private const uint SWP_FRAMECHANGED = 0x0020;
        private const uint MONITOR_DEFAULTTONEAREST = 2;
        private static readonly IntPtr HWND_TOPMOST = new IntPtr(-1);
        private static readonly IntPtr HWND_NOTOPMOST = new IntPtr(-2);

        [DllImport("user32.dll", SetLastError = true)]
        private static extern bool GetWindowRect(IntPtr hWnd, out RECT lpRect);

        [DllImport("user32.dll", SetLastError = true)]
        private static extern bool GetClientRect(IntPtr hWnd, out RECT lpRect);

        [DllImport("user32.dll", SetLastError = true)]
        private static extern bool ClientToScreen(IntPtr hWnd, ref POINT lpPoint);

        [DllImport("user32.dll", SetLastError = true)]
        private static extern bool SetWindowPos(IntPtr hWnd, IntPtr hWndInsertAfter,
            int X, int Y, int cx, int cy, uint uFlags);

        [DllImport("user32.dll")]
        private static extern bool GetCursorPos(out POINT lpPoint);

        [DllImport("user32.dll")]
        private static extern short GetAsyncKeyState(int vKey);

        [DllImport("user32.dll", SetLastError = true)]
        private static extern int GetWindowLong(IntPtr hWnd, int nIndex);

        [DllImport("user32.dll", SetLastError = true)]
        private static extern int SetWindowLong(IntPtr hWnd, int nIndex, int dwNewLong);

        [DllImport("user32.dll")]
        private static extern IntPtr MonitorFromWindow(IntPtr hwnd, uint dwFlags);

        [DllImport("user32.dll", CharSet = CharSet.Auto)]
        private static extern bool GetMonitorInfo(IntPtr hMonitor, ref MONITORINFO lpmi);
    }
}