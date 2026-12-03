using System;
using System.Collections.Generic;

namespace Cofiteria
{
    internal enum CacheLifetime
    {
        Session = -1,
        Disabled = 0,
        OneMinute = 1,
        FiveMinutes = 5,
        FifteenMinutes = 15,
        ThirtyMinutes = 30,
        OneHour = 60,
        OneDay = 1440
    }

    [Flags]
    internal enum CacheContents { Pages = 1, Media = 2, All = Pages | Media }

    internal sealed class ResponseCache
    {
        private const int EntryLimit = 16;
        internal const int MediaBytesLimit = 24 * 1024 * 1024;

        private sealed class Entry
        {
            internal readonly string Key;
            internal readonly Page Page;
            internal readonly DateTime StoredAt = DateTime.UtcNow;

            internal Entry(string key, Page page)
            {
                Key = key;
                Page = page;
            }
        }

        private readonly object gate = new object();
        private readonly List<Entry> entries = new List<Entry>();
        private readonly int downloadBytesLimit;
        private CacheLifetime lifetime;
        private int downloadBytes;
        private bool retired;

        internal ResponseCache(CacheLifetime lifetime, int downloadBytesLimit = 0)
        {
            this.lifetime = lifetime;
            this.downloadBytesLimit = downloadBytesLimit;
        }

        internal Page Find(Uri location, bool preferRequestedAddress = false)
        {
            string key = location.OriginalString;
            lock (gate)
            {
                PruneExpiredEntries();
                int index = preferRequestedAddress ? entries.FindLastIndex(entry => entry.Key == key) : -1;
                if (index < 0)
                    index = entries.FindLastIndex(entry => entry.Key == key || entry.Page.Location.OriginalString == key);
                if (index < 0) return null;
                var match = entries[index];
                entries.RemoveAt(index);
                entries.Add(match);
                return match.Page;
            }
        }

        internal void Store(Uri requested, Page page)
        {
            int bytes = page.Download == null ? 0 : page.Download.Length;
            if (bytes > downloadBytesLimit) return;
            // Keep the original URL spelling because Gopher selectors are opaque.
            string key = requested.OriginalString;
            lock (gate)
            {
                if (retired || lifetime == CacheLifetime.Disabled) return;
                PruneExpiredEntries();
                int index = entries.FindIndex(entry => entry.Key == key);
                if (index >= 0) RemoveAt(index);
                while (entries.Count >= EntryLimit || bytes > downloadBytesLimit - downloadBytes)
                    RemoveAt(0);
                entries.Add(new Entry(key, page));
                downloadBytes += bytes;
            }
        }

        internal void SetLifetime(CacheLifetime value)
        {
            lock (gate)
            {
                // A longer lifetime must not revive entries that have already expired.
                PruneExpiredEntries();
                lifetime = value;
                PruneExpiredEntries();
            }
        }

        internal void ExpireEntries()
        {
            lock (gate) PruneExpiredEntries();
        }

        internal void Retire()
        {
            lock (gate)
            {
                // Loads that captured this cache before clearing it cannot refill it.
                retired = true;
                entries.Clear();
                downloadBytes = 0;
            }
        }

        private void PruneExpiredEntries()
        {
            if (lifetime == CacheLifetime.Session || entries.Count == 0) return;
            DateTime cutoff = DateTime.UtcNow.AddMinutes(-(int)lifetime);
            for (int i = entries.Count - 1; i >= 0; i--)
                if (lifetime == CacheLifetime.Disabled || entries[i].StoredAt <= cutoff) RemoveAt(i);
        }

        private void RemoveAt(int index)
        {
            byte[] download = entries[index].Page.Download;
            if (download != null) downloadBytes -= download.Length;
            entries.RemoveAt(index);
        }
    }
}
