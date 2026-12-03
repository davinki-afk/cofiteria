using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Resources;
using System.Threading;
using System.Xml;

namespace Cofiteria
{
    internal sealed class InterfaceLanguage
    {
        internal readonly string Code;
        internal readonly string Name;
        internal readonly CultureInfo Culture;
        private readonly Lazy<Dictionary<string, string>> strings;

        internal InterfaceLanguage(string code, string name, string culture)
        {
            Code = code;
            Name = name;
            Culture = CultureInfo.GetCultureInfo(culture);
            strings = new Lazy<Dictionary<string, string>>(() => LoadStrings(code));
        }

        internal string Get(string key)
        {
            string value;
            return strings.Value.TryGetValue(key, out value) ? value : null;
        }

        private static Dictionary<string, string> LoadStrings(string code)
        {
            var values = new Dictionary<string, string>(StringComparer.Ordinal);
            string path = Path.Combine(AppDomain.CurrentDomain.BaseDirectory, "lang", code + ".resx");
            var document = new XmlDocument { PreserveWhitespace = true, XmlResolver = null };
            var settings = new XmlReaderSettings { DtdProcessing = DtdProcessing.Prohibit, XmlResolver = null };
            try
            {
                using (XmlReader reader = XmlReader.Create(path, settings))
                    document.Load(reader);
            }
            catch (IOException) { return values; }
            catch (UnauthorizedAccessException) { return values; }
            catch (XmlException) { return values; }

            foreach (XmlElement entry in document.SelectNodes("/root/data[@name]"))
            {
                XmlElement value = entry["value"];
                if (value != null)
                    values[entry.GetAttribute("name")] = value.InnerText;
            }
            return values;
        }

        public override string ToString()
        {
            return Name;
        }
    }

    internal static class Localizer
    {
        private static readonly ResourceManager DefaultStrings =
            new ResourceManager("Cofiteria.lang.en", typeof(Localizer).Assembly);

        internal static readonly InterfaceLanguage English = new InterfaceLanguage("en", "English", "en-US");
        internal static readonly InterfaceLanguage[] Languages =
        {
            English,
            new InterfaceLanguage("ru", "Русский", "ru-RU"),
            new InterfaceLanguage("uk", "Українська", "uk-UA"),
            new InterfaceLanguage("be", "Беларуская", "be-BY"),
            new InterfaceLanguage("kk", "Қазақша", "kk-KZ")
        };

        private static InterfaceLanguage current = English;

        internal static InterfaceLanguage Current { get { return current; } }

        internal static void Initialize(string savedCode)
        {
            current = FindLanguage(savedCode)
                ?? FindLanguage(Thread.CurrentThread.CurrentUICulture.TwoLetterISOLanguageName)
                ?? English;
        }

        internal static InterfaceLanguage FindLanguage(string code)
        {
            return Array.Find(Languages, language => String.Equals(language.Code, code, StringComparison.OrdinalIgnoreCase));
        }

        internal static string Get(string key)
        {
            return Current.Get(key)
                ?? English.Get(key)
                ?? DefaultStrings.GetString(key, CultureInfo.InvariantCulture);
        }

        internal static string Format(string key, params object[] arguments)
        {
            return String.Format(Current.Culture, Get(key), arguments);
        }
    }
}
