using System;
using System.Collections.Generic;
using System.Drawing;
using System.IO;
using System.Windows.Forms;

namespace Cofiteria
{
    internal sealed class HistoryDialog : Form
    {
        private static readonly TimeSpan[] Periods =
        {
            TimeSpan.FromHours(1), TimeSpan.FromDays(1), TimeSpan.FromDays(7), TimeSpan.FromDays(30)
        };

        private readonly BrowsingHistory history;
        private readonly ListView list = new ListView
        {
            AccessibleName = Localizer.Get("Visits"),
            Anchor = AnchorStyles.Top | AnchorStyles.Bottom | AnchorStyles.Left | AnchorStyles.Right,
            Bounds = new Rectangle(12, 12, 636, 294),
            View = View.Details,
            FullRowSelect = true,
            HideSelection = false,
            MultiSelect = false
        };
        private readonly ComboBox period = new ComboBox
        {
            AccessibleName = Localizer.Get("ClearPeriod"),
            Anchor = AnchorStyles.Bottom | AnchorStyles.Left,
            Bounds = new Rectangle(161, 317, 173, 24),
            DropDownStyle = ComboBoxStyle.DropDownList
        };
        private readonly Button open = new Button
        {
            Anchor = AnchorStyles.Bottom | AnchorStyles.Left,
            Bounds = new Rectangle(12, 316, 82, 25),
            Text = Localizer.Get("Open")
        };
        private readonly Button clear = new Button
        {
            Anchor = AnchorStyles.Bottom | AnchorStyles.Left,
            Bounds = new Rectangle(340, 316, 133, 25),
            Text = Localizer.Get("ClearHistory")
        };

        internal Uri LocationToOpen { get; private set; }

        internal HistoryDialog(BrowsingHistory history, List<HistoryVisit> visits)
        {
            this.history = history;
            Text = Localizer.Get("History");
            Font = Program.InterfaceFont;
            ClientSize = new Size(660, 353);
            AutoScaleMode = AutoScaleMode.Font;
            MinimumSize = Size;
            MinimizeBox = false;
            ShowIcon = false;
            ShowInTaskbar = false;
            StartPosition = FormStartPosition.CenterParent;

            var periodLabel = new Label
            {
                Anchor = AnchorStyles.Bottom | AnchorStyles.Left,
                Location = new Point(106, 321),
                AutoSize = true,
                Text = Localizer.Get("Period")
            };
            var close = new Button
            {
                Anchor = AnchorStyles.Bottom | AnchorStyles.Right,
                Bounds = new Rectangle(566, 316, 82, 25),
                Text = Localizer.Get("Close"),
                DialogResult = DialogResult.Cancel
            };
            Controls.AddRange(new Control[] { list, open, periodLabel, period, clear, close });
            AcceptButton = open;
            CancelButton = close;

            list.Columns.Add(Localizer.Get("DateTime"), 150);
            list.Columns.Add(Localizer.Get("Address"), 460);
            period.Items.AddRange(new object[]
            {
                Localizer.Get("LastHour"), Localizer.Get("LastDay"), Localizer.Get("LastWeek"), Localizer.Get("LastMonth"), Localizer.Get("AllTime")
            });
            period.SelectedIndex = 0;

            list.SelectedIndexChanged += delegate { open.Enabled = list.SelectedItems.Count != 0; };
            list.ItemActivate += delegate { OpenSelected(); };
            open.Click += delegate { OpenSelected(); };
            clear.Click += delegate { ClearHistory(); };

            ShowVisits(visits);
        }

        private void ShowVisits(List<HistoryVisit> visits)
        {
            list.BeginUpdate();
            try
            {
                list.Items.Clear();
                visits.Sort((left, right) => right.VisitedUtc.CompareTo(left.VisitedUtc));
                foreach (HistoryVisit visit in visits)
                {
                    var item = new ListViewItem(visit.VisitedUtc.ToLocalTime().ToString("g", Localizer.Current.Culture)) { Tag = visit.Location };
                    item.SubItems.Add(visit.Location.OriginalString);
                    list.Items.Add(item);
                }
            }
            finally { list.EndUpdate(); }
            open.Enabled = false;
        }

        private void OpenSelected()
        {
            if (list.SelectedItems.Count == 0) return;
            LocationToOpen = (Uri)list.SelectedItems[0].Tag;
            DialogResult = DialogResult.OK;
        }

        private void ClearHistory()
        {
            int index = period.SelectedIndex;
            string message = Localizer.Format("ConfirmClear", period.SelectedItem);
            if (MessageBox.Show(this, message, Text, MessageBoxButtons.YesNo,
                MessageBoxIcon.Question, MessageBoxDefaultButton.Button2) != DialogResult.Yes) return;

            DateTime sinceUtc = index == Periods.Length ? DateTime.MinValue : DateTime.UtcNow - Periods[index];
            try { ShowVisits(history.ClearSince(sinceUtc)); }
            catch (IOException error) { ShowClearError(error); }
            catch (UnauthorizedAccessException error) { ShowClearError(error); }
        }

        private void ShowClearError(Exception error)
        {
            MessageBox.Show(this, Localizer.Format("ClearHistoryError", error.Message),
                Text, MessageBoxButtons.OK, MessageBoxIcon.Error);
        }
    }
}
