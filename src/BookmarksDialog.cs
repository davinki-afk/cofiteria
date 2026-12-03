using System;
using System.Collections.Generic;
using System.Drawing;
using System.Windows.Forms;

namespace Cofiteria
{
    internal sealed class Bookmark
    {
        internal readonly Uri Location;
        internal bool OnBar;

        internal Bookmark(Uri location)
        {
            Location = location;
        }

        public override string ToString()
        {
            return Location.OriginalString;
        }
    }

    internal sealed class BookmarksDialog : Form
    {
        private readonly ListBox list = new ListBox
        {
            AccessibleName = Localizer.Get("SavedBookmarks"),
            Anchor = AnchorStyles.Top | AnchorStyles.Bottom | AnchorStyles.Left | AnchorStyles.Right,
            Bounds = new Rectangle(12, 12, 496, 238),
            HorizontalScrollbar = true,
            IntegralHeight = false
        };
        private readonly Button open = new Button { Left = 12, Top = 258, Width = 70, Text = Localizer.Get("Open") };
        private readonly Button pin = new Button { Left = 88, Top = 258, Width = 158 };
        private readonly Button delete = new Button { Left = 252, Top = 258, Width = 70, Text = Localizer.Get("Delete") };

        internal Uri LocationToOpen { get; private set; }

        internal BookmarksDialog(List<Bookmark> bookmarks)
        {
            Text = Localizer.Get("Bookmarks");
            Font = Program.InterfaceFont;
            ClientSize = new Size(520, 293);
            AutoScaleMode = AutoScaleMode.Font;
            MinimumSize = Size;
            MinimizeBox = false;
            ShowIcon = false;
            ShowInTaskbar = false;
            StartPosition = FormStartPosition.CenterParent;

            var home = new Button { Left = 328, Top = 258, Width = 90, Text = Localizer.Get("Home") };
            var close = new Button { Left = 438, Top = 258, Width = 70, Text = Localizer.Get("Close"), DialogResult = DialogResult.Cancel };
            open.Anchor = pin.Anchor = delete.Anchor = home.Anchor = AnchorStyles.Bottom | AnchorStyles.Left;
            close.Anchor = AnchorStyles.Bottom | AnchorStyles.Right;
            Controls.AddRange(new Control[] { list, open, pin, delete, home, close });
            AcceptButton = open;
            CancelButton = close;

            list.Items.AddRange(bookmarks.ToArray());
            list.SelectedIndexChanged += delegate { UpdateButtons(); };
            list.MouseDoubleClick += delegate(object sender, MouseEventArgs e)
            {
                if (e.Button == MouseButtons.Left && list.IndexFromPoint(e.Location) != ListBox.NoMatches)
                    OpenSelected();
            };
            open.Click += delegate { OpenSelected(); };
            pin.Click += delegate
            {
                var bookmark = (Bookmark)list.SelectedItem;
                bookmark.OnBar = !bookmark.OnBar;
                UpdateButtons();
            };
            delete.Click += delegate
            {
                int index = list.SelectedIndex;
                bookmarks.Remove((Bookmark)list.SelectedItem);
                list.Items.RemoveAt(index);
                list.SelectedIndex = Math.Min(index, list.Items.Count - 1);
                UpdateButtons();
            };
            home.Click += delegate { OpenLocation(Address.Home); };

            if (list.Items.Count != 0) list.SelectedIndex = 0;
            else UpdateButtons();
        }

        private void UpdateButtons()
        {
            var bookmark = (Bookmark)list.SelectedItem;
            open.Enabled = pin.Enabled = delete.Enabled = bookmark != null;
            pin.Text = bookmark != null && bookmark.OnBar ? Localizer.Get("RemoveFromBar") : Localizer.Get("AddToBar");
        }

        private void OpenSelected()
        {
            var bookmark = (Bookmark)list.SelectedItem;
            if (bookmark != null) OpenLocation(bookmark.Location);
        }

        private void OpenLocation(Uri location)
        {
            LocationToOpen = location;
            DialogResult = DialogResult.OK;
        }
    }
}
