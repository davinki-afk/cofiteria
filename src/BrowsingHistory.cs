using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Text;
using System.Threading;

namespace Cofiteria
{
    internal sealed class HistoryVisit
    {
        internal readonly DateTime VisitedUtc;
        internal readonly Uri Location;

        internal HistoryVisit(DateTime visitedUtc, Uri location)
        {
            VisitedUtc = visitedUtc;
            Location = location;
        }

        internal string ToFileLine()
        {
            return VisitedUtc.Ticks.ToString(CultureInfo.InvariantCulture) + "\t" + Location.OriginalString;
        }
    }

    internal sealed class BrowsingHistory
    {
        private readonly string path = Path.Combine(
            Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
            "SmallWebBrowser", "history.tsv");

        internal void Record(Uri location)
        {
            if (!CanReopen(location)) return;
            var visit = new HistoryVisit(DateTime.UtcNow, location);
            WithFileLock(delegate
            {
                Directory.CreateDirectory(Path.GetDirectoryName(path));
                File.AppendAllText(path, visit.ToFileLine() + Environment.NewLine, Encoding.UTF8);
                return true;
            });
        }

        internal List<HistoryVisit> Read()
        {
            return WithFileLock(ReadFile);
        }

        internal List<HistoryVisit> ClearSince(DateTime sinceUtc)
        {
            return WithFileLock(delegate
            {
                if (sinceUtc == DateTime.MinValue)
                {
                    try { File.Delete(path); }
                    catch (DirectoryNotFoundException) { }
                    return new List<HistoryVisit>();
                }

                List<HistoryVisit> visits = ReadFile();
                if (visits.RemoveAll(visit => visit.VisitedUtc >= sinceUtc) == 0) return visits;
                if (visits.Count == 0)
                {
                    File.Delete(path);
                }
                else
                {
                    string temporary = path + "." + Guid.NewGuid().ToString("N") + ".tmp";
                    try
                    {
                        File.WriteAllLines(temporary, visits.ConvertAll(visit => visit.ToFileLine()), Encoding.UTF8);
                        File.Replace(temporary, path, null);
                    }
                    finally { if (File.Exists(temporary)) File.Delete(temporary); }
                }
                return visits;
            });
        }

        private List<HistoryVisit> ReadFile()
        {
            var visits = new List<HistoryVisit>();
            try
            {
                foreach (string line in File.ReadLines(path, Encoding.UTF8))
                {
                    int separator = line.IndexOf('\t');
                    long ticks;
                    if (separator <= 0 ||
                        !Int64.TryParse(line.Substring(0, separator), NumberStyles.None, CultureInfo.InvariantCulture, out ticks) ||
                        ticks < DateTime.MinValue.Ticks || ticks > DateTime.MaxValue.Ticks)
                        continue;

                    try
                    {
                        Uri location = Address.Parse(line.Substring(separator + 1));
                        if (CanReopen(location)) visits.Add(new HistoryVisit(new DateTime(ticks, DateTimeKind.Utc), location));
                    }
                    catch (FormatException) { }
                    catch (NotSupportedException) { }
                }
            }
            catch (FileNotFoundException) { }
            catch (DirectoryNotFoundException) { }
            return visits;
        }

        private static bool CanReopen(Uri location)
        {
            return Address.IsSmallWeb(location) && location.UserInfo.Length == 0 &&
                (location.Scheme != "spartan" || location.Query.Length <= 1);
        }

        private static T WithFileLock<T>(Func<T> action)
        {
            using (var mutex = new Mutex(false, "Local\\SmallWebBrowser.BrowsingHistory"))
            {
                try
                {
                    if (!mutex.WaitOne(1000)) throw new IOException(Localizer.Get("HistoryBusy"));
                }
                catch (AbandonedMutexException) { }

                try { return action(); }
                finally { mutex.ReleaseMutex(); }
            }
        }
    }
}
