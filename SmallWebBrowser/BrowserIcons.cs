using System.Drawing;
using System.IO;

namespace SmallWebBrowser
{
    internal static class BrowserIcons
    {
        internal static readonly Bitmap Back = Load("arrow-180");
        internal static readonly Bitmap Forward = Load("arrow");
        internal static readonly Bitmap Reload = Load("arrow-circle-double-135");
        internal static readonly Bitmap Go = Load("go");
        internal static readonly Bitmap Cup = Load("cup");
        internal static readonly Bitmap Close = Load("cross");
        internal static readonly Bitmap Add = Load("plus");
        internal static readonly Bitmap Folder = Load("folder-horizontal");
        internal static readonly Bitmap StarEmpty = Load("star-empty");
        internal static readonly Bitmap Star = Load("star");

        private static Bitmap Load(string name)
        {
            using (Stream stream = typeof(BrowserIcons).Assembly.GetManifestResourceStream(
                "SmallWebBrowser.Icons." + name + ".png"))
            using (Image image = Image.FromStream(stream))
                return new Bitmap(image);
        }
    }
}
