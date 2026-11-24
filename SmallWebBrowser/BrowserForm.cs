using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Drawing;
using System.IO;
using System.Text;
using System.Threading;
using System.Windows.Forms;

namespace SmallWebBrowser
{
    internal sealed class BrowserForm : TangoWindow
    {
        private const int ThemeChanged = 0x031A;
        private const int CachedPageLimit = 16;

        private sealed class StatusRenderer : ToolStripSystemRenderer
        {
            protected override void OnRenderToolStripBackground(ToolStripRenderEventArgs e)
            {
                e.Graphics.FillRectangle(SystemBrushes.Control, e.AffectedBounds);
            }

            protected override void OnRenderToolStripBorder(ToolStripRenderEventArgs e) { }
        }

        private sealed class BrowserTab : TabPage
        {
            internal readonly DocumentView View = new DocumentView();
            internal readonly List<Uri> History = new List<Uri>();
            internal readonly Panel Actions = new Panel { Dock = DockStyle.Top, Height = 34, Visible = false };
            internal readonly Button Action = new Button { Left = 8, Top = 4, Width = 118, Height = 25 };
            internal int HistoryIndex;
            internal string AddressText = "";
            internal Page Page;
            internal LoadJob Job;

            internal BrowserTab() : base("New tab")
            {
                BackColor = SystemColors.Window;
                DoubleBuffered = true;
                Controls.Add(View);
                Controls.Add(Actions);
                Actions.Controls.Add(Action);
                History.Add(Address.Home);
            }
        }

        private sealed class LoadJob : IDisposable
        {
            private readonly object gate = new object();
            private readonly CancellationTokenSource source = new CancellationTokenSource();
            private bool disposed;

            internal CancellationToken Token { get { return source.Token; } }

            internal void Cancel()
            {
                lock (gate)
                    if (!disposed) source.Cancel();
            }

            public void Dispose()
            {
                lock (gate)
                {
                    disposed = true;
                    source.Dispose();
                }
            }
        }

        private readonly BrowserTabs tabs = new BrowserTabs();
        private readonly TextBox address = new TextBox
        {
            Anchor = AnchorStyles.Left | AnchorStyles.Right,
            BorderStyle = BorderStyle.None,
            BackColor = SystemColors.Control,
            ForeColor = SystemColors.ControlText,
            Margin = new Padding(5, 2, 4, 2),
            AccessibleName = "Address"
        };
        private readonly StatusStrip status = new StatusStrip
        {
            Renderer = new StatusRenderer(),
            Margin = new Padding(5, 0, 5, 5)
        };
        private readonly ToolStripStatusLabel statusText = new ToolStripStatusLabel { Spring = true, TextAlign = ContentAlignment.MiddleLeft };
        private readonly ToolTip toolbarTips = new ToolTip();
        private readonly Button back;
        private readonly Button forward;
        private readonly Button reload;
        private readonly Button menuButton;
        private readonly Button folder;
        private readonly Button star;
        private readonly List<Uri> bookmarks = new List<Uri>();
        private readonly ContextMenuStrip bookmarkMenu = new ContextMenuStrip { RenderMode = ToolStripRenderMode.System };
        private readonly ContextMenuStrip browserMenu = new ContextMenuStrip { RenderMode = ToolStripRenderMode.System };
        private readonly PageLoader loader = new PageLoader();
        private readonly List<KeyValuePair<string, Page>> pageCache = new List<KeyValuePair<string, Page>>();
        private int cacheGeneration;
        private bool closing;

