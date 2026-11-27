using System;
using System.Collections.Generic;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;

namespace LineReader
{
    public sealed class ControlWindow : Window
    {
        readonly ReaderApplication app;
        readonly TextBlock chapter, status, progress;
        readonly Button play, visibility, adjustment;
        readonly Dictionary<string, TextBox> shortcuts = new Dictionary<string, TextBox>();
        readonly Slider position;
        bool settingPosition;
        public ControlWindow(ReaderApplication owner)
        {
            app = owner;
            Title = "行间 · 阅读设置";
            Width = 540; Height = Math.Min(800, SystemParameters.WorkArea.Height - 50);
            MinWidth = 460; MinHeight = 520;
            WindowStartupLocation = WindowStartupLocation.CenterScreen;
            FontFamily = new FontFamily("Microsoft YaHei UI"); FontSize = 13;
            Background = new SolidColorBrush(Color.FromRgb(245, 247, 250));
            Foreground = new SolidColorBrush(Color.FromRgb(37, 55, 71));
            var panel = new StackPanel { Margin = new Thickness(28, 24, 28, 24) };
            Content = new ScrollViewer { Content = panel, VerticalScrollBarVisibility = ScrollBarVisibility.Auto, HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled };
            panel.Children.Add(new TextBlock { Text = "行间", FontSize = 28, FontWeight = FontWeights.SemiBold });
            panel.Children.Add(new TextBlock { Text = "起点章节，留在一两行里", Foreground = Brushes.SlateGray, Margin = new Thickness(0, 4, 0, 22) });
            chapter = new TextBlock { Text = "先在起点正文页面点击扩展的“开始浮窗阅读”", TextWrapping = TextWrapping.Wrap, FontSize = 17, FontWeight = FontWeights.Medium };
            status = new TextBlock { TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 7, 0, 5), Foreground = Brushes.SlateGray };
            progress = new TextBlock { Margin = new Thickness(0, 0, 0, 12), Foreground = Brushes.SlateGray, FontSize = 12 };
            panel.Children.Add(chapter); panel.Children.Add(status); panel.Children.Add(progress);
            var navigation = new WrapPanel();
            navigation.Children.Add(ActionButton("上一段", delegate { app.Previous(); }));
            play = ActionButton("自动阅读", delegate { app.TogglePlaying(); }); navigation.Children.Add(play);
            navigation.Children.Add(ActionButton("下一段", delegate { app.Next(); }));
            panel.Children.Add(navigation);
            var controls = new WrapPanel { Margin = new Thickness(0, 3, 0, 0) };
            visibility = ActionButton("显示正文", delegate { app.ToggleOverlay(); }); controls.Children.Add(visibility);
            adjustment = ActionButton("调整位置", delegate { app.ToggleAdjustment(); }); controls.Children.Add(adjustment);
            controls.Children.Add(ActionButton("回到起点", delegate { app.OpenSource(); }));
            controls.Children.Add(ActionButton("上一章", delegate { app.Navigate(false); }));
            controls.Children.Add(ActionButton("下一章", delegate { app.Navigate(true); }));
            panel.Children.Add(controls);
            position = new Slider { Minimum = 0, Maximum = 1000, IsMoveToPointEnabled = true, Margin = new Thickness(0, 12, 0, 0) };
            position.ValueChanged += delegate { if (!settingPosition) app.Seek(position.Value / 1000); };
            panel.Children.Add(position);
            panel.Children.Add(Section("文字显示"));
            var settings = app.State.Settings;
            panel.Children.Add(SliderRow("字号", settings.FontSize, 10, 40, delegate(double v) { settings.FontSize = v; app.DisplayChanged(); }));
            panel.Children.Add(SliderRow("宽度", settings.Width, 220, 1400, delegate(double v) { settings.Width = v; app.DisplayChanged(); }));
            panel.Children.Add(SliderRow("不透明度", settings.Opacity * 100, 15, 100, delegate(double v) { settings.Opacity = v / 100; app.DisplayChanged(); }));
            var linePanel = new StackPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(0, 6, 0, 8) };
            linePanel.Children.Add(new TextBlock { Text = "显示行数", Width = 110, VerticalAlignment = VerticalAlignment.Center });
            var lines = new ComboBox { Width = 100, ItemsSource = new string[] { "一行", "两行" }, SelectedIndex = settings.Lines - 1 };
            lines.SelectionChanged += delegate { settings.Lines = lines.SelectedIndex + 1; app.DisplayChanged(); };
            linePanel.Children.Add(lines); panel.Children.Add(linePanel);
            var colorPanel = new StackPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(0, 4, 0, 8) };
            colorPanel.Children.Add(new TextBlock { Text = "文字颜色", Width = 110, VerticalAlignment = VerticalAlignment.Center });
            var color = new TextBox { Text = settings.Color, Width = 110, Padding = new Thickness(5) };
            colorPanel.Children.Add(color);
            colorPanel.Children.Add(ActionButton("应用", delegate {
                try { ColorConverter.ConvertFromString(color.Text); settings.Color = color.Text; app.DisplayChanged(); }
                catch { SetStatus("请输入颜色名称或十六进制颜色，例如 #59636F。", true); }
            }));
            panel.Children.Add(colorPanel);
            panel.Children.Add(Section("自动阅读"));
            panel.Children.Add(SliderRow("每分钟字数", settings.CharactersPerMinute, 120, 1200, delegate(double v) { settings.CharactersPerMinute = (int)v; app.DisplayChanged(); }));
            var hotkeyPanel = new StackPanel();
            var labels = new Dictionary<string, string> { { "toggle", "显示 / 隐藏" }, { "next", "下一段" }, { "previous", "上一段" }, { "play", "自动 / 暂停" }, { "adjust", "调整位置" }, { "settings", "阅读设置" } };
            foreach (var entry in labels) {
                var row = new StackPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(0, 5, 0, 0) };
                row.Children.Add(new TextBlock { Text = entry.Value, Width = 110, VerticalAlignment = VerticalAlignment.Center });
                var input = new TextBox { Text = settings.Hotkeys[entry.Key], Width = 240, Padding = new Thickness(6, 4, 6, 4) };
                shortcuts[entry.Key] = input; row.Children.Add(input); hotkeyPanel.Children.Add(row);
            }
            hotkeyPanel.Children.Add(ActionButton("应用快捷键", delegate {
                foreach (var value in shortcuts) settings.Hotkeys[value.Key] = value.Value.Text.Trim();
                app.ApplyHotkeys();
            }));
            panel.Children.Add(new Expander { Header = "快捷键", Content = hotkeyPanel, Margin = new Thickness(0, 15, 0, 0) });
            panel.Children.Add(new TextBlock { Text = "隐藏会暂停自动阅读。关闭本窗口后，可从系统托盘重新打开。", TextWrapping = TextWrapping.Wrap, FontSize = 12, Foreground = Brushes.SlateGray, Margin = new Thickness(0, 20, 0, 0) });
            Closing += delegate(object sender, System.ComponentModel.CancelEventArgs e) { if (!app.Exiting) { e.Cancel = true; Hide(); } };
        }
        static TextBlock Section(string text) { return new TextBlock { Text = text, FontSize = 15, FontWeight = FontWeights.SemiBold, Margin = new Thickness(0, 19, 0, 9) }; }
        static Button ActionButton(string label, Action action)
        {
            var button = new Button { Content = label, Padding = new Thickness(13, 7, 13, 7), Margin = new Thickness(0, 0, 8, 7), MinWidth = 80, Background = Brushes.White, BorderBrush = new SolidColorBrush(Color.FromRgb(204, 215, 224)), BorderThickness = new Thickness(1) };
            button.Click += delegate { action(); };
            return button;
        }
        static FrameworkElement SliderRow(string label, double value, double min, double max, Action<double> changed)
        {
            var grid = new Grid { Margin = new Thickness(0, 6, 0, 7) };
            grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(110) });
            grid.ColumnDefinitions.Add(new ColumnDefinition());
            grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(48) });
            var text = new TextBlock { Text = label, VerticalAlignment = VerticalAlignment.Center };
            var slider = new Slider { Minimum = min, Maximum = max, Value = Math.Max(min, Math.Min(max, value)), TickFrequency = 1, IsSnapToTickEnabled = true, VerticalAlignment = VerticalAlignment.Center };
            var number = new TextBlock { Text = slider.Value.ToString("0"), HorizontalAlignment = HorizontalAlignment.Right, VerticalAlignment = VerticalAlignment.Center };
            Grid.SetColumn(slider, 1); Grid.SetColumn(number, 2);
            grid.Children.Add(text); grid.Children.Add(slider); grid.Children.Add(number);
            slider.ValueChanged += delegate { number.Text = slider.Value.ToString("0"); changed(slider.Value); };
            return grid;
        }
        public void SetStatus(string value, bool error) { status.Text = value; status.Foreground = error ? new SolidColorBrush(Color.FromRgb(162, 61, 49)) : Brushes.SlateGray; }
        public void Update(ReadingSession session, bool visible, bool adjusting)
        {
            chapter.Text = session == null ? "先在起点正文页面点击扩展的“开始浮窗阅读”" : session.Chapter.BookTitle + "  " + session.Chapter.Title;
            progress.Text = session == null ? "" : String.Format("正文 {0} 字符 · 阅读位置 {1:0.0}%", session.Chapter.Text.Length, 100.0 * session.Offset / Math.Max(1, session.Chapter.Text.Length));
            play.Content = session != null && session.IsPlaying ? "暂停阅读" : "自动阅读";
            visibility.Content = visible ? "隐藏正文" : "显示正文";
            adjustment.Content = adjusting ? "完成调整" : "调整位置";
            settingPosition = true;
            position.Value = session == null ? 0 : 1000.0 * session.Offset / Math.Max(1, session.Chapter.Text.Length);
            settingPosition = false;
        }
    }
}
