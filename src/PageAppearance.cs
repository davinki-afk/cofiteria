using System;
using System.Drawing;
using System.Globalization;
using System.IO;

namespace Cofiteria
{
    internal sealed class PageAppearance
    {
        internal static readonly PageAppearance Default = new PageAppearance(null, null, null, false, null);
        private static readonly string SettingsPath = Path.Combine(
            Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
            "SmallWebBrowser", "appearance.txt");

        internal readonly string FontFamily;
        internal readonly Color? TextColor;
        internal readonly Color? BackgroundColor;
        internal readonly bool ShowImagesInline;
        internal readonly Color? LinkColor;
        internal readonly string LanguageCode;
        internal readonly CacheLifetime CacheLifetime;

        internal PageAppearance(string fontFamily, Color? textColor, Color? backgroundColor, bool showImagesInline,
            Color? linkColor, string languageCode = null, CacheLifetime cacheLifetime = CacheLifetime.Session)
        {
            FontFamily = fontFamily;
            TextColor = textColor;
            BackgroundColor = backgroundColor;
            ShowImagesInline = showImagesInline;
            LinkColor = linkColor;
            LanguageCode = languageCode;
            CacheLifetime = cacheLifetime;
        }

        internal Color EffectiveLinkColor
        {
            get
            {
                if (LinkColor.HasValue) return LinkColor.Value;
                if (TextColor.HasValue || BackgroundColor.HasValue) return TextColor ?? SystemColors.WindowText;
                return SystemColors.HotTrack;
            }
        }

        internal static PageAppearance Load()
        {
            try
            {
                string[] lines = File.ReadAllLines(SettingsPath);
                if (lines.Length >= 3)
                {
                    string font = lines[0].Trim();
                    return new PageAppearance(font.Length == 0 ? null : font, ParseColor(lines[1]), ParseColor(lines[2]),
                        lines.Length >= 4 && lines[3] == "inline", lines.Length >= 5 ? ParseColor(lines[4]) : null,
                        lines.Length >= 6 ? lines[5].Trim() : null, ParseCacheLifetime(lines));
                }
            }
            catch (IOException) { }
            catch (UnauthorizedAccessException) { }
            return Default;
        }

        internal void Save()
        {
            string directory = Path.GetDirectoryName(SettingsPath);
            Directory.CreateDirectory(directory);
            string temporary = Path.Combine(directory, Guid.NewGuid().ToString("N") + ".tmp");
            try
            {
                File.WriteAllLines(temporary, new[]
                {
                    FontFamily ?? "", FormatColor(TextColor), FormatColor(BackgroundColor),
                    ShowImagesInline ? "inline" : "links", FormatColor(LinkColor), LanguageCode ?? "",
                    ((int)CacheLifetime).ToString(CultureInfo.InvariantCulture)
                });
                if (File.Exists(SettingsPath)) File.Replace(temporary, SettingsPath, null);
                else File.Move(temporary, SettingsPath);
            }
            finally { if (File.Exists(temporary)) File.Delete(temporary); }
        }

        private static CacheLifetime ParseCacheLifetime(string[] lines)
        {
            int minutes;
            if (lines.Length >= 7 &&
                Int32.TryParse(lines[6], NumberStyles.Integer, CultureInfo.InvariantCulture, out minutes) &&
                Enum.IsDefined(typeof(CacheLifetime), minutes))
                return (CacheLifetime)minutes;
            return CacheLifetime.Session;
        }

        private static Color? ParseColor(string text)
        {
            int rgb;
            if (text.Length != 6 || !Int32.TryParse(text, NumberStyles.AllowHexSpecifier, CultureInfo.InvariantCulture, out rgb))
                return null;
            return Color.FromArgb(unchecked((int)0xFF000000) | rgb);
        }

        private static string FormatColor(Color? color)
        {
            return color.HasValue ? (color.Value.ToArgb() & 0xFFFFFF).ToString("X6", CultureInfo.InvariantCulture) : "";
        }
    }
}