        internal BrowserForm()
        {
            Text = "SmallWeb Browser";
            ClientSize = new Size(820, 530);
            MinimumSize = new Size(550, 300);
            StartPosition = FormStartPosition.CenterScreen;
            AutoScaleMode = AutoScaleMode.Font;

            var layout = new TableLayoutPanel { ColumnCount = 1, RowCount = 3, Dock = DockStyle.Fill };
            layout.RowStyles.Add(new RowStyle(SizeType.Absolute, ChromeBand.RowHeight));
            layout.RowStyles.Add(new RowStyle(SizeType.Percent, 100));
            layout.RowStyles.Add(new RowStyle(SizeType.AutoSize));
            Controls.Add(layout);

            var toolbar = new ChromeBand { ColumnCount = 6, Dock = DockStyle.Fill };
            for (int column = 0; column < 3; column++)
                toolbar.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute, ChromeBand.ButtonWidth));
            toolbar.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
            toolbar.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute, ChromeBand.ButtonWidth));
            toolbar.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute, ChromeBand.ButtonWidth));

            back = ToolbarButton(toolbar, 0, "Back", BrowserIcons.Back, Border3DSide.Right, () => GoHistory(-1));
            forward = ToolbarButton(toolbar, 1, "Forward", BrowserIcons.Forward, Border3DSide.Right, () => GoHistory(1));
            reload = ToolbarButton(toolbar, 2, "Reload", BrowserIcons.Reload, Border3DSide.Right, ReloadOrStop);
            toolbar.Controls.Add(address, 3, 0);
            ToolbarButton(toolbar, 4, "Go", BrowserIcons.Go, Border3DSide.Left | Border3DSide.Right, GoToAddress);
            menuButton = ToolbarButton(toolbar, 5, "Browser menu", BrowserIcons.Cup, 0, OpenBrowserMenu);
            browserMenu.Items.Add("New tab", null, delegate { AddTab(null, true); });
            browserMenu.Items.Add("Close tab", null, delegate { CloseTab(Selected); });
            browserMenu.Items.Add("Home", null, delegate { Navigate(Selected, Address.Home); });

            var browser = new Panel { Dock = DockStyle.Fill, Margin = Padding.Empty };
            var bookmarkBar = new ChromeBand
            {
                ColumnCount = 3,
                Top = ChromeBand.RowHeight,
                Width = browser.ClientSize.Width,
                Anchor = AnchorStyles.Top | AnchorStyles.Left | AnchorStyles.Right
            };
            bookmarkBar.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute, ChromeBand.ButtonWidth));
            bookmarkBar.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
            bookmarkBar.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute, ChromeBand.ButtonWidth));
            folder = ToolbarButton(bookmarkBar, 0, "Bookmarks", BrowserIcons.Folder, Border3DSide.Right,
                OpenBookmarks);
            star = ToolbarButton(bookmarkBar, 2, "Add bookmark", BrowserIcons.StarEmpty, Border3DSide.Left, ToggleBookmark);
            browser.Controls.Add(tabs);
            // The native tab control reserves the third row above its pages.
            browser.Controls.Add(bookmarkBar);
            bookmarkBar.BringToFront();

            layout.Controls.Add(toolbar, 0, 0);
            layout.Controls.Add(browser, 0, 1);
            layout.Controls.Add(status, 0, 2);
            status.Items.Add(statusText);
            status.SizingGrip = false;
            tabs.SelectedIndexChanged += delegate { UpdateToolbar(); };
            tabs.AddRequested += () => AddTab(null, true);
            tabs.CloseRequested += page => CloseTab((BrowserTab)page);
            address.TextChanged += delegate { if (Selected != null) Selected.AddressText = address.Text; };
            address.KeyDown += delegate(object sender, KeyEventArgs e)
            {
                if (e.KeyCode != Keys.Enter) return;
                e.SuppressKeyPress = true;
                GoToAddress();
            };
            Shown += delegate
            {
                UpdateToolbar();
                FocusAddress();
            };
            AddTab(null, true);
        }

        private BrowserTab Selected { get { return tabs.SelectedTab as BrowserTab; } }

        protected override void WndProc(ref Message message)
        {
            base.WndProc(ref message);
            if (message.Msg == ThemeChanged) Invalidate(true);
        }

        protected override void OnSystemColorsChanged(EventArgs e)
        {
            base.OnSystemColorsChanged(e);
            Invalidate(true);
        }

        private Button ToolbarButton(ChromeBand toolbar, int column, string label, Image icon,
            Border3DSide dividers, Action action)
        {
            var button = new ChromeButton(label, icon, dividers);
            toolbarTips.SetToolTip(button, label);
            button.Click += delegate { action(); };
            toolbar.Controls.Add(button, column, 0);
            return button;
        }

        private void OpenBrowserMenu()
        {
            browserMenu.Show(menuButton, new Point(menuButton.Width, ChromeBand.RowHeight), ToolStripDropDownDirection.BelowLeft);
        }

        private void OpenBookmarks()
        {
            while (bookmarkMenu.Items.Count != 0)
                bookmarkMenu.Items[0].Dispose();
            bookmarkMenu.Items.Add("Home", null, delegate { Navigate(Selected, Address.Home); });
            if (bookmarks.Count != 0) bookmarkMenu.Items.Add(new ToolStripSeparator());
            foreach (Uri bookmark in bookmarks)
            {
                Uri location = bookmark;
                string label = location.OriginalString.Replace("&", "&&");
                bookmarkMenu.Items.Add(label, null, delegate { Navigate(Selected, location); });
            }
            bookmarkMenu.Show(folder, new Point(0, folder.Height + 1));
        }

        private void ToggleBookmark()
        {
            BrowserTab tab = Selected;
            if (tab == null || tab.Page.Location == Address.Home) return;
            Uri location = tab.Page.Location;
            int index = BookmarkIndex(location);
            if (index < 0) bookmarks.Add(location);
            else bookmarks.RemoveAt(index);
            UpdateBookmarkButton(location);
        }

        private int BookmarkIndex(Uri location)
        {
            return bookmarks.FindIndex(bookmark => bookmark.OriginalString == location.OriginalString);
        }

        private void UpdateBookmarkButton(Uri location)
        {
            bool bookmarked = BookmarkIndex(location) >= 0;
            star.Enabled = location != Address.Home;
            star.Image = bookmarked ? BrowserIcons.Star : BrowserIcons.StarEmpty;
            star.AccessibleName = bookmarked ? "Remove bookmark" : "Add bookmark";
            toolbarTips.SetToolTip(star, star.AccessibleName);
        }

        private BrowserTab AddTab(Uri location, bool select)
        {
            var tab = new BrowserTab();
            tab.View.LinkOpened += (line, newTab) => OpenLink(tab, line, newTab);
            tab.View.LinkHovered += uri =>
            {
                if (Selected == tab)
                    statusText.Text = uri == null
                        ? (tab.Job != null ? "Loading…" : tab.Page.Status) : uri.OriginalString;
            };
            tab.Action.Click += delegate { ActOnPage(tab); };
            ShowPage(tab, Page.Home());
            tabs.AppendPage(tab);
            if (select) tabs.SelectedTab = tab;
            if (location != null) Navigate(tab, location);
            else if (select) FocusAddress();
            return tab;
        }

        private void CloseTab(BrowserTab tab)
        {
            if (tab == null) return;
            Cancel(tab);
            if (tabs.PageCount == 1) AddTab(null, true);
            else if (Selected == tab)
            {
                int index = tabs.SelectedIndex;
                tabs.SelectedIndex = index + 1 < tabs.PageCount ? index + 1 : index - 1;
            }
            tabs.TabPages.Remove(tab);
            tab.Dispose();
            UpdateToolbar();
        }

        private void FocusAddress()
        {
            address.Focus();
            address.SelectAll();
        }

        private void GoToAddress()
        {
            try
            {
                Uri target = address.Text.Trim().Length == 0 ? Address.Home : Address.Parse(address.Text);
                Navigate(Selected, target);
            }
            catch (FormatException error) { statusText.Text = error.Message; }
            catch (NotSupportedException error) { statusText.Text = error.Message; }
        }

        private void OpenLink(BrowserTab tab, Line line, bool newTab)
        {
            if (line.SpartanPrompt)
            {
                string value = Ask(line.Text, false);
                if (value == null) return;
                Uri target = WithInput(line.Link, InputKind.Spartan, value);
                if (newTab) AddTab(target, true);
                else Navigate(tab, target);
            }
            else if (newTab && Address.IsSmallWeb(line.Link))
                AddTab(line.Link, true);
            else
                Navigate(tab, line.Link);
        }

        private void GoHistory(int offset)
        {
            BrowserTab tab = Selected;
            if (tab == null) return;
            int index = tab.HistoryIndex + offset;
            if (index < 0 || index >= tab.History.Count) return;
            tab.HistoryIndex = index;
            StartLoad(tab, tab.History[index], null);
        }

        private void ReloadOrStop()
        {
            BrowserTab tab = Selected;
            if (tab == null) return;
            Uri location = tab.History[tab.HistoryIndex];
            if (tab.Job == null)
            {
                pageCache.Clear();
                cacheGeneration++;
                StartLoad(tab, location, null);
            }
            else
            {
                Cancel(tab);
                ShowPage(tab, Page.Message(location, "Stopped", "Loading was cancelled."));
            }
        }

        private void Navigate(BrowserTab tab, Uri target, Uri privateLocation = null)
        {
            if (tab == null) return;
            if (Address.IsWeb(target))
            {
                if (MessageBox.Show(this, "Open this address in the Windows web browser?\n\n" + target.OriginalString,
                    "Open web link", MessageBoxButtons.YesNo, MessageBoxIcon.Question, MessageBoxDefaultButton.Button2) == DialogResult.Yes)
                {
                    try { Process.Start(new ProcessStartInfo(target.AbsoluteUri) { UseShellExecute = true }); }
                    catch (System.ComponentModel.Win32Exception error) { statusText.Text = error.Message; }
                }
                return;
            }

            Uri visible = privateLocation ?? target;
            if (visible.OriginalString != tab.History[tab.HistoryIndex].OriginalString)
            {
                int next = ++tab.HistoryIndex;
                tab.History.RemoveRange(next, tab.History.Count - next);
                tab.History.Add(visible);
            }
            StartLoad(tab, target, privateLocation);
        }

        private void StartLoad(BrowserTab tab, Uri target, Uri privateLocation)
        {
            Cancel(tab);
            if (target == Address.Home)
            {
                ShowPage(tab, Page.Home());
                return;
            }
            Uri visible = privateLocation ?? target;
            string cacheKey = target.OriginalString;
            if (privateLocation == null)
            {
                // Keep the original spelling because Gopher selectors are opaque.
                int index = pageCache.FindLastIndex(entry => entry.Key == cacheKey ||
                    entry.Value.Location.OriginalString == cacheKey);
                if (index >= 0)
                {
                    var entry = pageCache[index];
                    pageCache.RemoveAt(index);
                    pageCache.Add(entry);
                    ShowLoadedPage(tab, entry.Value);
                    return;
                }
            }

            int generation = cacheGeneration;
            var job = new LoadJob();
            tab.Job = job;
            tab.AddressText = visible.OriginalString;
            if (Selected == tab) UpdateToolbar();
            ThreadPool.QueueUserWorkItem(delegate
            {
                Page result;
                using (job)
                using (var deadline = new System.Threading.Timer(delegate { job.Cancel(); }, null, 30000, Timeout.Infinite))
                {
                    try
                    {
                        result = loader.Fetch(target, privateLocation != null, job.Token);
                        job.Token.ThrowIfCancellationRequested();
                    }
                    catch (Exception error)
                    {
                        string message = job.Token.IsCancellationRequested
                            ? "The request exceeded its time limit."
                            : error.Message;
                        result = Page.Message(visible, "Page unavailable", message);
                    }
                }
                try
                {
                    BeginInvoke((MethodInvoker)delegate
                    {
                        if (closing || tab.IsDisposed || tab.Job != job) return;
                        tab.Job = null;
                        if (privateLocation != null) result.Location = privateLocation;
                        // A request started before Reload cannot refill the cleared cache.
                        else if (result.Cacheable && generation == cacheGeneration)
                        {
                            pageCache.RemoveAll(entry => entry.Key == cacheKey);
                            if (pageCache.Count == CachedPageLimit) pageCache.RemoveAt(0);
                            pageCache.Add(new KeyValuePair<string, Page>(cacheKey, result));
                        }
                        ShowLoadedPage(tab, result);
                    });
                }
                catch (InvalidOperationException) { }
            });
        }

        private void ShowLoadedPage(BrowserTab tab, Page page)
        {
            tab.History[tab.HistoryIndex] = page.Location;
            ShowPage(tab, page);
        }

        private static void Cancel(BrowserTab tab)
        {
            LoadJob job = tab.Job;
            tab.Job = null;
            if (job != null) job.Cancel();
        }

        private void ShowPage(BrowserTab tab, Page page)
        {
            tab.Page = page;
            tab.AddressText = page.Location == Address.Home ? "" : page.Location.OriginalString;
            string title = page.Title.Replace("\r", " ").Replace("\n", " ").Replace("\t", " ").Trim();
            tab.Text = title.Length > 32 ? title.Substring(0, 31) + "…" : title;
            tab.View.ShowPage(page);
            tab.Actions.Visible = page.Input != InputKind.None || page.Download != null;
            tab.Action.Text = page.Download != null ? "Save file…" : "Enter input…";
            if (Selected == tab) UpdateToolbar();
        }

        private void UpdateToolbar()
        {
            BrowserTab tab = Selected;
            if (tab == null) return;
            address.Text = tab.AddressText;
            back.Enabled = tab.HistoryIndex > 0;
            forward.Enabled = tab.HistoryIndex + 1 < tab.History.Count;
            bool loading = tab.Job != null;
            Image reloadIcon = loading ? BrowserIcons.Close : BrowserIcons.Reload;
            if (reload.Image != reloadIcon)
            {
                reload.Image = reloadIcon;
                reload.AccessibleName = loading ? "Stop" : "Reload";
                toolbarTips.SetToolTip(reload, reload.AccessibleName);
            }
            UpdateBookmarkButton(tab.Page.Location);
            statusText.Text = loading ? "Loading…" : tab.Page.Status;
        }

        private void ActOnPage(BrowserTab tab)
        {
            Page page = tab.Page;
            if (page.Download != null)
            {
                using (var dialog = new SaveFileDialog { FileName = "download", Filter = "All files (*.*)|*.*" })
                {
                    if (dialog.ShowDialog(this) != DialogResult.OK) return;
                    try { File.WriteAllBytes(dialog.FileName, page.Download); }
                    catch (IOException error) { statusText.Text = error.Message; }
                    catch (UnauthorizedAccessException error) { statusText.Text = error.Message; }
                }
                return;
            }

            string value = Ask(page.Prompt, page.Input == InputKind.GeminiSecret);
            if (value == null) return;
            try
            {
                Uri target = WithInput(page.Location, page.Input, value);
                Uri privateLocation = page.Input == InputKind.GeminiSecret
                    ? new Uri(page.Location.GetLeftPart(UriPartial.Path)) : null;
                Navigate(tab, target, privateLocation);
            }
            catch (FormatException error) { statusText.Text = error.Message; }
        }

        private static Uri WithInput(Uri uri, InputKind kind, string value)
        {
            if (kind == InputKind.Gopher)
            {
                if (value.IndexOfAny(new[] { '\r', '\n', '\t' }) >= 0)
                    throw new FormatException("Gopher search terms must fit on one line.");
                string origin = uri.GetLeftPart(UriPartial.Authority);
                return Address.Parse(origin + "/" + Address.GopherPath(uri) + "%09" +
                    Address.EncodeOctets(Encoding.UTF8.GetBytes(value)));
            }
            return Address.Parse(uri.GetLeftPart(UriPartial.Path) + "?" + Address.EncodeOctets(Encoding.UTF8.GetBytes(value)));
        }

        private string Ask(string prompt, bool secret)
        {
            using (var dialog = new Form
            {
                Text = "Site input", ClientSize = new Size(432, 147), FormBorderStyle = FormBorderStyle.FixedDialog,
                MinimizeBox = false, MaximizeBox = false, ShowInTaskbar = false, StartPosition = FormStartPosition.CenterParent
            })
            {
                var label = new Label { Left = 12, Top = 12, Width = 408, Height = 54,
                    AutoEllipsis = true, Text = prompt };
                var text = new TextBox { Left = 12, Top = 68, Width = 408,
                    UseSystemPasswordChar = secret, MaxLength = 2048, AccessibleName = "Site input" };
                var accept = new Button { Text = "Send", Left = 256, Top = 106, Width = 78, DialogResult = DialogResult.OK };
                var cancel = new Button { Text = "Cancel", Left = 342, Top = 106, Width = 78, DialogResult = DialogResult.Cancel };
                dialog.Controls.AddRange(new Control[] { label, text, accept, cancel });
                dialog.AcceptButton = accept;
                dialog.CancelButton = cancel;
                dialog.ActiveControl = text;
                return dialog.ShowDialog(this) == DialogResult.OK ? text.Text : null;
            }
        }

        protected override bool ProcessCmdKey(ref Message msg, Keys keyData)
        {
            switch (keyData)
            {
                case Keys.Control | Keys.L: FocusAddress(); return true;
                case Keys.Control | Keys.T: AddTab(null, true); return true;
                case Keys.Control | Keys.W: CloseTab(Selected); return true;
                case Keys.Control | Keys.R:
                case Keys.F5: ReloadOrStop(); return true;
                case Keys.Alt | Keys.Left: GoHistory(-1); return true;
                case Keys.Alt | Keys.Right: GoHistory(1); return true;
                case Keys.Control | Keys.Tab:
                    tabs.SelectedIndex = (tabs.SelectedIndex + 1) % tabs.PageCount;
                    return true;
                case Keys.Control | Keys.Shift | Keys.Tab:
                    tabs.SelectedIndex = (tabs.SelectedIndex + tabs.PageCount - 1) % tabs.PageCount;
                    return true;
                case Keys.Escape:
                    if (Selected != null && Selected.Job != null) { ReloadOrStop(); return true; }
                    break;
            }
            return base.ProcessCmdKey(ref msg, keyData);
        }

        protected override void OnFormClosed(FormClosedEventArgs e)
        {
            closing = true;
            for (int index = 0; index < tabs.PageCount; index++)
                Cancel((BrowserTab)tabs.TabPages[index]);
            base.OnFormClosed(e);
        }

        protected override void Dispose(bool disposing)
        {
            if (disposing)
            {
                toolbarTips.Dispose();
                bookmarkMenu.Dispose();
                browserMenu.Dispose();
            }
            base.Dispose(disposing);
        }
    }
}
