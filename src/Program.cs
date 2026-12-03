using System;
using System.Drawing;
using System.Reflection;
using System.Windows.Forms;

[assembly: AssemblyTitle("Cofiteria")]
[assembly: AssemblyProduct("Cofiteria")]

namespace Cofiteria
{
    internal static class Program
    {
        internal static readonly Font InterfaceFont = new Font("Tahoma", 9);

        [STAThread]
        private static void Main()
        {
            PageAppearance appearance = PageAppearance.Load();
            Localizer.Initialize(appearance.LanguageCode);
            Application.EnableVisualStyles();
            Application.SetCompatibleTextRenderingDefault(true);
            Application.Run(new BrowserForm(appearance));
        }
    }
}
