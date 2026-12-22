using System;
using System.Collections.Generic;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;

namespace ToolCaddy
{
    /// <summary>
    /// 轻量输入 / 选择小对话框（不引第三方控件，纯 WPF 拼）。
    ///   · <see cref="Text"/>  —— 单行文本输入（如「新建分类」的名称）
    ///   · <see cref="Pick"/>  —— 可编辑下拉选择（如「更改分类」）
    /// 取消 / 直接关闭窗口都返回 null（调用方据此不做事）。
    /// </summary>
    public static class Prompt
    {
        /// <summary>单行文本输入框；取消返回 null。</summary>
        public static string Text(Window owner, string title, string label, string initial)
        {
            TextBox box = Ui.Input(initial, 12.5);
            box.Width = 260;
            return Show(owner, title, label, box, null);
        }

        /// <summary>可编辑下拉选择；取消返回 null。</summary>
        public static string Pick(Window owner, string title, string label,
                                  List<string> options, string initial)
        {
            ComboBox box = new ComboBox();
            box.IsEditable = true;
            box.FontSize = 12.5;
            box.Height = 28;
            box.Width = 260;
            if (options != null)
                for (int i = 0; i < options.Count; i++) box.Items.Add(options[i]);
            box.Text = initial ?? "";
            return Show(owner, title, label, box, delegate { return box.Text; });
        }

        private static string _result;

        private static string Show(Window owner, string title, string label,
                                   Control input, Func<string> read)
        {
            Window w = new Window();
            w.Title = title;
            Ui.WhiteWindow(w, 300);
            w.Width = 340;
            w.ResizeMode = ResizeMode.NoResize;
            w.Owner = owner;
            // Ui.WhiteWindow 默认 CenterOwner；owner 为 null 时退到屏幕中央
            if (owner == null) w.WindowStartupLocation = WindowStartupLocation.CenterScreen;

            StackPanel root = new StackPanel();
            root.Margin = new Thickness(18, 16, 18, 14);

            TextBlock lb = Ui.Lbl(label, 12.5, Ui.C_LABEL);
            lb.Margin = new Thickness(0, 0, 0, 6);
            root.Children.Add(lb);
            root.Children.Add(input);

            TextBlock err = Ui.Lbl("", 12, Ui.C_ERR);
            err.Margin = new Thickness(0, 6, 0, 0);
            root.Children.Add(err);

            StackPanel bar = new StackPanel();
            bar.Orientation = Orientation.Horizontal;
            bar.HorizontalAlignment = HorizontalAlignment.Right;
            bar.Margin = new Thickness(0, 12, 0, 0);

            Func<string> value = read;
            if (value == null) value = delegate { return ((TextBox)input).Text; };

            Button ok = Ui.DlgButton("确定", true, null);
            Button cancel = Ui.DlgButton("取消", false, null);

            // 读取当前输入值（trim 后为空 → 提示，不关闭）
            Action accept = delegate
            {
                string v = (value() ?? "").Trim();
                if (v.Length == 0) { err.Text = "不能为空"; return; }
                _result = v;
                w.DialogResult = true;
            };
            ok.Click += delegate { accept(); };
            cancel.Click += delegate { w.DialogResult = false; };
            // 回车 = 确定，Esc = 取消
            w.PreviewKeyDown += delegate(object s, KeyEventArgs e)
            {
                if (e.Key == Key.Enter && !(input is TextBox && ((TextBox)input).AcceptsReturn))
                { e.Handled = true; accept(); }
                else if (e.Key == Key.Escape) { e.Handled = true; w.DialogResult = false; }
            };

            bar.Children.Add(cancel);
            bar.Children.Add(ok);
            root.Children.Add(bar);
            w.Content = root;

            _result = null;
            input.Focus();
            if (input is TextBox) ((TextBox)input).SelectAll();
            bool? r = w.ShowDialog();
            return (r == true) ? _result : null;
        }
    }
}
