using System;
using System.Collections.Generic;
using System.IO;
using System.Runtime.Serialization.Formatters.Binary;
using HarmonyLib;
using WTTG2MP.Core.Versus;

namespace WTTG2MP.Game.Modes.Versus
{
    /// <summary>
    /// The game half of the web seed (plan M8 + M9 "Same web", decisions R119) and of the knock-out's world copy: the game's own
    /// <c>[Serializable]</c> save objects through <see cref="BinaryFormatter"/>, as the game saves them. The framing, cap and checks are
    /// Core's <see cref="WebSeed"/>.
    /// </summary>
    internal static class WebSeedGame
    {
        public const int MasterKeyId = 1010, WikiId = 1919, WebSitesId = 2020;
        /// <summary>The coin counter's data id (currencyTextHook); the game saves it only after the first coin change.</summary>
        public const int CurrencyId = 1738;

        static DataLookUp Live { get { return (DataLookUp)AccessTools.Field(typeof(DataManager), "_dataLookUp").GetValue(null); } }

        /// <summary>
        /// The host's web, once its world is staged: the keys, the wikis, the sites (each site's tapped flag set to "any page tapped",
        /// what the live world uses: the game's <c>tapSites</c> writes two flags to the wrong index of the data, R119) and every wifi
        /// network. Throws when the world has no web yet.
        /// </summary>
        public static List<WebSeedEntry> TakeSeed()
        {
            DataLookUp live = Live;
            var entries = new List<WebSeedEntry>();
            Add(entries, Find(live, typeof(MasterKeyData), MasterKeyId), "MasterKeyData");
            Add(entries, Find(live, typeof(WikiSiteData), WikiId), "WikiSiteData");
            var sites = Find(live, typeof(WebSitesData), WebSitesId) as WebSitesData;
            if (sites == null) throw new InvalidOperationException("the world has no WebSitesData yet");
            var copy = (WebSitesData)Clone(sites);
            if (copy.Sites != null)
                foreach (WebSiteData s in copy.Sites)
                {
                    if (s == null || s.Pages == null) continue;
                    bool any = false;
                    foreach (WebPageData p in s.Pages) if (p != null && p.IsTapped) any = true;
                    s.IsTapped = any;
                }
            Add(entries, copy, "WebSitesData");
            DataContainer wifi;
            if (live.Data.TryGetValue(typeof(WifiNetworkData), out wifi) && wifi != null)
                foreach (KeyValuePair<int, IDataObject> kv in wifi.MyData)
                    if (kv.Value != null) entries.Add(new WebSeedEntry { Kind = "WifiNetworkData", Id = kv.Key, Data = Bytes(kv.Value) });
            return entries;
        }

        /// <summary>A fresh lookup holding the seed's objects (the guest's next world loads them instead of generating its web).</summary>
        public static DataLookUp LookUpOf(List<WebSeedEntry> entries)
        {
            var l = new DataLookUp();
            foreach (WebSeedEntry e in entries)
            {
                object o = FromBytes(e.Data);
                var d = o as IDataObject;
                if (d == null) throw new IOException("seed entry " + e.Kind + " is not a save object");
                if (o.GetType().Name != e.Kind) throw new IOException("seed entry " + e.Kind + " holds a " + o.GetType().Name);
                Put(l, o.GetType(), e.Id, d);
            }
            if (Find(l, typeof(MasterKeyData), MasterKeyId) == null || Find(l, typeof(WebSitesData), WebSitesId) == null)
                throw new IOException("the seed lacks the keys or the sites");
            return l;
        }

        /// <summary>A deep copy of the live world's in-memory save (the knock-out's checkpoint: the world at the death).</summary>
        public static DataLookUp CopyOfLive()
        {
            return (DataLookUp)Clone(Live);
        }

        public static IDataObject Find(DataLookUp l, Type t, int id)
        {
            DataContainer c;
            IDataObject o;
            return l != null && l.Data.TryGetValue(t, out c) && c != null && c.MyData.TryGetValue(id, out o) ? o : null;
        }

        /// <summary>Every object of type <typeparamref name="T"/> in the lookup.</summary>
        public static List<T> All<T>(DataLookUp l) where T : class, IDataObject
        {
            var r = new List<T>();
            DataContainer c;
            if (l == null || !l.Data.TryGetValue(typeof(T), out c) || c == null) return r;
            foreach (IDataObject o in c.MyData.Values)
            {
                var t = o as T;
                if (t != null) r.Add(t);
            }
            return r;
        }

        public static void Put(DataLookUp l, Type t, int id, IDataObject o)
        {
            DataContainer c;
            if (!l.Data.TryGetValue(t, out c) || c == null)
            {
                c = new DataContainer();
                l.Data[t] = c;
            }
            c.MyData[id] = o;
        }

        static void Add(List<WebSeedEntry> entries, IDataObject o, string kind)
        {
            if (o == null) throw new InvalidOperationException("the world has no " + kind + " yet");
            entries.Add(new WebSeedEntry { Kind = kind, Id = o.ID, Data = Bytes(o) });
        }

        static byte[] Bytes(object o)
        {
            using (var ms = new MemoryStream())
            {
                new BinaryFormatter().Serialize(ms, o);
                return ms.ToArray();
            }
        }

        static object FromBytes(byte[] b)
        {
            try
            {
                using (var ms = new MemoryStream(b)) return new BinaryFormatter().Deserialize(ms);
            }
            catch (Exception e)
            {
                throw new IOException("a seed object did not decode: " + e.Message);
            }
        }

        static object Clone(object o) { return FromBytes(Bytes(o)); }
    }
}
