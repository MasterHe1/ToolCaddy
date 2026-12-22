using System;
using System.Drawing;
using System.IO;
using System.Windows.Forms;
using Microsoft.Win32;

namespace ToolCaddy
{
    /// <summary>开机自启（HKCU Run）。值名固定 ToolCaddy —— 绝不碰 Python 版的 PolarTool。</summary>
    public static class Autostart
    {
        private const string RunKey = @"Software\Microsoft\Windows\CurrentVersion\Run";
        private const string ValueName = "ToolCaddy";

        public static string Command()
        {
            string exe = System.Reflection.Assembly.GetExecutingAssembly().Location;
            return "\"" + exe + "\"";
        }

        public static bool Enabled()
        {
            try
            {
                using (RegistryKey k = Registry.CurrentUser.OpenSubKey(RunKey))
                {
                    if (k == null) return false;
                    object v = k.GetValue(ValueName);
                    return v != null && !string.IsNullOrEmpty(v.ToString());
                }
            }
            catch { return false; }
        }

        public static void Set(bool on)
        {
            try
            {
                using (RegistryKey k = Registry.CurrentUser.CreateSubKey(RunKey))
                {
                    if (k == null) return;
                    if (on) k.SetValue(ValueName, Command());
                    else k.DeleteValue(ValueName, false);
                }
            }
            catch { }
        }
    }

    /// <summary>系统托盘：显示/隐藏、悬浮球开关、开机自启、退出。双击切换窗口。</summary>
    public class Tray : IDisposable
    {
        private readonly NotifyIcon _ni;
        private readonly ToolStripMenuItem _showItem;
        private readonly ToolStripMenuItem _autoItem;
        private readonly ToolStripMenuItem _ballItem;

        public Tray(Action toggle, Action openCfg, Action quit, string tooltip,
                    Action<bool> ballToggle, bool ballChecked, Action about)
        {
            _ni = new NotifyIcon();
            _ni.Text = string.IsNullOrEmpty(tooltip) ? "ToolCaddy" : tooltip;
            try
            {
                string exe = System.Reflection.Assembly.GetExecutingAssembly().Location;
                if (File.Exists(exe)) _ni.Icon = Icon.ExtractAssociatedIcon(exe);
            }
            catch { }
            if (_ni.Icon == null) _ni.Icon = SystemIcons.Application;
            _ni.Visible = true;

            ContextMenuStrip menu = new ContextMenuStrip();
            _showItem = new ToolStripMenuItem("显示 / 隐藏面板");
            _showItem.Click += delegate { if (toggle != null) toggle(); };
            ToolStripMenuItem cfgItem = new ToolStripMenuItem("打开配置文件夹");
            cfgItem.Click += delegate { if (openCfg != null) openCfg(); };
            _ballItem = new ToolStripMenuItem("显示悬浮球");
            _ballItem.CheckOnClick = true;
            _ballItem.Checked = ballChecked;
            _ballItem.Click += delegate { if (ballToggle != null) ballToggle(_ballItem.Checked); };
            _autoItem = new ToolStripMenuItem("开机自启");
            _autoItem.CheckOnClick = true;
            _autoItem.Checked = Autostart.Enabled();
            _autoItem.Click += delegate
            {
                Autostart.Set(_autoItem.Checked);
                _autoItem.Checked = Autostart.Enabled();
            };
            ToolStripMenuItem quitItem = new ToolStripMenuItem("退出");
            quitItem.Click += delegate { if (quit != null) quit(); };
            ToolStripMenuItem aboutItem = new ToolStripMenuItem("关于 ToolCaddy");
            aboutItem.Click += delegate { if (about != null) about(); };

            menu.Items.Add(_showItem);
            menu.Items.Add(_ballItem);
            menu.Items.Add(cfgItem);
            menu.Items.Add(new ToolStripSeparator());
            menu.Items.Add(_autoItem);
            menu.Items.Add(new ToolStripSeparator());
            menu.Items.Add(aboutItem);
            menu.Items.Add(quitItem);
            _ni.ContextMenuStrip = menu;

            _ni.DoubleClick += delegate { if (toggle != null) toggle(); };
        }

        /// <summary>同步「显示悬浮球」勾选态（悬浮球自己关掉时也要把托盘菜单改过来）。</summary>
        public void SetBallChecked(bool on)
        {
            try { if (_ballItem != null) _ballItem.Checked = on; }
            catch { }
        }

        public void Dispose()
        {
            try { _ni.Visible = false; _ni.Dispose(); }
            catch { }
        }
    }
}