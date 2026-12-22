using System;
using System.Globalization;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;

namespace ToolCaddy
{
    /// <summary>
    /// 对话框共用的小控件与样式工厂。
    ///
    /// 硬约束：本项目的全局样式里有「透明背景」的坑，所有对话框/按钮文字必须是
    /// 深色可读 —— 这里统一用白底 + 深色字，避免出现黑底黑字看不见的情况。
    /// </summary>
    public static class Ui
    {
        public const string C_LABEL = "#475569";
        public const string C_TIP = "#6b7280";
        public const string C_ERR = "#dc2626";
        public const string C_HINT = "#4338ca";
        public const string C_BORDER = "#cbd5e1";
        public const string C_TITLE = "#1e293b";

        public static TextBlock Lbl(string text, double size, string color)
        {
            TextBlock t = new TextBlock();
            t.Text = text;
            t.FontSize = size;
            t.Foreground = MainWindow.Brush(color);
            t.VerticalAlignment = VerticalAlignment.Center;
            t.TextWrapping = TextWrapping.Wrap;
            return t;
        }

        /// <summary>表单行：左侧标签（右对齐固定宽）+ 右侧内容。</summary>
        public static Grid Row(string label, UIElement content, double labelW)
        {
            Grid g = new Grid();
            g.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(labelW) });
            g.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            g.Margin = new Thickness(0, 0, 0, 8);
            if (label != null)
            {
                TextBlock l = Lbl(label, 12, C_LABEL);
                l.HorizontalAlignment = HorizontalAlignment.Right;
                l.Margin = new Thickness(0, 0, 8, 0);
                Grid.SetColumn(l, 0);
                g.Children.Add(l);
            }
            Grid.SetColumn(content, 1);
            g.Children.Add(content);
            return g;
        }

        public static TextBox Input(string text, double size)
        {
            TextBox t = new TextBox();
            t.Text = text ?? "";
            t.FontSize = size;
            t.Foreground = Brushes.Black;
            t.Background = Brushes.White;
            t.BorderBrush = MainWindow.Brush(C_BORDER);
            t.BorderThickness = new Thickness(1.5);
            t.Padding = new Thickness(6, 4, 6, 4);
            t.VerticalContentAlignment = VerticalAlignment.Center;
            return t;
        }

        /// <summary>管理风格的小按钮（白底深字），用于「浏览…」这类。</summary>
        public static Button Small(string text, RoutedEventHandler onClick)
        {
            Button b = new Button();
            b.Content = text;
            b.Height = 26;
            b.MinWidth = 56;
            b.Padding = new Thickness(8, 0, 8, 0);
            b.FontSize = 12;
            b.Foreground = Brushes.Black;
            b.Background = Brushes.White;
            b.BorderBrush = MainWindow.Brush(C_BORDER);
            b.BorderThickness = new Thickness(1);
            b.Margin = new Thickness(6, 0, 0, 0);
            b.Cursor = Cursors.Hand;
            if (onClick != null) b.Click += onClick;
            return b;
        }

        /// <summary>底部主按钮（确定/应用/取消）。</summary>
        public static Button DlgButton(string text, bool primary, RoutedEventHandler onClick)
        {
            Button b = new Button();
            b.Content = text;
            b.Height = 30;
            b.MinWidth = 88;
            b.Padding = new Thickness(12, 0, 12, 0);
            b.FontSize = 13;
            b.FontWeight = FontWeights.SemiBold;
            b.Foreground = Brushes.Black;
            b.Background = primary ? MainWindow.Brush("#ffedd5") : Brushes.White;
            b.BorderBrush = primary ? MainWindow.Brush("#fdba74") : MainWindow.Brush(C_BORDER);
            b.BorderThickness = new Thickness(1);
            b.Margin = new Thickness(8, 0, 0, 0);
            b.Cursor = Cursors.Hand;
            if (onClick != null) b.Click += onClick;
            return b;
        }

        /// <summary>勾选项（深色字，白底对话框里可读）。</summary>
        public static CheckBox Check(string text, bool isChecked)
        {
            CheckBox c = new CheckBox();
            c.Content = text;
            c.IsChecked = isChecked;
            c.FontSize = 12.5;
            c.Foreground = Brushes.Black;
            c.VerticalContentAlignment = VerticalAlignment.Center;
            c.Cursor = Cursors.Hand;
            c.Margin = new Thickness(0, 0, 20, 0);
            return c;
        }

        /// <summary>把窗口刷成白底黑字（盖掉可能继承来的透明底）。</summary>
        public static void WhiteWindow(Window w, double minWidth)
        {
            w.Background = Brushes.White;
            w.Foreground = Brushes.Black;
            w.MinWidth = minWidth;
            w.SizeToContent = SizeToContent.Height;
            w.WindowStartupLocation = WindowStartupLocation.CenterOwner;
            w.ShowInTaskbar = false;
            try { w.FontFamily = new FontFamily("Microsoft YaHei UI"); } catch { }
        }

        /// <summary>给分组加一个浅色标题栏（QGroupBox 的近似）。</summary>
        public static Border Group(string title, UIElement content)
        {
            Border box = new Border();
            box.BorderBrush = MainWindow.Brush("#e2e8f0");
            box.BorderThickness = new Thickness(1);
            box.CornerRadius = new CornerRadius(8);
            box.Padding = new Thickness(10, 8, 10, 8);
            box.Margin = new Thickness(0, 0, 0, 10);
            Grid g = new Grid();
            g.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
            g.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
            if (!string.IsNullOrEmpty(title))
            {
                TextBlock t = Lbl(title, 12, "#334155");
                t.FontWeight = FontWeights.SemiBold;
                t.Margin = new Thickness(0, 0, 0, 6);
                Grid.SetRow(t, 0);
                g.Children.Add(t);
            }
            Grid.SetRow(content, 1);
            g.Children.Add(content);
            box.Child = g;
            return box;
        }
    }

    /// <summary>数值输入框（TextBox + ▲▼），对标 Qt 的 QSpinBox（带范围夹紧）。</summary>
    public class NumBox : Grid
    {
        private readonly TextBox _tb;
        private int _min, _max, _val;
        public event EventHandler Changed;

        public NumBox(int min, int max, int val, double width)
        {
            _min = min; _max = max; _val = Clamp(val);
            Width = width;
            ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });

            _tb = new TextBox();
            _tb.Text = _val.ToString(CultureInfo.InvariantCulture);
            _tb.FontSize = 12;
            _tb.Foreground = Brushes.Black;
            _tb.Background = Brushes.White;
            _tb.BorderBrush = MainWindow.Brush(Ui.C_BORDER);
            _tb.BorderThickness = new Thickness(1.5);
            _tb.Padding = new Thickness(4, 3, 4, 3);
            _tb.VerticalContentAlignment = VerticalAlignment.Center;
            _tb.TextAlignment = TextAlignment.Center;
            _tb.PreviewTextInput += delegate(object s, TextCompositionEventArgs e)
            {
                e.Handled = !IsDigits(e.Text);
            };
            _tb.LostFocus += delegate { Commit(); };
            _tb.KeyDown += delegate(object s, KeyEventArgs e)
            {
                if (e.Key == Key.Enter) Commit();
            };
            Grid.SetColumn(_tb, 0);
            Children.Add(_tb);

            StackPanel sp = new StackPanel();
            sp.Margin = new Thickness(2, 0, 0, 0);
            sp.VerticalAlignment = VerticalAlignment.Center;
            Button up = Arrow("\u25B2", delegate { SetValue(_val + 1); });
            Button dn = Arrow("\u25BC", delegate { SetValue(_val - 1); });
            sp.Children.Add(up);
            sp.Children.Add(dn);
            Grid.SetColumn(sp, 1);
            Children.Add(sp);
        }

        private static Button Arrow(string glyph, Action act)
        {
            Button b = new Button();
            b.Content = glyph;
            b.Width = 18; b.Height = 12;
            b.Padding = new Thickness(0);
            b.FontSize = 7;
            b.Foreground = Brushes.Black;
            b.Background = MainWindow.Brush("#f1f5f9");
            b.BorderBrush = MainWindow.Brush(Ui.C_BORDER);
            b.BorderThickness = new Thickness(1);
            b.Cursor = Cursors.Hand;
            b.Click += delegate { act(); };
            return b;
        }

        private static bool IsDigits(string s)
        {
            for (int i = 0; i < s.Length; i++) if (!char.IsDigit(s[i])) return false;
            return s.Length > 0;
        }

        private int Clamp(int v)
        {
            if (v < _min) return _min;
            if (v > _max) return _max;
            return v;
        }

        public int Value
        {
            get { Commit(); return _val; }
            set { SetValue(value); }
        }

        private void Commit()
        {
            int v;
            if (!int.TryParse(_tb.Text.Trim(), out v)) v = _val;
            v = Clamp(v);
            if (v != _val)
            {
                _val = v;
                _tb.Text = v.ToString(CultureInfo.InvariantCulture);
                if (Changed != null) Changed(this, EventArgs.Empty);
            }
            else
            {
                _tb.Text = _val.ToString(CultureInfo.InvariantCulture);
            }
        }

        private void SetValue(int v)
        {
            v = Clamp(v);
            if (v == _val) { _tb.Text = v.ToString(CultureInfo.InvariantCulture); return; }
            _val = v;
            _tb.Text = v.ToString(CultureInfo.InvariantCulture);
            if (Changed != null) Changed(this, EventArgs.Empty);
        }
    }
}