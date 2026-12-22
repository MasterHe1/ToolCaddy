using System;
using System.IO;
using System.Security.Cryptography;
using System.Text;
using System.Threading;
using System.Windows;

namespace ToolCaddy
{
    /// <summary>入口：单实例 + 读配置 + 托盘/热键 + 主窗口。</summary>
    public static class Program
    {
        // 单实例按「配置文件完整路径」区分：同一份配置只跑一个实例（再次启动会唤起已有窗口），
        // 不同目录里的副本、或 --config 指向不同配置时，可以各自独立运行、互不干扰。
        private static string MutexName = "ToolCaddy.SingleInstance.v1";
        private static string ShowEventName = "ToolCaddy.ShowEvent.v1";

        /// <summary>
        /// ★ 单实例用的命名互斥体**必须用静态字段挂住**。
        ///   写成 <c>Main</c> 里的局部变量时，Release 构建下 JIT 认为它「创建之后再没被读过」，
        ///   可能在 Main 还没返回时就被 GC 回收 → 命名互斥体句柄关闭 → 单实例形同虚设
        ///   （实测：同时能跑起两个 ToolCaddy，各自的悬浮球/托盘/热键都活着）。
        /// </summary>
        private static Mutex _single;

        /// <summary>把配置路径归一化后取 SHA-1 前 16 位十六进制，作为实例名的后缀。</summary>
        private static string PathKey(string cfgPath)
        {
            try
            {
                string full = Path.GetFullPath(cfgPath ?? "");
                if (full.EndsWith("\\", StringComparison.Ordinal)) full = full.TrimEnd('\\');
                full = full.ToLowerInvariant();
                using (SHA1 sha = SHA1.Create())
                {
                    byte[] h = sha.ComputeHash(Encoding.UTF8.GetBytes(full));
                    StringBuilder sb = new StringBuilder(16);
                    for (int i = 0; i < 8; i++) sb.Append(h[i].ToString("x2"));
                    return sb.ToString();
                }
            }
            catch { return "default"; }
        }

        [STAThread]
        public static void Main(string[] args)
        {
            string cfgPath = Config.ResolvePath(args);

            string key = PathKey(cfgPath);
            MutexName = "ToolCaddy.SingleInstance.v1." + key;
            ShowEventName = "ToolCaddy.ShowEvent.v1." + key;

            bool created;
            _single = new Mutex(true, MutexName, out created);
            if (!created)
            {
                // 同一份配置已有实例：把它的窗口叫出来，然后退出
                try
                {
                    EventWaitHandle ev = EventWaitHandle.OpenExisting(ShowEventName);
                    ev.Set();
                }
                catch { }
                return;
            }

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
