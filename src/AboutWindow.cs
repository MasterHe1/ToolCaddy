using System;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Imaging;

namespace ToolCaddy
{
    /// <summary>
    /// 「关于 ToolCaddy」对话框 —— 发版用的署名窗口：程序名 / 版本 / 作者 / 邮箱 / 授权摘要。
    ///
    /// ★ 版本号来自 <see cref="MainWindow.AppVersion"/>（单一版本源 = src\AssemblyInfo.cs），
    ///   不在这儿另写一份，免得发版时漏改。
    /// ★ 授权条款的正文在发行包里的「授权说明.txt」（源文件 src\授权说明.txt），
    ///   这个窗口只放摘要 + 一个「查看完整授权说明」的按钮，点开就用记事本打开那个文件。
    /// </summary>
    public class AboutWindow : Window
    {
        /// <summary>授权摘要：每行一条（窗口里逐行渲染）。</summary>
        private static readonly string[] LicenseLines = new string[]
        {
            "个人可以免费下载、安装、使用，无需付费、无需注册。",
            "禁止出售 / 出租 / 捆绑收费分发，或用于对外销售的产品与服务。",
            "如需商业使用，请先联系作者取得书面授权。",
            "请勿删除或篡改作者署名、版本信息与本授权说明。",
        };

        private const string AUTHOR = "Master He";
        private const string EMAIL = "583196090@QQ.COM";

        public AboutWindow(Window owner)
        {
            Owner = owner;
            Title = "关于 ToolCaddy";
            Background = Brushes.White;
            Foreground = Brushes.Black;
            ShowInTaskbar = false;
            ResizeMode = ResizeMode.NoResize;
            WindowStartupLocation = (owner != null && owner.IsVisible)
                ? WindowStartupLocation.CenterOwner        // 主窗口在屏幕上 → 居中于它
                : WindowStartupLocation.CenterScreen;      // 从托盘打开（主窗口藏着）→ 居中于屏幕
            Width = 460;
            SizeToContent = SizeToContent.Height;
            try { FontFamily = new FontFamily("Microsoft YaHei UI"); } catch { }

            Build();
        }

        private void Build()
        {
            StackPanel p = new StackPanel();
            p.Margin = new Thickness(18, 16, 18, 14);

            // ── 头：程序图标 + 名称 / 版本 ──────────────────────────────────
            Grid head = new Grid();
            head.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            head.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });

            Image ic = new Image();
            ic.Source = AppIcon();
            ic.Width = 56;
            ic.Height = 56;
            ic.Margin = new Thickness(0, 0, 12, 0);
            ic.VerticalAlignment = VerticalAlignment.Center;
            Grid.SetColumn(ic, 0);
            head.Children.Add(ic);

            StackPanel names = new StackPanel();
            names.VerticalAlignment = VerticalAlignment.Center;
            TextBlock t1 = Ui.Lbl("ToolCaddy", 21, Ui.C_TITLE);
            t1.FontWeight = FontWeights.Bold;
            names.Children.Add(t1);
            TextBlock t2 = Ui.Lbl("版本 v" + MainWindow.AppVersion() + "   （便携版）", 12.5, Ui.C_TIP);
            t2.Margin = new Thickness(0, 2, 0, 0);
            names.Children.Add(t2);
            Grid.SetColumn(names, 1);
            head.Children.Add(names);
            p.Children.Add(head);

            TextBlock desc = Ui.Lbl("贴边停靠 / 全局热键 / 悬浮球的多按钮快捷启动面板", 12, Ui.C_LABEL);
            desc.Margin = new Thickness(0, 10, 0, 0);
            p.Children.Add(desc);

            // ── 作者 / 邮箱 ────────────────────────────────────────────────
            StackPanel who = new StackPanel();
            who.Margin = new Thickness(0, 10, 0, 0);
            who.Children.Add(Ui.Row("作者：", Ui.Lbl(AUTHOR, 12.5, Ui.C_TITLE), 60));
            who.Children.Add(Ui.Row("邮箱：", Ui.Lbl(EMAIL, 12.5, Ui.C_TITLE), 60));
            p.Children.Add(who);

