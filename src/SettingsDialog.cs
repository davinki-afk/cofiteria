using System;
using System.Collections.Generic;
using System.Drawing;
using System.IO;
using System.Windows.Forms;

namespace Cofiteria
{
    internal sealed class SettingsDialog : Form
    {
        private static readonly CacheLifetime[] CacheLifetimes =
        {
            CacheLifetime.Disabled, CacheLifetime.OneMinute, CacheLifetime.FiveMinutes, CacheLifetime.FifteenMinutes,
            CacheLifetime.ThirtyMinutes, CacheLifetime.OneHour, CacheLifetime.OneDay, CacheLifetime.Session
        };

        private readonly ComboBox language = new ComboBox
        {
            Left = 174, Top = 12, Width = 233, DropDownStyle = ComboBoxStyle.DropDownList,
            AccessibleName = Localizer.Get("Language")
        };
        private readonly ComboBox fonts = new ComboBox
        {
            Left = 174, Top = 12, Width = 233, DropDownStyle = ComboBoxStyle.DropDownList,
            AccessibleName = Localizer.Get("MainFont")
        };
        private readonly ComboBox images = new ComboBox
        {
            Left = 174, Top = 76, Width = 233, DropDownStyle = ComboBoxStyle.DropDownList,
            AccessibleName = Localizer.Get("Images")
        };
        private readonly ComboBox cacheLifetime = new ComboBox
        {
            Left = 174, Top = 12, Width = 233, DropDownStyle = ComboBoxStyle.DropDownList,
            AccessibleName = Localizer.Get("CacheLifetime")
        };
        private readonly DocumentView preview = new DocumentView
        {
            Dock = DockStyle.None, Left = 12, Top = 118, Width = 395, Height = 108,
            BorderStyle = BorderStyle.FixedSingle, ScrollBars = RichTextBoxScrollBars.None,
            TabStop = false, AccessibleName = Localizer.Get("Preview")
        };
        private readonly Page sample = Page.Message(Address.Home, Localizer.Get("SamplePage"), Localizer.Get("SampleText"));
        private Color? textColor;
        private Color? backgroundColor;
        private Color? linkColor;

        internal SettingsDialog(PageAppearance appearance, Action<CacheContents> clearCache)
        {
            Text = Localizer.Get("Settings");
            Font = Program.InterfaceFont;
            ClientSize = new Size(455, 327);
            AutoScaleMode = AutoScaleMode.Font;
            FormBorderStyle = FormBorderStyle.FixedDialog;
            MinimizeBox = false;
            MaximizeBox = false;
            ShowIcon = false;
            ShowInTaskbar = false;
            StartPosition = FormStartPosition.CenterParent;

            var tabs = new TabControl { Left = 12, Top = 12, Width = 431, Height = 266 };
            tabs.TabPages.Add(CreateLanguageTab(appearance));
            tabs.TabPages.Add(CreateAppearanceTab(appearance));
            tabs.TabPages.Add(CreateCacheTab(appearance, clearCache));
            fonts.SelectedIndexChanged += delegate { UpdatePreview(); };

            var reset = new Button { Left = 12, Top = 290, Width = 125, Text = Localizer.Get("Reset") };
            var accept = new Button { Left = 259, Top = 290, Width = 84, Text = Localizer.Get("Save") };
            var cancel = new Button { Left = 351, Top = 290, Width = 92, Text = Localizer.Get("Cancel"), DialogResult = DialogResult.Cancel };
            accept.Click += delegate { SaveSettings(); };
            reset.Click += delegate
            {
                textColor = null;
                backgroundColor = null;
                linkColor = null;
                images.SelectedIndex = PageAppearance.Default.ShowImagesInline ? 1 : 0;
                cacheLifetime.SelectedIndex = Array.IndexOf(CacheLifetimes, PageAppearance.Default.CacheLifetime);
                if (fonts.SelectedIndex == 0) UpdatePreview();
                else fonts.SelectedIndex = 0;
            };
            Controls.AddRange(new Control[] { tabs, reset, accept, cancel });
            AcceptButton = accept;
            CancelButton = cancel;
            UpdatePreview();
        }

        protected override bool ProcessCmdKey(ref Message msg, Keys keyData)
        {
            if (keyData != Keys.F1) return base.ProcessCmdKey(ref msg, keyData);
            BrowserHelp.Show(this, "settings.html");
            return true;
        }

        private TabPage CreateLanguageTab(PageAppearance appearance)
        {
            language.Items.AddRange(Localizer.Languages);
            language.SelectedItem = Localizer.FindLanguage(appearance.LanguageCode) ?? Localizer.Current;
            var label = new Label { Left = 12, Top = 15, AutoSize = true, Text = Localizer.Get("Language") };
            var hint = new Label
            {
                Left = 12, Top = 46, Width = 395, Height = 32, Text = Localizer.Get("LanguageRestart")
            };
            var tab = new TabPage(Localizer.Get("Language")) { UseVisualStyleBackColor = true };
            tab.Controls.AddRange(new Control[] { label, language, hint });
            return tab;
        }

