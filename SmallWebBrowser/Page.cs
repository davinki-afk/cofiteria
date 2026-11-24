using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Net.Mime;
using System.Text;

namespace SmallWebBrowser
{
    internal enum LineStyle { Text, Heading, Subheading, List, Quote, Preformatted }
    internal enum InputKind { None, Gemini, GeminiSecret, Gopher, Spartan }

    internal sealed class Line
    {
        internal readonly string Text;
        internal readonly LineStyle Style;
        internal readonly Uri Link;
        internal readonly bool SpartanPrompt;

        internal Line(string text, LineStyle style = LineStyle.Text, Uri link = null, bool spartanPrompt = false)
        {
            Text = text;
            Style = style;
            Link = link;
            SpartanPrompt = spartanPrompt;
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
            var page = new Page(Address.Home, "New tab");
            page.Lines.Add(new Line("SmallWeb Browser", LineStyle.Heading));
            page.Lines.Add(new Line("Enter an address or open a site."));
            page.Lines.Add(new Line(""));
            page.Lines.Add(new Line("Gemini Project", LineStyle.Text, new Uri("gemini://geminiprotocol.net/")));
            page.Lines.Add(new Line("Floodgap Gopher", LineStyle.Text, new Uri("gopher://gopher.floodgap.com/")));
            page.Lines.Add(new Line("Spartan protocol", LineStyle.Text, new Uri("spartan://spartan.mozz.us/")));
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

        internal static Page Read(Uri origin, string meta, Wire wire, bool privateInput)
        {
            ContentType contentType;
            try { contentType = new ContentType(meta); }
            catch (FormatException error) { throw new IOException("Invalid media type in the response.", error); }
            string type = contentType.MediaType.ToLowerInvariant();
            var page = new Page(origin, origin.Host, type);

            if (!type.StartsWith("text/", StringComparison.Ordinal))
            {
                page.Download = wire.ReadBody(Wire.DownloadLimit);
                page.Lines.Add(new Line("Download", LineStyle.Heading));
                page.Lines.Add(new Line(type + " · " + page.Download.Length.ToString("N0") + " bytes"));
                return page;
            }

            Encoding encoding = Encoding.UTF8;
            if (!String.IsNullOrEmpty(contentType.CharSet))
            {
                try { encoding = Encoding.GetEncoding(contentType.CharSet); }
                catch (ArgumentException error) { throw new IOException("Unsupported text encoding.", error); }
                catch (NotSupportedException error) { throw new IOException("Unsupported text encoding.", error); }
            }
            string text = encoding.GetString(wire.ReadBody(Wire.TextLimit)).TrimStart('\uFEFF');
            if (type == "text/gemini")
            {
                Uri linkBase = privateInput ? new Uri(origin.GetLeftPart(UriPartial.Path)) : origin;
                ReadGemtext(page, linkBase, text, origin.Scheme == "spartan");
            }
            else
            {
                page.Lines.Add(new Line(text, LineStyle.Preformatted));
            }
            page.Cacheable = true;
            return page;
        }

        private static void ReadGemtext(Page page, Uri linkBase, string content, bool spartan)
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
                    else if (line.StartsWith("=>", StringComparison.Ordinal))
                        page.Lines.Add(ReadLink(linkBase, line, false));
                    else if (spartan && line.StartsWith("=:", StringComparison.Ordinal))
                        page.Lines.Add(ReadLink(linkBase, line, true));
                    else if (line.StartsWith("###", StringComparison.Ordinal))
                        page.Lines.Add(new Line(line.Substring(3).TrimStart(), LineStyle.Subheading));
                    else if (line.StartsWith("##", StringComparison.Ordinal))
                        page.Lines.Add(new Line(line.Substring(2).TrimStart(), LineStyle.Subheading));
                    else if (line.StartsWith("#", StringComparison.Ordinal))
                    {
                        string title = line.Substring(1).Trim();
                        page.Lines.Add(new Line(title, LineStyle.Heading));
                        if (!hasTitle && title.Length != 0)
                        {
                            page.Title = title;
                            hasTitle = true;
                        }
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

        private static Line ReadLink(Uri origin, string line, bool spartanPrompt)
        {
            string targetAndLabel = line.Substring(2).Trim();
            int split = targetAndLabel.IndexOfAny(new[] { ' ', '\t' });
            string target = split < 0 ? targetAndLabel : targetAndLabel.Substring(0, split);
            string label = split < 0 ? target : targetAndLabel.Substring(split + 1).TrimStart();
            try
            {
                Uri link = Address.Resolve(origin, target);
                if (spartanPrompt && (link.Scheme != "spartan" || link.Query.Length > 0))
                    return new Line(line);
                return new Line(label, LineStyle.Text, link, spartanPrompt);
            }
            catch (FormatException) { return new Line(line); }
            catch (NotSupportedException) { return new Line(line); }
        }
    }
}
