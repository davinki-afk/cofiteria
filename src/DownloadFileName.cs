using System;
using System.IO;
using System.Text;
using System.Text.RegularExpressions;

namespace Cofiteria
{
    internal static class DownloadFileName
    {
        private const int MaxFileNameLength = 255;
        private static readonly char[] PathSeparators = { '/', '\\' };
        private static readonly Regex ReservedName = new Regex(@"^(CON|PRN|AUX|NUL|COM[1-9¹²³]|LPT[1-9¹²³])$",
            RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);

        internal static string FromResponse(Uri origin, string responseName, string mediaType)
        {
            string path = Address.Path(origin);
            string urlName = Clean(Uri.UnescapeDataString(path.Substring(path.LastIndexOf('/') + 1)));
            string name = Clean(LastComponent(responseName ?? ""));
            if (name.Length == 0) name = urlName;

            string extension = GetMediaExtension(mediaType);
            if (extension == null) extension = Path.GetExtension(urlName);
            return WithExtension(name, extension);
        }

        internal static string FromGopher(string selector, char type)
        {
            string extension = null;
            switch (type)
            {
                case '4': extension = ".hqx"; break;
                case '6': extension = ".uu"; break;
                case 'g': extension = ".gif"; break;
            }
            return WithExtension(Clean(LastComponent(selector)), extension);
        }

        private static string LastComponent(string path)
        {
            return path.Substring(path.LastIndexOfAny(PathSeparators) + 1);
        }

        private static string Clean(string name)
        {
            var result = new StringBuilder(name.Length);
            foreach (char character in name)
                result.Append(Char.IsControl(character) || "<>:\"/\\|?*".IndexOf(character) >= 0 ? '_' : character);
            return result.ToString().Trim().TrimEnd(' ', '.');
        }

        private static string WithExtension(string name, string fallbackExtension)
        {
            if (name.Length == 0) name = "download";
            string extension = Path.GetExtension(name);
            string stem = name.Substring(0, name.Length - extension.Length);
            if (extension.Length == 0) extension = String.IsNullOrEmpty(fallbackExtension) ? ".bin" : fallbackExtension;
            if (extension.Length >= MaxFileNameLength)
            {
                if (stem.Length == 0) stem = "download";
                extension = ".bin";
            }

            int stemLimit = MaxFileNameLength - extension.Length;
            if (stem.Length > stemLimit)
            {
                if (Char.IsHighSurrogate(stem[stemLimit - 1])) stemLimit--;
                stem = stem.Substring(0, stemLimit).TrimEnd(' ', '.');
                if (stem.Length == 0) stem = "_";
            }

            int firstDot = stem.IndexOf('.');
            string deviceName = firstDot < 0 ? stem : stem.Substring(0, firstDot);
            if (ReservedName.IsMatch(deviceName.TrimEnd(' ')))
                stem = "_" + (stem.Length == stemLimit ? stem.Substring(1) : stem);
            return stem + extension;
        }

        private static string GetMediaExtension(string mediaType)
        {
            switch (mediaType)
            {
                case "application/epub+zip": return ".epub";
                case "application/gzip":
                case "application/x-gzip": return ".gz";
                case "application/json": return ".json";
                case "application/pdf": return ".pdf";
                case "application/vnd.rar":
                case "application/x-rar-compressed": return ".rar";
                case "application/x-7z-compressed": return ".7z";
                case "application/x-bzip2": return ".bz2";
                case "application/x-tar": return ".tar";
                case "application/x-xz": return ".xz";
                case "application/xml": return ".xml";
                case "application/zip": return ".zip";
                case "audio/flac": return ".flac";
                case "audio/mpeg": return ".mp3";
                case "audio/ogg": return ".ogg";
                case "audio/wav":
                case "audio/x-wav": return ".wav";
                case "image/bmp": return ".bmp";
                case "image/gif": return ".gif";
                case "image/jpeg": return ".jpg";
                case "image/png": return ".png";
                case "image/svg+xml": return ".svg";
                case "image/tiff": return ".tif";
                case "image/webp": return ".webp";
                case "video/mp4": return ".mp4";
                case "video/webm": return ".webm";
                default: return null;
            }
        }
    }
}
