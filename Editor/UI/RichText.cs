using System.Collections.Generic;
using System.Text;
using System.Text.RegularExpressions;

namespace Tandem
{
    internal struct TextSegment
    {
        public bool Code;
        public string Text;
    }

    internal static class RichText
    {
        static readonly Regex Bold = new Regex(@"\*\*(.+?)\*\*", RegexOptions.Compiled);
        static readonly Regex Inline = new Regex(@"`([^`\n]+)`", RegexOptions.Compiled);
        static readonly Regex Heading = new Regex(@"^#{1,6}\s+(.+)$", RegexOptions.Compiled | RegexOptions.Multiline);
        static readonly Regex Bullet = new Regex(@"^(\s*)[-*]\s+", RegexOptions.Compiled | RegexOptions.Multiline);

        public static string Escape(string text)
        {
            return text.Replace("<", "<​");
        }

        public static List<TextSegment> Split(string text)
        {
            var segments = new List<TextSegment>();
            if (string.IsNullOrEmpty(text)) return segments;
            string[] lines = text.Replace("\r\n", "\n").Split('\n');
            var current = new StringBuilder();
            bool code = false;
            foreach (string line in lines)
            {
                if (line.TrimStart().StartsWith("```"))
                {
                    Flush(segments, current, code);
                    code = !code;
                    continue;
                }
                if (current.Length > 0) current.Append('\n');
                current.Append(line);
            }
            Flush(segments, current, code);
            return segments;
        }

        static void Flush(List<TextSegment> segments, StringBuilder current, bool code)
        {
            string value = current.ToString();
            current.Length = 0;
            if (!code) value = value.Trim('\n');
            if (value.Length == 0) return;
            segments.Add(new TextSegment { Code = code, Text = code ? Escape(value) : Format(value) });
        }

        static string Format(string text)
        {
            string result = Escape(text);
            result = Heading.Replace(result, "<b>$1</b>");
            result = Bullet.Replace(result, "$1• ");
            result = Bold.Replace(result, "<b>$1</b>");
            result = Inline.Replace(result, "<color=#D7A86E>$1</color>");
            return result;
        }
    }
}
