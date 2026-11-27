using System;
using System.Collections.Generic;
using System.IO.Pipes;
using System.Threading;
using System.Windows;
using System.Windows.Interop;
using System.Windows.Threading;

namespace LineReader
{
    public sealed class ReaderApplication : Application
    {
        public SavedState State;
        public ReadingSession Session;
        public bool Exiting;
        OverlayWindow overlay;
        ControlWindow control;
        Hotkeys hotkeys;
        PipeServer server;
        PipePeer activePeer;
        System.Windows.Forms.NotifyIcon tray;
        readonly DispatcherTimer playback = new DispatcherTimer();
        readonly DispatcherTimer saver = new DispatcherTimer();
        readonly DispatcherTimer navigationTimeout = new DispatcherTimer();
        string navigationId = "";
        string hotkeyError = "";
        bool background;

        [STAThread]
        public static int Main(string[] args)
        {
            bool first;
            using (var mutex = new Mutex(true, LocalIdentity.MutexName, out first)) {
                if (!first) {
                    if (Array.IndexOf(args, "--background") < 0) {
                        try { using (var pipe = new NamedPipeClientStream(".", LocalIdentity.PipeName, PipeDirection.InOut)) { pipe.Connect(1500); FrameIO.Write(pipe, Json.Serialize(new { type = "settings", requestId = "second-launch" })); } } catch { }
                    }
                    return 0;
                }
                try { return new ReaderApplication { background = Array.IndexOf(args, "--background") >= 0 }.Run(); }
                finally { mutex.ReleaseMutex(); }
            }
        }
        protected override void OnStartup(StartupEventArgs e)
        {
            base.OnStartup(e);
            ShutdownMode = ShutdownMode.OnExplicitShutdown;
            State = StateStore.Load();
            var defaults = new ReaderSettings();
            if (State.Settings.Hotkeys == null) State.Settings.Hotkeys = defaults.Hotkeys;
            foreach (var item in defaults.Hotkeys) if (!State.Settings.Hotkeys.ContainsKey(item.Key)) State.Settings.Hotkeys.Add(item.Key, item.Value);
            State.Settings.CharactersPerMinute = Math.Max(120, Math.Min(1200, State.Settings.CharactersPerMinute));
            if (State.LastChapter != null && !String.IsNullOrEmpty(State.LastChapter.Text)) {
                Session = new ReadingSession(State.LastChapter);
                int position; if (State.Positions.TryGetValue(Session.Chapter.Url, out position)) Session.Offset = SafeOffset(position, Session.Chapter.Text);
            }
            overlay = new OverlayWindow(State.Settings);
            overlay.PositionChanged = SaveSoon;
            control = new ControlWindow(this);
            MainWindow = control;
            IntPtr handle = new WindowInteropHelper(overlay).EnsureHandle();
            hotkeys = new Hotkeys(handle);
            hotkeys.Invoked = Act;
            ApplyHotkeys();
            saver.Interval = TimeSpan.FromMilliseconds(400);
            saver.Tick += delegate { saver.Stop(); SaveNow(); };
            playback.Tick += delegate { Next(); };
            navigationTimeout.Interval = TimeSpan.FromSeconds(30);
            navigationTimeout.Tick += delegate { navigationTimeout.Stop(); navigationId = ""; Pause(); Status("章节加载超时，请回起点网页检查登录和订阅状态。", true); };
            server = new PipeServer();
            server.Message = delegate(PipePeer peer, Dictionary<string, object> message) { Dispatcher.Invoke(new Action(delegate { Receive(peer, message); })); };
            server.Disconnected = delegate(PipePeer peer) {
                Dispatcher.BeginInvoke(new Action(delegate { if (peer == activePeer) { activePeer = null; navigationId = ""; navigationTimeout.Stop(); Pause(); Status("起点标签页连接已断开，可从扩展重新连接。", true); } }));
            };
            server.Start();
            SetupTray();
            Render();
            if (!String.IsNullOrEmpty(StateStore.LastError)) Status(StateStore.LastError, true);
            else Status("在起点正文页点击扩展的“开始浮窗阅读”。", false);
            if (!background) ShowSettings();
        }
        void SetupTray()
        {
            tray = new System.Windows.Forms.NotifyIcon { Icon = System.Drawing.SystemIcons.Application, Text = "行间阅读", Visible = true };
            var menu = new System.Windows.Forms.ContextMenuStrip();
            menu.Items.Add("显示 / 隐藏正文", null, delegate { ToggleOverlay(); });
            menu.Items.Add("自动 / 暂停阅读", null, delegate { TogglePlaying(); });
            menu.Items.Add("调整位置", null, delegate { ToggleAdjustment(); });
            menu.Items.Add("阅读设置", null, delegate { ShowSettings(); });
            menu.Items.Add("退出", null, delegate { Shutdown(); });
            tray.ContextMenuStrip = menu;
            tray.DoubleClick += delegate { ShowSettings(); };
        }
        public void Act(string action)
        {
            switch (action) {
                case "toggle": ToggleOverlay(); break;
                case "next": if (overlay.IsVisible) Next(); break;
                case "previous": if (overlay.IsVisible) Previous(); break;
                case "play": TogglePlaying(); break;
                case "adjust": ToggleAdjustment(); break;
                case "settings": ShowSettings(); break;
            }
        }
        public void ShowSettings() { control.Show(); control.Activate(); }
        void Status(string message, bool error) { control.SetStatus(message + (hotkeyError.Length == 0 ? "" : "\n" + hotkeyError), error || hotkeyError.Length != 0); }
        void Receive(PipePeer peer, Dictionary<string, object> message)
        {
            string type = Json.String(message, "type");
            if (type == "chapter") {
                bool starting = Json.String(message, "intent") == "start";
                if (!starting && (peer != activePeer || navigationId.Length == 0 || Json.String(message, "navigationId") != navigationId)) {
                    peer.Send(new { type = "ack", ok = false, requestId = Json.String(message, "requestId"), message = "这条章节响应已过期，请重新开始。" }); return;
                }
                var chapter = Chapter.FromMessage(message);
                bool hidden = !starting && Session != null && Session.IsHidden;
                bool playing = !starting && Session != null && Session.IsPlaying && !hidden;
                SaveCurrentPosition();
                Session = new ReadingSession(chapter);
                int offset;
                if (State.Positions.TryGetValue(chapter.Url, out offset)) Session.Offset = SafeOffset(offset, chapter.Text);
                State.LastChapter = chapter;
                activePeer = peer;
                navigationId = ""; navigationTimeout.Stop();
                if (!hidden) { Session.Restore(); overlay.Show(); }
                else overlay.Hide();
                Session.SetPlaying(playing);
                Render(); SaveSoon();
                Status("已连接起点 · 正文已送达", false);
                peer.Send(new { type = "ack", ok = true, requestId = Json.String(message, "requestId"), title = chapter.Title, characters = chapter.Text.Length });
                return;
            }
            if (type == "error") {
                string ticket = Json.String(message, "navigationId");
                if (peer == activePeer && (ticket.Length == 0 || ticket == navigationId)) {
                    navigationId = ""; navigationTimeout.Stop(); Pause(); Status(Json.String(message, "message"), true);
                }
            } else if (type == "settings") ShowSettings();
            else if (type != "ping") throw new System.IO.InvalidDataException("无法识别的请求类型。");
            peer.Send(new { type = "ack", ok = true, requestId = Json.String(message, "requestId"), title = Session == null ? "" : Session.Chapter.Title });
        }
        public void ToggleOverlay()
        {
            if (Session == null) { ShowSettings(); Status("请先从起点扩展发送一章正文。", false); return; }
            if (overlay.IsVisible) {
                Session.Hide(); playback.Stop(); overlay.SetAdjusting(false); overlay.Hide(); control.Hide();
            } else { Session.Restore(); overlay.Show(); }
            Render(); SaveSoon();
        }
        public void ToggleAdjustment()
        {
            if (Session == null) { ShowSettings(); Status("请先连接章节，然后调整浮窗位置。", false); return; }
            Pause();
            if (!overlay.IsVisible) { Session.Restore(); overlay.Show(); }
            overlay.SetAdjusting(!overlay.Adjusting);
            Render(); SaveSoon();
        }
        public void TogglePlaying()
        {
            if (Session == null) { ShowSettings(); return; }
            if (!overlay.IsVisible) { Session.Restore(); overlay.Show(); }
            overlay.SetAdjusting(false);
            Session.SetPlaying(!Session.IsPlaying);
            Render();
        }
        void Pause() { playback.Stop(); if (Session != null) Session.SetPlaying(false); Render(); }
        public void Next()
        {
            if (Session == null || navigationId.Length != 0) return;
            if (!Session.Next()) { Navigate(true); return; }
            Render(); SaveSoon();
        }
        public void Previous()
        {
            if (Session == null || navigationId.Length != 0) return;
            if (Session.Offset == 0) { Navigate(false); return; }
            Session.Previous(overlay.MeasureText, overlay.ReadingWidth, State.Settings.Lines);
            Render(); SaveSoon();
        }
        public void Navigate(bool next)
        {
            if (Session == null || navigationId.Length != 0) return;
            string url = next ? Session.Chapter.NextUrl : Session.Chapter.PreviousUrl;
            if (String.IsNullOrEmpty(url)) { Pause(); Status(next ? "已到当前章节末尾，网页没有提供可用的下一章。" : "网页没有提供可用的上一章。", false); return; }
            if (activePeer == null) { Pause(); Status("请从浏览器扩展重新连接起点标签页。", true); return; }
            playback.Stop();
            navigationId = Guid.NewGuid().ToString("N");
            if (!activePeer.Send(new { type = "navigate", direction = next ? "next" : "previous", url = url, bookId = Session.Chapter.BookId, navigationId = navigationId })) {
                navigationId = ""; Pause(); Status("浏览器连接已断开，请重新连接。", true);
            } else { navigationTimeout.Start(); Status("正在加载起点章节…", false); }
            Render();
        }
        public void OpenSource()
        {
            Pause();
            if (activePeer == null || !activePeer.Send(new { type = "openSource" })) Status("请先从起点页面连接扩展。", true);
        }
        public void Seek(double ratio)
        {
            if (Session == null || navigationId.Length != 0) return;
            Session.Offset = SafeOffset((int)(ratio * Session.Chapter.Text.Length), Session.Chapter.Text);
            Render(); SaveSoon();
        }
        static int SafeOffset(int offset, string text)
        {
            int value = Math.Max(0, Math.Min(offset, Math.Max(0, text.Length - 1)));
            if (value > 0 && Char.IsLowSurrogate(text[value])) value--;
            return value;
        }
        void Render()
        {
            if (overlay == null || control == null) return;
            if (Session != null) {
                var page = Session.GetPage(overlay.MeasureText, overlay.ReadingWidth, State.Settings.Lines);
                overlay.SetText(page.Text);
                if (Session.IsPlaying && navigationId.Length == 0 && overlay.IsVisible) {
                    playback.Interval = TimeSpan.FromSeconds(Math.Max(1, page.Text.Length * 60.0 / State.Settings.CharactersPerMinute + 0.3));
                    playback.Start();
                } else playback.Stop();
            }
            control.Update(Session, overlay.IsVisible, overlay.Adjusting);
        }
        public void DisplayChanged() { overlay.ApplySettings(); Render(); SaveSoon(); }
        public void ApplyHotkeys()
        {
            if (hotkeys == null) return;
            hotkeyError = hotkeys.Register(State.Settings.Hotkeys);
            Status(hotkeyError.Length == 0 ? "快捷键已生效。" : "请调整快捷键设置。", hotkeyError.Length != 0);
            SaveSoon();
        }
        void SaveCurrentPosition()
        {
            if (Session != null) State.Positions[Session.Chapter.Url] = Session.Offset;
            if (State.Positions.Count > 500) {
                string oldest = null; foreach (var item in State.Positions) { oldest = item.Key; break; }
                if (oldest != null) State.Positions.Remove(oldest);
            }
        }
        void SaveSoon() { saver.Stop(); saver.Start(); }
        void SaveNow()
        {
            SaveCurrentPosition();
            try { StateStore.Save(State); }
            catch (Exception ex) { Status("进度保存失败：" + ex.Message, true); }
        }
        protected override void OnExit(ExitEventArgs e)
        {
            Exiting = true;
            saver.Stop(); playback.Stop(); navigationTimeout.Stop();
            SaveNow();
            if (server != null) server.Dispose();
            if (hotkeys != null) hotkeys.Dispose();
            if (tray != null) { tray.Visible = false; tray.Dispose(); }
            base.OnExit(e);
        }
    }
}