            // ── 授权摘要 ───────────────────────────────────────────────────
            Border box = new Border();
            box.Background = MainWindow.Brush("#fff7ed");
            box.BorderBrush = MainWindow.Brush("#fed7aa");
            box.BorderThickness = new Thickness(1);
            box.CornerRadius = new CornerRadius(8);
            box.Padding = new Thickness(12, 9, 12, 9);
            box.Margin = new Thickness(0, 8, 0, 0);

            StackPanel lic = new StackPanel();
            TextBlock lh = Ui.Lbl("授权：个人免费使用 · 禁止商业性盈利", 12.5, "#9a3412");
            lh.FontWeight = FontWeights.SemiBold;
            lic.Children.Add(lh);
            for (int i = 0; i < LicenseLines.Length; i++)
            {
                TextBlock li = Ui.Lbl("· " + LicenseLines[i], 11.5, "#7c2d12");
                li.Margin = new Thickness(0, 4, 0, 0);
                lic.Children.Add(li);
            }
            box.Child = lic;
            p.Children.Add(box);

            TextBlock tail = Ui.Lbl("Copyright © 2026 " + AUTHOR + ". All rights reserved.", 11, Ui.C_TIP);
            tail.Margin = new Thickness(0, 10, 0, 0);
            p.Children.Add(tail);

            // ── 底部按钮 ───────────────────────────────────────────────────
            StackPanel btns = new StackPanel();
            btns.Orientation = Orientation.Horizontal;
            btns.HorizontalAlignment = HorizontalAlignment.Right;
            btns.Margin = new Thickness(0, 12, 0, 0);
            btns.Children.Add(Ui.DlgButton("完整授权说明", false, delegate { OpenLicense(); }));
            btns.Children.Add(Ui.DlgButton("复制邮箱", false, delegate { CopyEmail(); }));
            btns.Children.Add(Ui.DlgButton("关闭", true, delegate { Close(); }));
            p.Children.Add(btns);

            Content = p;
        }

        /// <summary>用记事本打开 exe 旁边的「授权说明.txt」（发行包里就有；源码目录里没有时给个提示）。</summary>
        private void OpenLicense()
        {
            string[] names = new string[] { "授权说明.txt", "LICENSE.txt" };
            for (int i = 0; i < names.Length; i++)
            {
                try
                {
                    string dir = System.IO.Path.GetDirectoryName(
                        System.Reflection.Assembly.GetExecutingAssembly().Location);
                    string f = System.IO.Path.Combine(dir, names[i]);
                    if (System.IO.File.Exists(f))
                    {
                        System.Diagnostics.Process.Start(f);
                        return;
                    }
                }
                catch { }
            }
            MessageBox.Show(this, "没有找到「授权说明.txt」。\n\n可在作者邮箱索取：583196090@QQ.COM",
                "关于 ToolCaddy", MessageBoxButton.OK, MessageBoxImage.Information);
        }

        private void CopyEmail()
        {
            try
            {
                Clipboard.SetText(EMAIL);
                MessageBox.Show(this, "作者邮箱已复制到剪贴板：" + EMAIL,
                    "关于 ToolCaddy", MessageBoxButton.OK, MessageBoxImage.Information);
            }
            catch { }
        }

        /// <summary>取 exe 自带的图标（和托盘 / 悬浮球同一个），拿不到就返回 null（Image 留空）。</summary>
        private static ImageSource AppIcon()
        {
            try
            {
                string exe = System.Reflection.Assembly.GetExecutingAssembly().Location;
                if (!System.IO.File.Exists(exe)) return null;
                using (System.Drawing.Icon ico = System.Drawing.Icon.ExtractAssociatedIcon(exe))
                {
                    if (ico == null) return null;
                    return System.Windows.Interop.Imaging.CreateBitmapSourceFromHIcon(
                        ico.Handle, Int32Rect.Empty, BitmapSizeOptions.FromEmptyOptions());
                }
            }
            catch { return null; }
        }
    }
}
