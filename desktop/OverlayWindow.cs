using System;
using System.Globalization;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Media;

namespace LineReader
{
    public sealed class OverlayWindow : Window
    {
        [DllImport("user32.dll", EntryPoint = "GetWindowLong")] static extern int GetWindowLong(IntPtr window, int index);
        [DllImport("user32.dll", EntryPoint = "SetWindowLong")] static extern int SetWindowLong(IntPtr window, int index, int value);
        [StructLayout(LayoutKind.Sequential)] struct Rect { public int Left, Top, Right, Bottom; }
        [StructLayout(LayoutKind.Sequential)] struct MonitorInfo { public int Size; public Rect Monitor, Work; public uint Flags; }
        [DllImport("user32.dll")] static extern bool GetWindowRect(IntPtr window, out Rect rect);
        [DllImport("user32.dll")] static extern IntPtr MonitorFromRect(ref Rect rect, uint flags);
        [DllImport("user32.dll")] static extern bool GetMonitorInfo(IntPtr monitor, ref MonitorInfo info);
        [DllImport("user32.dll")] static extern bool SetWindowPos(IntPtr window, IntPtr insertAfter, int x, int y, int width, int height, uint flags);
        readonly TextBlock text;
        readonly TextBlock hint;
        readonly Border frame;
        readonly ReaderSettings settings;
        bool adjusting;
        public Action PositionChanged;
        public bool Adjusting { get { return adjusting; } }
        public OverlayWindow(ReaderSettings value)
        {
            settings = value;
            Title = "行间正文";
            WindowStyle = WindowStyle.None;
            ResizeMode = ResizeMode.NoResize;
            AllowsTransparency = true;
            Background = Brushes.Transparent;
            Topmost = true;
            ShowInTaskbar = false;
            ShowActivated = false;
            FontFamily = new FontFamily("Microsoft YaHei UI");
            var panel = new StackPanel();
            hint = new TextBlock { Text = "拖动文字位置 · 按调整快捷键完成", FontSize = 12, Foreground = Brushes.DimGray, Margin = new Thickness(0, 0, 0, 5), Visibility = Visibility.Collapsed };
            text = new TextBlock { TextWrapping = TextWrapping.NoWrap, TextTrimming = TextTrimming.None, LineStackingStrategy = LineStackingStrategy.BlockLineHeight };
            panel.Children.Add(hint); panel.Children.Add(text);
            frame = new Border { Padding = new Thickness(12, 8, 12, 8), Child = panel, Background = Brushes.Transparent, BorderThickness = new Thickness(1), BorderBrush = Brushes.Transparent, CornerRadius = new CornerRadius(5) };
            Content = frame;
            SourceInitialized += delegate { ApplyWindowStyle(); };
            IsVisibleChanged += delegate { if (IsVisible) ConstrainToScreen(); };
            Microsoft.Win32.SystemEvents.DisplaySettingsChanged += ScreenChanged;
            Closed += delegate { Microsoft.Win32.SystemEvents.DisplaySettingsChanged -= ScreenChanged; };
            MouseLeftButtonDown += delegate(object sender, MouseButtonEventArgs e) { if (adjusting && e.ButtonState == MouseButtonState.Pressed) { DragMove(); settings.Left = Left; settings.Top = Top; if (PositionChanged != null) PositionChanged(); } };
            ApplySettings();
        }
        public void ApplySettings()
        {
            settings.FontSize = Clamp(settings.FontSize, 10, 40);
            settings.Width = Clamp(settings.Width, 220, 1400);
            settings.Opacity = Clamp(settings.Opacity, 0.15, 1);
            settings.Lines = Math.Max(1, Math.Min(2, settings.Lines));
            Width = settings.Width;
            text.FontSize = settings.FontSize;
            text.LineHeight = settings.FontSize * 1.65;
            text.Height = text.LineHeight * settings.Lines;
            text.Opacity = settings.Opacity;
            try { text.Foreground = new SolidColorBrush((Color)ColorConverter.ConvertFromString(settings.Color)); }
            catch { settings.Color = "#59636F"; text.Foreground = new SolidColorBrush((Color)ColorConverter.ConvertFromString(settings.Color)); }
            if (Double.IsNaN(settings.Left) || Double.IsNaN(settings.Top) || Double.IsInfinity(settings.Left) || Double.IsInfinity(settings.Top)) { settings.Left = SystemParameters.WorkArea.Left + 80; settings.Top = SystemParameters.WorkArea.Bottom - 140; }
            Left = settings.Left; Top = settings.Top;
            UpdateHeight();
            if (IsVisible) ConstrainToScreen();
        }
        void ScreenChanged(object sender, EventArgs e) { Dispatcher.BeginInvoke(new Action(ConstrainToScreen)); }
        void ConstrainToScreen()
        {
            IntPtr handle = new WindowInteropHelper(this).Handle;
            Rect window;
            if (handle == IntPtr.Zero || !GetWindowRect(handle, out window)) return;
            var info = new MonitorInfo { Size = Marshal.SizeOf(typeof(MonitorInfo)) };
            if (!GetMonitorInfo(MonitorFromRect(ref window, 2), ref info)) return;
            int x = Math.Max(info.Work.Left, Math.Min(window.Left, info.Work.Right - (window.Right - window.Left)));
            int y = Math.Max(info.Work.Top, Math.Min(window.Top, info.Work.Bottom - (window.Bottom - window.Top)));
            if (x != window.Left || y != window.Top) SetWindowPos(handle, IntPtr.Zero, x, y, 0, 0, 0x0015);
            settings.Left = Left; settings.Top = Top;
            if (PositionChanged != null) PositionChanged();
        }
        static double Clamp(double number, double min, double max) { return Double.IsNaN(number) || Double.IsInfinity(number) ? min : Math.Max(min, Math.Min(max, number)); }
        public double MeasureText(string value)
        {
            return new FormattedText(value, CultureInfo.CurrentUICulture, FlowDirection.LeftToRight, new Typeface(text.FontFamily, text.FontStyle, text.FontWeight, text.FontStretch), text.FontSize, text.Foreground, VisualTreeHelper.GetDpi(this).PixelsPerDip).WidthIncludingTrailingWhitespace;
        }
        public double ReadingWidth { get { return Math.Max(1, Width - 28); } }
        public void SetText(string value) { text.Text = value; }
        public void SetAdjusting(bool value)
        {
            adjusting = value;
            frame.Background = value ? new SolidColorBrush(Color.FromArgb(235, 241, 245, 249)) : Brushes.Transparent;
            frame.BorderBrush = value ? new SolidColorBrush(Color.FromRgb(120, 149, 168)) : Brushes.Transparent;
            hint.Visibility = value ? Visibility.Visible : Visibility.Collapsed;
            Cursor = value ? Cursors.SizeAll : Cursors.Arrow;
            ApplyWindowStyle(); UpdateHeight();
        }
        void UpdateHeight() { Height = text.Height + 18 + (adjusting ? 23 : 0); }
        void ApplyWindowStyle()
        {
            IntPtr handle = new WindowInteropHelper(this).Handle;
            if (handle == IntPtr.Zero) return;
            int style = GetWindowLong(handle, -20) | 0x80 | 0x08000000;
            style = adjusting ? style & ~0x20 : style | 0x20;
            SetWindowLong(handle, -20, style);
        }
    }
}
