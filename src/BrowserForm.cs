using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Drawing;
using System.IO;
using System.Text;
using System.Threading;
using System.Windows.Forms;

namespace Cofiteria
{
    internal sealed class BrowserForm : TangoWindow
    {
        private const int ThemeChanged = 0x031A;

        private sealed class ChromeStripRenderer : ToolStripSystemRenderer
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
            internal readonly Button Action = new Button { Left = 8, Top = 4, Width = 152, Height = 25 };
            internal int HistoryIndex;
            internal string AddressText = "";
            internal Page Page;
            internal LoadJob Job;
            internal LoadJob ImageJob;
            internal Dictionary<string, PageImage> Images;

            internal BrowserTab() : base(Localizer.Get("NewTab"))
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
            AccessibleName = Localizer.Get("Address")
        };
        private readonly StatusStrip status = new StatusStrip
        {
            Renderer = new ChromeStripRenderer(),
            Margin = new Padding(5, 0, 5, 5)
        };
        private readonly ToolStripStatusLabel statusText = new ToolStripStatusLabel { Spring = true, TextAlign = ContentAlignment.MiddleLeft };
        private readonly ToolTip toolbarTips = new ToolTip();
        private readonly Button back;
        private readonly Button forward;
        private readonly Button reload;
        private readonly Button menuButton;
        private readonly Button star;
        private readonly List<Bookmark> bookmarks = new List<Bookmark>();
        private readonly BrowsingHistory browsingHistory = new BrowsingHistory();
        private readonly ToolStrip bookmarkStrip = new ToolStrip
        {
            AccessibleName = Localizer.Get("BookmarksBar"),
            AutoSize = false,
            Dock = DockStyle.Fill,
            GripStyle = ToolStripGripStyle.Hidden,
            LayoutStyle = ToolStripLayoutStyle.HorizontalStackWithOverflow,
            Margin = Padding.Empty,
            Padding = Padding.Empty,
            Renderer = new ChromeStripRenderer()
        };
        private readonly ContextMenuStrip browserMenu = new ContextMenuStrip { RenderMode = ToolStripRenderMode.System };
        private readonly PageLoader loader = new PageLoader();
        private readonly System.Windows.Forms.Timer cacheTimer = new System.Windows.Forms.Timer { Interval = 15000 };
        private ResponseCache pageCache;
        private ResponseCache imageCache;
        private PageAppearance appearance;
        private bool closing;

