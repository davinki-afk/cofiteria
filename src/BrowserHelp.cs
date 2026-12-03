using System;
using System.IO;
using System.Runtime.InteropServices;
using System.Windows.Forms;

namespace Cofiteria
{
    internal static class BrowserHelp
    {
        private const uint DisplayContents = 0x0001;

        [DllImport("hhctrl.ocx", EntryPoint = "HtmlHelpW", CharSet = CharSet.Unicode, ExactSpelling = true)]
        private static extern IntPtr HtmlHelp(IntPtr owner, string file, uint command, UIntPtr data);

        internal static void Show(Form owner, string topic = "intro.html")
        {
            string language = Localizer.Current.Code;
            string path = Path.Combine(Application.StartupPath, "help", "Cofiteria." + language + ".chm");
            if (File.Exists(path))
            {
                try
                {
                    if (HtmlHelp(owner.Handle, path + "::/" + language + "/" + topic, DisplayContents, UIntPtr.Zero) != IntPtr.Zero)
                        return;
                }
                catch (DllNotFoundException) { }
                catch (EntryPointNotFoundException) { }
            }

            MessageBox.Show(owner, Localizer.Format("HelpUnavailable", path),
                Localizer.Get("Help"), MessageBoxButtons.OK, MessageBoxIcon.Warning);
        }
    }
}
