using System;
using System.Threading;
using System.Windows;

namespace ToolCaddy
{
    /// <summary>入口：单实例 + 读配置 + 托盘/热键 + 主窗口。</summary>
    public static class Program
    {
        private const string MutexName = "ToolCaddy.SingleInstance.v1";
        private const string ShowEventName = "ToolCaddy.ShowEvent.v1";

        /// <summary>
        /// ★ 单实例用的命名互斥体**必须用静态字段挂住**。
        ///   写成 <c>Main</c> 里的局部变量时，Release 构建下 JIT 认为它「创建之后再没被读过」，
        ///   可能在 Main 还没返回时就被 GC 回收 → 命名互斥体句柄关闭 → 单实例形同虚设
        ///   （实测：同时能跑起两个 ToolCaddy，各自的悬浮球/托盘/热键都活着）。
        /// </summary>
        private static Mutex _single;

        [STAThread]
        public static void Main(string[] args)
        {
            bool created;
            _single = new Mutex(true, MutexName, out created);
            if (!created)
            {
                // 已有实例：把它的窗口叫出来，然后退出
                try
                {
                    EventWaitHandle ev = EventWaitHandle.OpenExisting(ShowEventName);
                    ev.Set();
                }
                catch { }
                return;
            }

            string cfgPath = Config.ResolvePath(args);
            Config cfg = Config.Load(cfgPath);

            Application app = new Application();
            app.ShutdownMode = ShutdownMode.OnExplicitShutdown;

            MainWindow win = new MainWindow(cfg);

            // 监听"再来一个实例"的信号 → 显示窗口
            EventWaitHandle show = new EventWaitHandle(false, EventResetMode.AutoReset, ShowEventName);
            Thread t = new Thread(delegate()
            {
                while (true)
                {
                    show.WaitOne();
                    try { win.Dispatcher.BeginInvoke(new Action(win.ShowWindow)); }
                    catch { }
                }
            });
            t.IsBackground = true;
            t.Start();

            app.Run(win);
        }
    }
}