        internal BrowserForm(PageAppearance appearance)
        {
            this.appearance = appearance;
            pageCache = new ResponseCache(appearance.CacheLifetime);
            imageCache = new ResponseCache(appearance.CacheLifetime, ResponseCache.MediaBytesLimit);
            cacheTimer.Tick += delegate
            {
                pageCache.ExpireEntries();
                imageCache.ExpireEntries();
            };
            Text = "Cofiteria";
            Font = status.Font = bookmarkStrip.Font = browserMenu.Font = Program.InterfaceFont;
            ShowIcon = false;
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

            back = ToolbarButton(toolbar, 0, Localizer.Get("Back"), BrowserIcons.Back, Border3DSide.Right, () => GoHistory(-1));
            forward = ToolbarButton(toolbar, 1, Localizer.Get("Forward"), BrowserIcons.Forward, Border3DSide.Right, () => GoHistory(1));
            reload = ToolbarButton(toolbar, 2, Localizer.Get("Reload"), BrowserIcons.Reload, Border3DSide.Right, ReloadOrStop);
            toolbar.Controls.Add(address, 3, 0);
            ToolbarButton(toolbar, 4, Localizer.Get("Go"), BrowserIcons.Go, Border3DSide.Left | Border3DSide.Right, GoToAddress);
            menuButton = ToolbarButton(toolbar, 5, Localizer.Get("BrowserMenu"), BrowserIcons.Cup, 0, OpenBrowserMenu);
            browserMenu.Items.Add(Localizer.Get("NewTab"), null, delegate { AddTab(null, true); });
            browserMenu.Items.Add(Localizer.Get("CloseTab"), null, delegate { CloseTab(Selected); });
            browserMenu.Items.Add(Localizer.Get("Home"), null, delegate { Navigate(Selected, Address.Home); });
            browserMenu.Items.Add(new ToolStripSeparator());
            browserMenu.Items.Add(Localizer.Get("History"), null, delegate { OpenBrowsingHistory(); });
            browserMenu.Items.Add(Localizer.Get("Settings"), null, delegate { OpenSettings(); });
            browserMenu.Items.Add(new ToolStripSeparator());
            var help = new ToolStripMenuItem(Localizer.Get("Help")) { ShortcutKeyDisplayString = "F1" };
            help.Click += delegate { BrowserHelp.Show(this); };
            browserMenu.Items.Add(help);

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
            ToolbarButton(bookmarkBar, 0, Localizer.Get("Bookmarks"), BrowserIcons.Folder, Border3DSide.Right,
                OpenBookmarks);
            bookmarkBar.Controls.Add(bookmarkStrip, 1, 0);
            star = ToolbarButton(bookmarkBar, 2, Localizer.Get("AddBookmark"), BrowserIcons.StarEmpty, Border3DSide.Left, ToggleBookmark);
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
            Load += delegate { AddTab(null, true); };
            Shown += delegate
            {
                UpdateCacheTimer();
                UpdateToolbar();
                FocusAddress();
            };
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

        private void OpenBrowsingHistory()
        {
            List<HistoryVisit> visits;
            try { visits = browsingHistory.Read(); }
            catch (IOException error) { ShowHistoryReadError(error); return; }
            catch (UnauthorizedAccessException error) { ShowHistoryReadError(error); return; }

            using (var dialog = new HistoryDialog(browsingHistory, visits))
            {
                if (dialog.ShowDialog(this) == DialogResult.OK)
                    Navigate(Selected, dialog.LocationToOpen);
            }
        }

        private void ShowHistoryReadError(Exception error)
        {
            MessageBox.Show(this, Localizer.Format("OpenHistoryError", error.Message),
                Localizer.Get("History"), MessageBoxButtons.OK, MessageBoxIcon.Error);
        }

        private void OpenSettings()
        {
            CacheLifetime previousLifetime = appearance.CacheLifetime;
            using (var dialog = new SettingsDialog(appearance, ClearCache))
            {
                if (dialog.ShowDialog(this) != DialogResult.OK) return;
                appearance = dialog.Appearance;
            }

            if (appearance.CacheLifetime != previousLifetime)
            {
                if (appearance.CacheLifetime == CacheLifetime.Disabled || previousLifetime == CacheLifetime.Disabled)
                    ClearCache(CacheContents.All);
                else
                {
                    pageCache.SetLifetime(appearance.CacheLifetime);
                    imageCache.SetLifetime(appearance.CacheLifetime);
                }
                UpdateCacheTimer();
            }

            for (int index = 0; index < tabs.PageCount; index++)
            {
                var tab = (BrowserTab)tabs.TabPages[index];
                if (!appearance.ShowImagesInline) CancelImages(tab);
                tab.View.ShowPage(tab.Page, appearance, true, tab.Images);
                StartImages(tab);
            }
            UpdateToolbar();
        }

        private void UpdateCacheTimer()
        {
            cacheTimer.Enabled = appearance.CacheLifetime > CacheLifetime.Disabled;
        }

        private void ClearCache(CacheContents contents)
        {
            if ((contents & CacheContents.Pages) != 0)
            {
                pageCache.Retire();
                pageCache = new ResponseCache(appearance.CacheLifetime);
            }
            if ((contents & CacheContents.Media) != 0)
            {
                imageCache.Retire();
                imageCache = new ResponseCache(appearance.CacheLifetime, ResponseCache.MediaBytesLimit);
            }
        }

        private void OpenBookmarks()
        {
            using (var dialog = new BookmarksDialog(bookmarks))
            {
                dialog.ShowDialog(this);
                UpdateBookmarkStrip();
                UpdateBookmarkButton(Selected.Page.Location);
                if (dialog.LocationToOpen != null) Navigate(Selected, dialog.LocationToOpen);
            }
        }

        private void UpdateBookmarkStrip()
        {
            bookmarkStrip.SuspendLayout();
            try
            {
                while (bookmarkStrip.Items.Count != 0)
                    bookmarkStrip.Items[0].Dispose();
                foreach (Bookmark bookmark in bookmarks)
                {
                    if (!bookmark.OnBar) continue;
                    Uri location = bookmark.Location;
                    string address = location.OriginalString;
                    string label = address.Substring(location.Scheme.Length + 3);
                    var characters = new System.Globalization.StringInfo(label);
                    if (characters.LengthInTextElements > 24)
                        label = characters.SubstringByTextElements(0, 24) + "…";
                    var button = new ToolStripButton(label.Replace("&", "&&"))
                    {
                        AccessibleName = address,
                        AutoToolTip = false,
                        ToolTipText = address
                    };
                    button.Click += delegate { Navigate(Selected, location); };
                    bookmarkStrip.Items.Add(button);
                }
            }
            finally { bookmarkStrip.ResumeLayout(); }
        }

        private void ToggleBookmark()
        {
            BrowserTab tab = Selected;
            if (tab == null || tab.Page.Location == Address.Home) return;
            Uri location = tab.Page.Location;
            int index = BookmarkIndex(location);
            if (index < 0) bookmarks.Add(new Bookmark(location));
            else
            {
                bool wasOnBar = bookmarks[index].OnBar;
                bookmarks.RemoveAt(index);
                if (wasOnBar) UpdateBookmarkStrip();
            }
            UpdateBookmarkButton(location);
        }

        private int BookmarkIndex(Uri location)
        {
            return bookmarks.FindIndex(bookmark => bookmark.Location.OriginalString == location.OriginalString);
        }

        private void UpdateBookmarkButton(Uri location)
        {
            bool bookmarked = BookmarkIndex(location) >= 0;
            star.Enabled = location != Address.Home;
            star.Image = bookmarked ? BrowserIcons.Star : BrowserIcons.StarEmpty;
            star.AccessibleName = bookmarked ? Localizer.Get("RemoveBookmark") : Localizer.Get("AddBookmark");
            toolbarTips.SetToolTip(star, star.AccessibleName);
        }

        private BrowserTab AddTab(Uri location, bool select)
        {
            var tab = new BrowserTab { Page = Page.Home() };
            tab.View.LinkOpened += (line, newTab) => OpenLink(tab, line, newTab);
            tab.View.LinkHovered += uri =>
            {
                if (Selected == tab)
                    statusText.Text = uri == null
                        ? PageStatus(tab) : uri.OriginalString;
            };
            tab.Action.Click += delegate { ActOnPage(tab); };
            // Attaching a tab applies the inherited UI font to its RichTextBox.
            tabs.AppendPage(tab);
            ShowPage(tab, tab.Page);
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
            if (line.InputLink)
            {
                string value = Ask(line.Text, false);
                if (value == null) return;
                InputKind kind = line.Link.Scheme == "spartan" ? InputKind.Spartan : InputKind.Query;
                Uri target = WithInput(line.Link, kind, value);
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
            if (tab.Job == null && tab.ImageJob != null)
            {
                CancelImages(tab);
                UpdateToolbar();
            }
            else if (tab.Job == null)
            {
                ClearCache(CacheContents.All);
                StartLoad(tab, location, null);
            }
            else
            {
                Cancel(tab);
                ShowPage(tab, Page.Message(location, Localizer.Get("Stopped"), Localizer.Get("LoadingCancelled")));
            }
        }

        private void Navigate(BrowserTab tab, Uri target, Uri privateLocation = null)
        {
            if (tab == null) return;
            if (Address.IsWeb(target))
            {
                if (MessageBox.Show(this, Localizer.Format("ConfirmWebLink", target.OriginalString),
                    Localizer.Get("OpenWebLink"), MessageBoxButtons.YesNo, MessageBoxIcon.Question, MessageBoxDefaultButton.Button2) == DialogResult.Yes)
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
            ResponseCache pagesAtStart = pageCache;
            if (privateLocation == null)
            {
                Page cached = pagesAtStart.Find(target);
                if (cached != null)
                {
                    ShowLoadedPage(tab, cached, true);
                    return;
                }
            }

            ResponseCache imagesAtStart = imageCache;
            var job = new LoadJob();
            tab.Job = job;
            tab.AddressText = visible.OriginalString;
            if (Selected == tab) UpdateToolbar();
            ThreadPool.QueueUserWorkItem(delegate
            {
                Page result;
                bool recordVisit = privateLocation == null && (target.Scheme != "spartan" || target.Query.Length <= 1);
                using (job)
                using (var deadline = new System.Threading.Timer(delegate { job.Cancel(); }, null, 30000, Timeout.Infinite))
                {
                    try
                    {
                        result = loader.Fetch(target, privateLocation != null, imagesAtStart, job.Token);
                        job.Token.ThrowIfCancellationRequested();
                    }
                    catch (Exception error)
                    {
                        recordVisit = false;
                        string message = job.Token.IsCancellationRequested
                            ? Localizer.Get("RequestTimeout")
                            : error.Message;
                        result = Page.Message(visible, Localizer.Get("PageUnavailable"), message);
                    }
                }
                try
                {
                    BeginInvoke((MethodInvoker)delegate
                    {
                        if (closing || tab.IsDisposed || tab.Job != job) return;
                        tab.Job = null;
                        if (privateLocation != null) result.Location = privateLocation;
                        else if (result.Cacheable) pagesAtStart.Store(target, result);
                        ShowLoadedPage(tab, result, recordVisit);
                    });
                }
                catch (InvalidOperationException) { }
            });
        }

        private void ShowLoadedPage(BrowserTab tab, Page page, bool recordVisit)
        {
            tab.History[tab.HistoryIndex] = page.Location;
            ShowPage(tab, page);
            if (!recordVisit) return;

            try { browsingHistory.Record(page.Location); }
            catch (IOException error) { statusText.Text = Localizer.Format("SaveVisitError", error.Message); }
            catch (UnauthorizedAccessException error) { statusText.Text = Localizer.Format("SaveVisitError", error.Message); }
        }

        private static void Cancel(BrowserTab tab)
        {
            CancelImages(tab);
            LoadJob job = tab.Job;
            tab.Job = null;
            if (job != null) job.Cancel();
        }

        private static void CancelImages(BrowserTab tab)
        {
            LoadJob job = tab.ImageJob;
            tab.ImageJob = null;
            if (job != null) job.Cancel();
        }

        private void ShowPage(BrowserTab tab, Page page)
        {
            tab.Page = page;
            tab.Images = null;
            tab.AddressText = page.Location == Address.Home ? "" : page.Location.OriginalString;
            string title = page.Title.Replace("\r", " ").Replace("\n", " ").Replace("\t", " ").Trim();
            tab.Text = title.Length > 32 ? title.Substring(0, 31) + "…" : title;
            tab.View.ShowPage(page, appearance);
            tab.Actions.Visible = page.Input != InputKind.None || page.Download != null;
            tab.Action.Text = page.Download != null ? Localizer.Get("SaveFile") : Localizer.Get("EnterInput");
            StartImages(tab);
            if (Selected == tab) UpdateToolbar();
        }

        private void StartImages(BrowserTab tab)
        {
            if (!appearance.ShowImagesInline || tab.Job != null || tab.ImageJob != null || tab.Images != null) return;
            Page page = tab.Page;
            if (page.ImagePreview == null && !page.Lines.Exists(line => PageLoader.IsInlineImageLink(page.Location, line))) return;
            var job = new LoadJob();
            tab.ImageJob = job;
            ResponseCache imagesAtStart = imageCache;
            ThreadPool.QueueUserWorkItem(delegate
            {
                Dictionary<string, PageImage> images;
                using (job)
                using (var deadline = new System.Threading.Timer(delegate { job.Cancel(); }, null, 30000, Timeout.Infinite))
                    images = loader.FetchImages(page, imagesAtStart, job.Token);
                try
                {
                    BeginInvoke((MethodInvoker)delegate
                    {
                        if (closing || tab.IsDisposed || tab.ImageJob != job) return;
                        tab.ImageJob = null;
                        tab.Images = images;
                        if (images.Count != 0) tab.View.ShowPage(page, appearance, true, images);
                        if (Selected == tab) UpdateToolbar();
                    });
                }
                catch (InvalidOperationException) { }
            });
        }

        private void UpdateToolbar()
        {
            BrowserTab tab = Selected;
            if (tab == null) return;
            address.Text = tab.AddressText;
            back.Enabled = tab.HistoryIndex > 0;
            forward.Enabled = tab.HistoryIndex + 1 < tab.History.Count;
            bool loading = tab.Job != null || tab.ImageJob != null;
            Image reloadIcon = loading ? BrowserIcons.Close : BrowserIcons.Reload;
            if (reload.Image != reloadIcon)
            {
                reload.Image = reloadIcon;
                reload.AccessibleName = loading ? Localizer.Get("Stop") : Localizer.Get("Reload");
                toolbarTips.SetToolTip(reload, reload.AccessibleName);
            }
            UpdateBookmarkButton(tab.Page.Location);
            statusText.Text = PageStatus(tab);
        }

        private static string PageStatus(BrowserTab tab)
        {
            if (tab.Job != null) return Localizer.Get("Loading");
            return tab.ImageJob != null ? Localizer.Get("LoadingImages") : tab.Page.Status;
        }

        private void ActOnPage(BrowserTab tab)
        {
            Page page = tab.Page;
            if (page.Download != null)
            {
                using (var dialog = new SaveFileDialog
                {
                    Title = Localizer.Get("SaveFile"),
                    FileName = page.DownloadName,
                    Filter = Localizer.Get("AllFiles") + "|*.*"
                })
                {
                    if (dialog.ShowDialog(this) != DialogResult.OK) return;
                    try { File.WriteAllBytes(dialog.FileName, page.Download); }
                    catch (IOException error) { statusText.Text = error.Message; }
                    catch (UnauthorizedAccessException error) { statusText.Text = error.Message; }
                }
                return;
            }

            string value = Ask(page.Prompt, page.Input == InputKind.SecretQuery);
            if (value == null) return;
            try
            {
                Uri target = WithInput(page.Location, page.Input, value);
                Uri privateLocation = page.Input == InputKind.SecretQuery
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
                    throw new FormatException(Localizer.Get("GopherSingleLine"));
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
                Text = Localizer.Get("SiteInput"), ClientSize = new Size(432, 147), FormBorderStyle = FormBorderStyle.FixedDialog,
                MinimizeBox = false, MaximizeBox = false, ShowInTaskbar = false, StartPosition = FormStartPosition.CenterParent
            })
            {
                var label = new Label { Left = 12, Top = 12, Width = 408, Height = 54,
                    AutoEllipsis = true, Text = prompt };
                var text = new TextBox { Left = 12, Top = 68, Width = 408,
                    UseSystemPasswordChar = secret, MaxLength = 2048, AccessibleName = Localizer.Get("SiteInput") };
                var accept = new Button { Text = Localizer.Get("Send"), Left = 220, Top = 106, Width = 96, DialogResult = DialogResult.OK };
                var cancel = new Button { Text = Localizer.Get("Cancel"), Left = 324, Top = 106, Width = 96, DialogResult = DialogResult.Cancel };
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
                case Keys.F1: BrowserHelp.Show(this); return true;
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
                    if (Selected != null && (Selected.Job != null || Selected.ImageJob != null)) { ReloadOrStop(); return true; }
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
                cacheTimer.Dispose();
                toolbarTips.Dispose();
                browserMenu.Dispose();
            }
            base.Dispose(disposing);
        }
    }
}
