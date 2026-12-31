using System;
using System.Collections.Generic;
using System.Drawing;
using System.Globalization;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Reflection;
using System.Text;
using System.Windows.Forms;

namespace GrimsGhost
{
    /// <summary>
    /// Translations. The English text is the key, and anything without a translation simply stays English.
    /// All languages live in lang\strings.txt (packed small at build time); only the one in use is kept in memory.
    /// Shared with the installer.
    /// </summary>
    static class L
    {
        public static readonly (string Code, string Name)[] Languages =
        {
            ("en", "English"), ("zh", "简体中文"), ("es", "Español"), ("pt", "Português (Brasil)"), ("fr", "Français"),
            ("de", "Deutsch"), ("it", "Italiano"), ("pl", "Polski"), ("ru", "Русский"), ("tr", "Türkçe"),
            ("id", "Bahasa Indonesia"), ("ja", "日本語"), ("ko", "한국어"),
        };

        static Dictionary<string, string> map;   // null = English

        public static string Current { get; private set; } = "en";

        /// <summary>Switches language. "" (or anything unknown) follows the language Windows is shown in.</summary>
        public static void Use(string code)
        {
            if (!Languages.Any(l => l.Code == code)) code = CultureInfo.CurrentUICulture.TwoLetterISOLanguageName;
            if (!Languages.Any(l => l.Code == code)) code = "en";
            if (code == Current) return;
            try { map = code == "en" ? null : Read(code); Current = code; }
            catch { map = null; Current = "en"; }
        }

        /// <summary>Blocks separated by a blank line: the English text, then one "xx[tab]translation" line per language.</summary>
        static Dictionary<string, string> Read(string code)
        {
            var d = new Dictionary<string, string>();
            using (var s = Assembly.GetExecutingAssembly().GetManifestResourceStream("strings.gz"))
            using (var r = new StreamReader(new GZipStream(s, CompressionMode.Decompress), Encoding.UTF8))
            {
                string key = null, line;
                while ((line = r.ReadLine()) != null)
                {
                    if (line.Length == 0) key = null;
                    else if (key == null) key = line.Replace("\\n", "\n");
                    else if (line.Length > 3 && line[2] == '\t' && string.CompareOrdinal(line, 0, code, 0, 2) == 0)
                        d[key] = line.Substring(3).Replace("\\n", "\n");
                }
            }
            return d;
        }

        public static string T(string english)
        {
            var m = map;
            return m != null && english != null && m.TryGetValue(english, out var t) ? t : english;
        }

        /// <summary>A sentence with {0}, {1}… filled in.</summary>
        public static string F(string english, params object[] args)
        {
            try { return string.Format(CultureInfo.InvariantCulture, T(english), args); }
            catch (FormatException) { return string.Format(CultureInfo.InvariantCulture, english, args); }
        }

        /// <summary>
        /// Breaks a long line so it fits a width: at spaces, or between characters in Chinese and Japanese.
        /// (Tick boxes can't wrap by themselves without being cut off.)
        /// </summary>
        public static string Wrap(string s, Font font, int width)
        {
            var sb = new StringBuilder();
            foreach (var para in s.Split('\n'))
            {
                if (sb.Length > 0) sb.Append('\n');
                int start = 0, brk = -1;
                for (int i = 1; i <= para.Length; i++)
                {
                    if (brk > start && TextRenderer.MeasureText(para.Substring(start, i - start).TrimEnd(), font).Width > width)
                    {
                        sb.Append(para.Substring(start, brk - start).TrimEnd()).Append('\n');
                        start = brk;
                    }
                    // may a new line start at i? (never with closing punctuation)
                    if (i < para.Length && para[i] != ' ' && "、。，．）」』！？：；ー…".IndexOf(para[i]) < 0
                        && (para[i - 1] == ' ' || (para[i - 1] >= 0x3000 && para[i - 1] < 0xAC00 && "（「『".IndexOf(para[i - 1]) < 0))) brk = i;
                }
                sb.Append(para.Substring(start));
            }
            return sb.ToString();
        }

        /// <summary>For the browser pages: every translation in use, or null in English.</summary>
        public static IEnumerable<KeyValuePair<string, string>> All => map;
    }
}
