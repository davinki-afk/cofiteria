using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Net.Mime;
using System.Text;

namespace Cofiteria
{
    internal enum LineStyle { Text, Heading, Subheading, List, Quote, Preformatted }
    internal enum InputKind { None, Query, SecretQuery, Gopher, Spartan }

    internal sealed class Line
    {
        internal readonly string Text;
        internal readonly LineStyle Style;
        internal readonly Uri Link;
        internal readonly bool InputLink;

        internal Line(string text, LineStyle style = LineStyle.Text, Uri link = null, bool inputLink = false)
        {
            Text = text;
            Style = style;
            Link = link;
            InputLink = inputLink;
        }
    }

    internal sealed class Page
    {
        internal Uri Location;
        internal string Title;
        internal string Status;
        internal string Prompt;
        internal InputKind Input;
        internal Uri Redirect;
        internal byte[] Download;
        internal string DownloadName;
        internal bool IsImage;
        internal Lazy<PageImage> ImagePreview;
        internal bool Cacheable;
        internal readonly List<Line> Lines = new List<Line>();

        internal Page(Uri location, string title, string status = "")
        {
            Location = location;
            Title = title;
            Status = status;
        }

        internal static Page Home()
        {
            var page = new Page(Address.Home, Localizer.Get("NewTab"));
            page.Lines.Add(new Line("Cofiteria", LineStyle.Heading));
            page.Lines.Add(new Line(Localizer.Get("HomePrompt")));
            page.Lines.Add(new Line(""));
            page.Lines.Add(new Line(Localizer.Get("GeminiProject"), LineStyle.Text, new Uri("gemini://geminiprotocol.net/")));
            page.Lines.Add(new Line("Floodgap Gopher", LineStyle.Text, new Uri("gopher://gopher.floodgap.com/")));
            page.Lines.Add(new Line(Localizer.Get("SpartanProtocol"), LineStyle.Text, new Uri("spartan://spartan.mozz.us/")));
            page.Lines.Add(new Line("Finger · mozz.us", LineStyle.Text, new Uri("finger://mozz.us/michael")));
            page.Lines.Add(new Line("Text · textprotocol.org", LineStyle.Text, new Uri("text://txt.textprotocol.org/")));
            page.Lines.Add(new Line("Nex · Nightfall City", LineStyle.Text, new Uri("nex://nightfall.city/")));
            return page;
        }

        internal static Page Message(Uri uri, string title, string message)
        {
            var page = new Page(uri, title, title);
            page.Lines.Add(new Line(title, LineStyle.Heading));
            page.Lines.Add(new Line(message));
            return page;
        }

        internal static Page AskForInput(Uri uri, string title, string prompt, InputKind kind)
        {
            Page page = Message(uri, title, prompt);
            page.Input = kind;
            page.Prompt = prompt;
            return page;
        }

        internal void SetDownload(byte[] data, string name, string type = null)
        {
            Download = data;
            DownloadName = name;
            if (IsImage) ImagePreview = new Lazy<PageImage>(() => PageImage.Decode(data));
            Lines.Add(new Line(Localizer.Get("Download"), LineStyle.Heading));
            Lines.Add(new Line(DownloadName));
            Lines.Add(new Line((type == null ? "" : type + " · ") + Localizer.Format("DownloadBytes", Download.Length)));
        }

        internal static Page Read(Uri origin, string meta, Wire wire, bool privateInput, bool imagePreview)
        {
            ContentType contentType;
            try { contentType = new ContentType(meta); }
            catch (FormatException error) { throw new IOException(Localizer.Get("InvalidMediaType"), error); }
            string type = contentType.MediaType.ToLowerInvariant();
            var page = new Page(origin, origin.Host, type) { IsImage = type.StartsWith("image/", StringComparison.Ordinal) };
            if (imagePreview && !page.IsImage) return page;

            if (!type.StartsWith("text/", StringComparison.Ordinal) && type != "application/nex")
            {
                page.SetDownload(wire.ReadBody(imagePreview ? PageImage.PreviewLimit : Wire.DownloadLimit),
                    DownloadFileName.FromResponse(origin, contentType.Parameters["name"], type), type);
                return page;
            }

            Encoding encoding = Encoding.UTF8;
            if (!String.IsNullOrEmpty(contentType.CharSet))
            {
                try { encoding = Encoding.GetEncoding(contentType.CharSet); }
                catch (ArgumentException error) { throw new IOException(Localizer.Get("UnsupportedEncoding"), error); }
                catch (NotSupportedException error) { throw new IOException(Localizer.Get("UnsupportedEncoding"), error); }
            }
            string text = encoding.GetString(wire.ReadBody(Wire.TextLimit)).TrimStart('\uFEFF');
            if (type == "text/gemini" || type == "text/scroll")
            {
                Uri linkBase = privateInput ? new Uri(origin.GetLeftPart(UriPartial.Path)) : origin;
                ReadMarkup(page, linkBase, text, type == "text/scroll");
            }
            else if (type == "application/nex" || (origin.Scheme == "text" && type == "text/plain"))
                ReadTextWithLinks(page, origin, text);
            else
            {
                page.Lines.Add(new Line(text, LineStyle.Preformatted));
            }
            page.Cacheable = true;
            return page;
        }

