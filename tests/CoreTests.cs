using System;
using System.IO;
using System.Linq;
using System.Text;
using LineReader;

public static class CoreTests
{
    static int failed;
    static void Check(string name, Action test)
    {
        try { test(); Console.WriteLine("PASS " + name); }
        catch (Exception ex) { failed++; Console.WriteLine("FAIL " + name + ": " + ex.Message); }
    }
    static void Assert(bool condition, string message) { if (!condition) throw new Exception(message); }
    static ReadingSession Session(string text) { return new ReadingSession(new Chapter { Text = text, Url = "https://www.qidian.com/chapter/1/2/", Title = "Test" }); }
    static double Measure(string text) { return new System.Globalization.StringInfo(text).LengthInTextElements; }
    public static int Main()
    {
        Check("pagination preserves every character and emoji", delegate {
            var s = Session("一二三😀四五六七八九十");
            var seen = new StringBuilder();
            do { var page = s.GetPage(Measure, 4, 2); Assert(Measure(page.Text.Replace("\n", "")) <= 8, "Page exceeds two lines"); seen.Append(page.Text.Replace("\n", "")); } while (s.Next());
            Assert(seen.ToString() == s.Chapter.Text, "Characters were lost or duplicated");
            Assert(!s.Next(), "Last page must not wrap");
        });
        Check("previous returns to preceding page", delegate {
            var s = Session("一二三四五六七八九十");
            s.GetPage(Measure, 3, 1); s.Next(); s.GetPage(Measure, 3, 1);
            Assert(s.Offset == 3, "Wrong next position");
            s.Previous(Measure, 3, 1); Assert(s.Offset == 0, "Wrong previous position");
        });
        Check("reflow keeps the current character offset", delegate {
            var s = Session("一二三四五六七八九十"); s.GetPage(Measure, 3, 1); s.Next();
            s.GetPage(Measure, 2, 2); Assert(s.Offset == 3, "Reflow moved the anchor");
        });
        Check("hide and restore leave playback paused", delegate {
            var s = Session("阅读内容"); s.Restore(); s.SetPlaying(true); Assert(s.IsPlaying, "Should play");
            s.Hide(); Assert(s.IsHidden && !s.IsPlaying, "Hide must pause");
            s.Restore(); Assert(!s.IsHidden && !s.IsPlaying, "Restore must stay paused");
        });
        Check("paragraph breaks and tiny widths always advance", delegate {
            var s = Session("一\n\n二😀"); int steps = 0;
            do { var p = s.GetPage(Measure, 0.1, 1); Assert(p.End > s.Offset, "No progress"); steps++; } while (s.Next() && steps < 20);
            Assert(steps < 20, "Pagination loop");
        });
        Check("native frames support unicode and fragmented reads", delegate {
            var data = new MemoryStream(); FrameIO.Write(data, "{\"text\":\"小说😀\"}"); data.Position = 0;
            Assert(FrameIO.Read(new OneByteStream(data.ToArray())) == "{\"text\":\"小说😀\"}", "Frame corrupted");
            Assert(FrameIO.Read(data) != null, "Expected a frame"); Assert(FrameIO.Read(data) == null, "Expected EOF");
        });
        Check("native frames reject oversized and truncated input", delegate {
            bool rejected = false; try { FrameIO.Read(new MemoryStream(BitConverter.GetBytes(2000000))); } catch (InvalidDataException) { rejected = true; }
            Assert(rejected, "Oversized message accepted");
            rejected = false; try { FrameIO.Read(new MemoryStream(new byte[] { 4, 0, 0, 0, 65 })); } catch (EndOfStreamException) { rejected = true; }
            Assert(rejected, "Truncated message accepted");
        });
        Check("chapter navigation rejects foreign hosts and books", delegate {
            Assert(Chapter.IsAllowedUrl("https://www.qidian.com/chapter/1/2/", "1"), "Valid link rejected");
            Assert(!Chapter.IsAllowedUrl("https://qidian.com.evil.test/chapter/1/2/", "1"), "Foreign host accepted");
            Assert(!Chapter.IsAllowedUrl("https://www.qidian.com/chapter/3/4/", "1"), "Foreign book accepted");
            Assert(!Chapter.IsAllowedUrl("javascript:alert(1)", "1"), "Script link accepted");
        });
        return failed == 0 ? 0 : 1;
    }
    sealed class OneByteStream : MemoryStream
    {
        public OneByteStream(byte[] data) : base(data) { }
        public override int Read(byte[] buffer, int offset, int count) { return base.Read(buffer, offset, Math.Min(1, count)); }
    }
}
