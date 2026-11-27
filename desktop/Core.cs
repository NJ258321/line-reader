using System;
using System.IO;
using System.Text;
using System.Collections.Generic;
using System.Globalization;
using System.Text.RegularExpressions;
using System.Web.Script.Serialization;
using System.Security.Cryptography;
namespace LineReader
{
    public sealed class Chapter
    {
        public string Text = "", Url = "", Title = "", BookTitle = "", BookId = "", ChapterId = "", NextUrl = "", PreviousUrl = "";
        public int ExpectedLength;
        public static bool IsAllowedUrl(string url, string book)
        {
            Uri address;
            if (!Uri.TryCreate(url, UriKind.Absolute, out address) || address.Scheme != "https" || !address.IsDefaultPort || address.UserInfo.Length != 0) return false;
            if (address.Host != "www.qidian.com" && address.Host != "read.qidian.com" && address.Host != "qidian.com") return false;
            var match = Regex.Match(address.AbsolutePath, @"^/chapter/(\d+)/(\d+)/?$");
            return match.Success && (String.IsNullOrEmpty(book) || match.Groups[1].Value == book);
        }
        public static Chapter FromMessage(Dictionary<string, object> message)
        {
            var chapter = new Chapter {
                Url = Json.String(message, "url"), Title = Json.String(message, "title"),
                BookTitle = Json.String(message, "bookTitle"), BookId = Json.String(message, "bookId"),
                ChapterId = Json.String(message, "chapterId"), NextUrl = Json.String(message, "nextUrl"),
                PreviousUrl = Json.String(message, "previousUrl"), ExpectedLength = Json.Int(message, "expectedLength", 0)
            };
            if (!IsAllowedUrl(chapter.Url, chapter.BookId)) throw new InvalidDataException("章节地址无效。");
            var identifiers = Regex.Match(new Uri(chapter.Url).AbsolutePath, @"^/chapter/(\d+)/(\d+)/?$");
            if (identifiers.Groups[1].Value != chapter.BookId || identifiers.Groups[2].Value != chapter.ChapterId) throw new InvalidDataException("章节标识与地址不一致。");
            var parts = new List<string>();
            object raw;
            if (message.TryGetValue("paragraphs", out raw) && raw is System.Collections.IEnumerable) {
                foreach (object item in (System.Collections.IEnumerable)raw) {
                    if (!(item is string)) throw new InvalidDataException("正文格式不正确。");
                    string text = ((string)item).Replace("\r\n", "\n").Trim();
                    if (text.Length != 0) parts.Add(text);
                }
            }
            chapter.Text = String.Join("\n", parts);
            if (chapter.Text.Length == 0 || chapter.Text.Length > 400000) throw new InvalidDataException("正文为空或长度超出范围。");
            if (Regex.IsMatch(chapter.Text, "[\ue000-\uf8ff\ufffd]")) throw new InvalidDataException("正文包含特殊字体编码。");
            if (chapter.ExpectedLength > 100 && Regex.Replace(chapter.Text, @"\s", "").Length < chapter.ExpectedLength * 0.95) throw new InvalidDataException("正文少于网页标注字数，请确认该章节已完整加载。");
            if (!IsAllowedUrl(chapter.NextUrl, chapter.BookId)) chapter.NextUrl = "";
            if (!IsAllowedUrl(chapter.PreviousUrl, chapter.BookId)) chapter.PreviousUrl = "";
            return chapter;
        }
    }
    public sealed class ReadingPage { public string Text = ""; public int End; }
    public sealed class ReadingSession
    {
        public Chapter Chapter;
        public int Offset;
        public bool IsPlaying { get; private set; }
        public bool IsHidden { get; private set; }
        private int pageEnd;
        public ReadingSession(Chapter chapter) { Chapter = chapter; IsHidden = true; }
        public ReadingPage GetPage(Func<string, double> measure, double width, int lines)
        {
            Offset = Math.Max(0, Math.Min(Offset, Chapter.Text.Length));
            var page = PageAt(Offset, measure, Math.Max(0.1, width), Math.Max(1, Math.Min(2, lines)));
            pageEnd = page.End;
            return page;
        }
        private ReadingPage PageAt(int start, Func<string, double> measure, double width, int lines)
        {
            string text = Chapter.Text;
            var output = new List<string>();
            int position = start;
            for (int line = 0; line < lines && position < text.Length; line++) {
                while (position < text.Length && text[position] == '\n') position++;
                int begin = position, previous = position;
                while (position < text.Length && text[position] != '\n') {
                    string element = StringInfo.GetNextTextElement(text, position);
                    if (position > begin && measure(text.Substring(begin, position - begin) + element) > width) break;
                    previous = position;
                    position += element.Length;
                }
                if (position < text.Length && position > begin && "，。！？；：、）》】”’…".IndexOf(text[position]) >= 0 && previous > begin) position = previous;
                if (position > begin) output.Add(text.Substring(begin, position - begin));
                if (position < text.Length && text[position] == '\n') position++;
            }
            return new ReadingPage { End = position, Text = String.Join("\n", output) };
        }
        public bool Next()
        {
            if (pageEnd <= Offset || pageEnd >= Chapter.Text.Length) return false;
            Offset = pageEnd;
            return true;
        }
        public void Previous(Func<string, double> measure, double width, int lines)
        {
            int position = 0, previous = 0;
            while (position < Offset) {
                var page = PageAt(position, measure, Math.Max(0.1, width), Math.Max(1, Math.Min(2, lines)));
                if (page.End >= Offset || page.End <= position) break;
                previous = page.End;
                position = page.End;
            }
            Offset = position < Offset ? position : previous;
        }
        public void SetPlaying(bool value) { IsPlaying = value && !IsHidden && Chapter.Text.Length > 0; }
        public void Hide() { IsHidden = true; IsPlaying = false; }
        public void Restore() { IsHidden = false; IsPlaying = false; }
    }
    public static class FrameIO
    {
        public const int MaxLength = 900000;
        public static void Write(Stream output, string message)
        {
            byte[] bytes = new UTF8Encoding(false, true).GetBytes(message);
            if (bytes.Length > MaxLength) throw new InvalidDataException("Message too large");
            byte[] length = BitConverter.GetBytes(bytes.Length);
            if (!BitConverter.IsLittleEndian) Array.Reverse(length);
            output.Write(length, 0, 4); output.Write(bytes, 0, bytes.Length); output.Flush();
        }
        public static string Read(Stream input)
        {
            byte[] header = new byte[4];
            int first = input.ReadByte();
            if (first < 0) return null;
            header[0] = (byte)first;
            ReadExactly(input, header, 1, 3);
            if (!BitConverter.IsLittleEndian) Array.Reverse(header);
            int count = BitConverter.ToInt32(header, 0);
            if (count < 1 || count > MaxLength) throw new InvalidDataException("Invalid message length");
            byte[] bytes = new byte[count]; ReadExactly(input, bytes, 0, count);
            return new UTF8Encoding(false, true).GetString(bytes);
        }
        private static void ReadExactly(Stream input, byte[] buffer, int offset, int count)
        {
            while (count > 0) {
                int got = input.Read(buffer, offset, count);
                if (got == 0) throw new EndOfStreamException("Incomplete native message");
                offset += got; count -= got;
            }
        }
    }
    public static class Json
    {
        public static string Serialize(object value) { return new JavaScriptSerializer { MaxJsonLength = FrameIO.MaxLength }.Serialize(value); }
        public static Dictionary<string, object> Parse(string value) { return new JavaScriptSerializer { MaxJsonLength = FrameIO.MaxLength, RecursionLimit = 30 }.Deserialize<Dictionary<string, object>>(value); }
        public static string String(Dictionary<string, object> obj, string key) { object value; return obj.TryGetValue(key, out value) && value is string ? (string)value : ""; }
        public static int Int(Dictionary<string, object> obj, string key, int fallback) { object value; int number; return obj.TryGetValue(key, out value) && Int32.TryParse(Convert.ToString(value, CultureInfo.InvariantCulture), out number) ? number : fallback; }
    }
    public sealed class ReaderSettings
    {
        public double Left = 150, Top = 150, Width = 620, FontSize = 18, Opacity = 0.85;
        public int Lines = 2, CharactersPerMinute = 420;
        public string Color = "#59636F";
        public Dictionary<string, string> Hotkeys = new Dictionary<string, string> {
            { "toggle", "Ctrl+Alt+Space" }, { "next", "Ctrl+Alt+Right" }, { "previous", "Ctrl+Alt+Left" },
            { "play", "Ctrl+Alt+Shift+P" }, { "adjust", "Ctrl+Alt+M" }, { "settings", "Ctrl+Alt+O" }
        };
    }
    public sealed class SavedState
    {
        public ReaderSettings Settings = new ReaderSettings();
        public Chapter LastChapter;
        public Dictionary<string, int> Positions = new Dictionary<string, int>();
    }
    public static class StateStore
    {
        public static string PathName = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "LineReader", "session.dat");
        public static string LastError = "";
        public static SavedState Load()
        {
            try {
                if (!File.Exists(PathName)) return new SavedState();
                byte[] plain = ProtectedData.Unprotect(File.ReadAllBytes(PathName), null, DataProtectionScope.CurrentUser);
                var data = new JavaScriptSerializer { MaxJsonLength = 1500000 }.Deserialize<SavedState>(Encoding.UTF8.GetString(plain));
                if (data == null || data.Settings == null || data.Positions == null) throw new InvalidDataException();
                return data;
            } catch (Exception ex) { LastError = "读取进度失败，将以默认设置启动。" + ex.Message; return new SavedState(); }
        }
        public static void Save(SavedState value)
        {
            Directory.CreateDirectory(Path.GetDirectoryName(PathName));
            byte[] plain = Encoding.UTF8.GetBytes(new JavaScriptSerializer { MaxJsonLength = 1500000 }.Serialize(value));
            byte[] encrypted = ProtectedData.Protect(plain, null, DataProtectionScope.CurrentUser);
            string temporary = PathName + "." + Guid.NewGuid().ToString("N") + ".tmp";
            try {
                File.WriteAllBytes(temporary, encrypted);
                if (File.Exists(PathName)) File.Replace(temporary, PathName, PathName + ".bak");
                else File.Move(temporary, PathName);
            } finally { if (File.Exists(temporary)) File.Delete(temporary); }
        }
    }
}