        private TabPage CreateAppearanceTab(PageAppearance appearance)
        {
            var families = new List<string>();
            foreach (FontFamily family in FontFamily.Families)
            {
                using (family)
                    if (family.IsStyleAvailable(FontStyle.Regular)) families.Add(family.Name);
            }
            families.Sort(StringComparer.CurrentCultureIgnoreCase);
            fonts.Items.Add(Localizer.Get("DefaultFont"));
            fonts.Items.AddRange(families.ToArray());
            if (!String.IsNullOrEmpty(appearance.FontFamily))
            {
                fonts.SelectedIndex = fonts.FindStringExact(appearance.FontFamily);
                if (fonts.SelectedIndex == -1) fonts.SelectedIndex = fonts.Items.Add(appearance.FontFamily);
            }
            else fonts.SelectedIndex = 0;
            images.Items.AddRange(new[] { Localizer.Get("ImagesAsLinks"), Localizer.Get("ImagesInline") });
            images.SelectedIndex = appearance.ShowImagesInline ? 1 : 0;

            textColor = appearance.TextColor;
            backgroundColor = appearance.BackgroundColor;
            linkColor = appearance.LinkColor;
            sample.Lines.Add(new Line(Localizer.Get("SampleLink"), LineStyle.Text, Address.Home));

            var fontLabel = new Label { Left = 12, Top = 15, AutoSize = true, Text = Localizer.Get("MainFont") };
            var text = new Button { Left = 12, Top = 43, Width = 125, Text = Localizer.Get("TextColor") };
            var background = new Button { Left = 145, Top = 43, Width = 129, Text = Localizer.Get("BackgroundColor") };
            var link = new Button { Left = 282, Top = 43, Width = 125, Text = Localizer.Get("LinkColor") };
            var imagesLabel = new Label { Left = 12, Top = 79, AutoSize = true, Text = Localizer.Get("Images") };
            var previewLabel = new Label { Left = 12, Top = 100, AutoSize = true, Text = Localizer.Get("Preview") };
            text.Click += delegate { PickColor(ref textColor, SystemColors.WindowText); };
            background.Click += delegate { PickColor(ref backgroundColor, SystemColors.Window); };
            link.Click += delegate { PickColor(ref linkColor, Appearance.EffectiveLinkColor); };

            var tab = new TabPage(Localizer.Get("Appearance")) { UseVisualStyleBackColor = true };
            tab.Controls.AddRange(new Control[] { fontLabel, fonts, text, background, link, imagesLabel, images, previewLabel, preview });
            return tab;
        }

        private TabPage CreateCacheTab(PageAppearance appearance, Action<CacheContents> clearCache)
        {
            foreach (CacheLifetime lifetime in CacheLifetimes)
                cacheLifetime.Items.Add(Localizer.Get("Cache" + lifetime));
            cacheLifetime.SelectedIndex = Array.IndexOf(CacheLifetimes, appearance.CacheLifetime);

            var lifetimeLabel = new Label { Left = 12, Top = 15, AutoSize = true, Text = Localizer.Get("CacheLifetime") };
            var clearPages = new Button { Left = 12, Top = 44, Width = 127, Text = Localizer.Get("ClearCachedPages") };
            var clearMedia = new Button { Left = 147, Top = 44, Width = 124, Text = Localizer.Get("ClearCachedMedia") };
            var clearAll = new Button { Left = 279, Top = 44, Width = 128, Text = Localizer.Get("ClearAllCache") };
            var cacheStatus = new Label { Left = 12, Top = 76, AutoSize = true, Text = Localizer.Get("ClearCacheImmediate") };
            clearPages.Click += delegate
            {
                clearCache(CacheContents.Pages);
                cacheStatus.Text = Localizer.Get("CachedPagesCleared");
            };
            clearMedia.Click += delegate
            {
                clearCache(CacheContents.Media);
                cacheStatus.Text = Localizer.Get("CachedMediaCleared");
            };
            clearAll.Click += delegate
            {
                clearCache(CacheContents.All);
                cacheStatus.Text = Localizer.Get("AllCacheCleared");
            };
            var tab = new TabPage(Localizer.Get("Cache")) { UseVisualStyleBackColor = true };
            tab.Controls.AddRange(new Control[] { lifetimeLabel, cacheLifetime, clearPages, clearMedia, clearAll, cacheStatus });
            return tab;
        }

        internal PageAppearance Appearance
        {
            get
            {
                return new PageAppearance(fonts.SelectedIndex > 0 ? (string)fonts.SelectedItem : null,
                    textColor, backgroundColor, images.SelectedIndex == 1, linkColor,
                    ((InterfaceLanguage)language.SelectedItem).Code, CacheLifetimes[cacheLifetime.SelectedIndex]);
            }
        }

        private void PickColor(ref Color? color, Color fallback)
        {
            using (var dialog = new ColorDialog { Color = color ?? fallback, FullOpen = true })
            {
                if (dialog.ShowDialog(this) != DialogResult.OK) return;
                color = dialog.Color;
            }
            UpdatePreview();
        }

        private void UpdatePreview()
        {
            preview.ShowPage(sample, Appearance);
        }

        private void SaveSettings()
        {
            try
            {
                Appearance.Save();
                DialogResult = DialogResult.OK;
            }
            catch (IOException error) { ShowSaveError(error); }
            catch (UnauthorizedAccessException error) { ShowSaveError(error); }
        }

        private void ShowSaveError(Exception error)
        {
            MessageBox.Show(this, Localizer.Format("SaveSettingsError", error.Message),
                Text, MessageBoxButtons.OK, MessageBoxIcon.Error);
        }
    }
}
