using System;
using System.IO;
using System.Security.Cryptography;
using System.Text;
using System.Threading;

namespace Cofiteria
{
    internal sealed class CertificatePins
    {
        private readonly string directory = Path.Combine(
            Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
            "SmallWebBrowser", "certificates");

        internal void Verify(string host, int port, string fingerprint)
        {
            string endpoint = Address.HostForUri(host) + ":" + port;
            string key;
            using (SHA256 sha256 = SHA256.Create())
                key = BitConverter.ToString(sha256.ComputeHash(Encoding.UTF8.GetBytes(endpoint))).Replace("-", "");

            using (var mutex = new Mutex(false, "Local\\SmallWebBrowser.CertificatePins"))
            {
                try
                {
                    if (!mutex.WaitOne(5000)) throw new IOException(Localizer.Get("CertificateStoreBusy"));
                }
                catch (AbandonedMutexException) { }

                try
                {
                    string path = Path.Combine(directory, key + ".pin");
                    Directory.CreateDirectory(directory);
                    if (File.Exists(path))
                    {
                        string trusted = File.ReadAllText(path).Trim();
                        if (!String.Equals(trusted, fingerprint, StringComparison.Ordinal))
                            throw new IOException(Localizer.Format("CertificateChanged", endpoint, trusted, fingerprint, path));
                        return;
                    }

                    string temporary = Path.Combine(directory, Guid.NewGuid().ToString("N") + ".tmp");
                    try
                    {
                        File.WriteAllText(temporary, fingerprint + Environment.NewLine, Encoding.ASCII);
                        File.Move(temporary, path);
                    }
                    finally { if (File.Exists(temporary)) File.Delete(temporary); }
                }
                finally { mutex.ReleaseMutex(); }
            }
        }
    }
}