        private static void ReadTextWithLinks(Page page, Uri origin, string content)
        {
            using (var reader = new StringReader(content))
            {
                string line;
                while ((line = reader.ReadLine()) != null)
                    page.Lines.Add(line.StartsWith("=> ", StringComparison.Ordinal)
                        ? ReadLink(origin, line, false, LineStyle.Preformatted)
                        : new Line(line, LineStyle.Preformatted));
            }
        }

        private static bool IsScrollEscape(string line)
        {
            return line.Length > 1 && line[0] == '\\' &&
                ("*#>".IndexOf(line[1]) >= 0 || line.StartsWith("\\=>", StringComparison.Ordinal) ||
                 line.StartsWith("\\=:", StringComparison.Ordinal) || line.StartsWith("\\```", StringComparison.Ordinal) ||
                 line == "\\---");
        }

        private static void ReadMarkup(Page page, Uri linkBase, string content, bool scroll)
        {
            bool preformatted = false;
            bool hasTitle = false;
            using (var reader = new StringReader(content))
            {
                string line;
                while ((line = reader.ReadLine()) != null)
                {
                    if (line.StartsWith("```", StringComparison.Ordinal))
                    {
                        preformatted = !preformatted;
                        continue;
                    }

                    if (preformatted)
                        page.Lines.Add(new Line(line, LineStyle.Preformatted));
                    else if (scroll && IsScrollEscape(line))
                        page.Lines.Add(new Line(line.Substring(1)));
                    else if (line.StartsWith("=>", StringComparison.Ordinal))
                        page.Lines.Add(ReadLink(linkBase, line, false));
                    else if ((scroll || linkBase.Scheme == "spartan") && line.StartsWith("=:", StringComparison.Ordinal))
                        page.Lines.Add(ReadLink(linkBase, line, true, allowScrollInput: scroll));
                    else if (line.StartsWith("#", StringComparison.Ordinal))
                    {
                        int level = CountPrefix(line, '#', scroll ? 5 : 3);
                        string title = level == 1 ? line.Substring(1).Trim() : line.Substring(level).TrimStart();
                        page.Lines.Add(new Line(title, level == 1 ? LineStyle.Heading : LineStyle.Subheading));
                        if (level == 1 && !hasTitle && title.Length != 0)
                        {
                            page.Title = title;
                            hasTitle = true;
                        }
                    }
                    else if (scroll && line == "---")
                        page.Lines.Add(new Line("⁂"));
                    else if (scroll && line.StartsWith("*", StringComparison.Ordinal))
                    {
                        int depth = CountPrefix(line, '*', 4);
                        page.Lines.Add(depth < line.Length && (line[depth] == ' ' || line[depth] == '\t')
                            ? new Line(new string('\u00a0', (depth - 1) * 2) + "• " + line.Substring(depth + 1), LineStyle.List)
                            : new Line(line));
                    }
                    else if (line.StartsWith("* ", StringComparison.Ordinal))
                        page.Lines.Add(new Line("• " + line.Substring(2), LineStyle.List));
                    else if (line.StartsWith(">", StringComparison.Ordinal))
                        page.Lines.Add(new Line(line.Substring(1).TrimStart(), LineStyle.Quote));
                    else
                        page.Lines.Add(new Line(line));
                }
            }
        }

        private static int CountPrefix(string line, char marker, int maximum)
        {
            int count = 0;
            while (count < maximum && count < line.Length && line[count] == marker) count++;
            return count;
        }

        private static Line ReadLink(Uri origin, string line, bool inputLink, LineStyle style = LineStyle.Text,
            bool allowScrollInput = false)
        {
            string targetAndLabel = line.Substring(2).Trim();
            int split = targetAndLabel.IndexOfAny(new[] { ' ', '\t' });
            string target = split < 0 ? targetAndLabel : targetAndLabel.Substring(0, split);
            string label = split < 0 ? target : targetAndLabel.Substring(split + 1).TrimStart();
            try
            {
                Uri link = Address.Resolve(origin, target);
                if (inputLink && !(link.Scheme == "spartan" && link.Query.Length == 0) &&
                    !(allowScrollInput && link.Scheme == "scroll"))
                    return new Line(line, style);
                return new Line(label, style, link, inputLink);
            }
            catch (FormatException) { return new Line(line, style); }
            catch (NotSupportedException) { return new Line(line, style); }
        }
    }
}
