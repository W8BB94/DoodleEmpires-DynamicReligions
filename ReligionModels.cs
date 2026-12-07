using System;
using System.Collections.Generic;
using System.IO;
using Newtonsoft.Json;
using UnityEngine;

namespace DynamicReligions
{
    public static class ReligionCardNames
    {
        public const string AdoptReligion = "Adopt Religion";
        public const string FoundReligion = "Found Religion";
        public const string ExpandReligion = "Expand Religion";
        public const string ReligiousSplit = "Religious Split";
        public const string SmallReligiousSplit = "Small Religious Split";
        public const string NewReligiousLeader = "New Religious Leader";
        public const string ReligiousCoup = "Religious Coup";
        public const string ReligiousUnification = "Religious Unification";
        public const string NewLeader = "New Leader";
    }

    public static class ReligiousTraits
    {
        public const string None = "Nothing";
        public const string Conversion = "Conversion";
        public const string Ecumenism = "Ecumenism";
        public const string MissionaryZeal = "Missionary Zeal";
        public const string SharedFaithBonus = "Shared Faith Bonus";
        public const string Schismatic = "Schismatic";
        public const string Dogmatic = "Dogmatic";
        public const string Syncretic = "Syncretic";
        public const string PatronOfCities = "Patron of Cities";
        public const string Martyr = "Martyr";
        public const string Theocratic = "Theocratic";

        public static readonly string[] AllPool = new[]
        {
            Conversion,
            Ecumenism,
            MissionaryZeal,
            SharedFaithBonus,
            Schismatic,
            Dogmatic,
            Syncretic,
            PatronOfCities,
            Martyr,
            Theocratic
        };

        public static string Describe(string trait)
        {
            switch (trait)
            {
                case Conversion: return "Faster conversion of rival-origin religions.";
                case Ecumenism: return "Faster absorption of sects sharing the same parent religion.";
                case MissionaryZeal: return "Spreads easily across foreign national borders.";
                case SharedFaithBonus: return "Buffs host nation political expansion vs co-religionists.";
                case Schismatic: return "More frequent splits with larger, surging sect blobs.";
                case Dogmatic: return "Resists rival conversion and internal splits; slower vs outsiders.";
                case Syncretic: return "Reduces multi-faith friction; blends Polytheistic & sibling sects.";
                case PatronOfCities: return "Higher expand priority and conversion around City tiles.";
                case Martyr: return "Resists total erasure when a small minority; boosts coup pressure.";
                case Theocratic: return "Higher Religious Coup weight and minor pre-PRL zeal bonus.";
                default: return "No special religious doctrine.";
            }
        }
    }

    [Serializable]
    public class FaithMeta
    {
        public int FaithId;
        public int ParentFaithId = -1;
        public bool IsMonotheistic = true;
        public string LeaderName = "";
        public string LeaderTrait = ReligiousTraits.None;
        public int LeaderAge = 0;
        public int MaxLeaderAge = 55;
    }

    [Serializable]
    public class NationMeta
    {
        public int NationId;
        public int PrlFaithId = -1;
        public string PrlLeaderName = "";
        public int PeakTileCount = 0;
        public int FavoredFaithId = -1;
    }

    [Serializable]
    public class ReligionDeckWeights
    {
        public float FoundReligion = 12f;
        public float ExpandReligion = 28f;
        public float ReligiousSplit = 10f;
        public float SmallReligiousSplit = 14f;
        public float NewReligiousLeader = 12f;
        public float ReligiousCoup = 16f;
        public float ReligiousUnification = 18f;
    }

    [Serializable]
    public class ModSavePayload
    {
        public int Version = 1;
        public List<FaithMeta> Faiths = new List<FaithMeta>();
        public List<NationMeta> Nations = new List<NationMeta>();
        public ReligionDeckWeights Weights = new ReligionDeckWeights();
        public List<string> RecentEvents = new List<string>();
    }

    public static class ModState
    {
        public static readonly Dictionary<int, FaithMeta> Faiths = new Dictionary<int, FaithMeta>();
        public static readonly Dictionary<int, NationMeta> Nations = new Dictionary<int, NationMeta>();
        public static ReligionDeckWeights Weights = new ReligionDeckWeights();
        public static readonly List<string> RecentEvents = new List<string>();

        // Cached per-nation faith distribution: nationId -> (faithId -> tileCount)
        public static readonly Dictionary<int, Dictionary<int, int>> NationFaithCounts =
            new Dictionary<int, Dictionary<int, int>>();

        // Cached global faith counts derived from tileDataDict
        public static readonly Dictionary<int, int> GlobalFaithCounts =
            new Dictionary<int, int>();

        // Transient runtime flags for Harmony hooks
        public static bool AllowFaithOverwrite = false;
        public static bool NextAdoptIsFoundBlob = false;
        public static bool PendingCustomCardExecution = false;
        public static string PendingCustomCardName = null;
        public static int PendingDrawNationId = -1;
        public static string PendingLoadFilePath = null;
        public static string LastCardTitle = "";
        public static string LastCardSummary = "";
        public static bool PendingPolyOverrideForNextFound = false;
        public static bool NextFoundMonotheistic = true;
        public static bool StatsDirty = false;

        private static readonly string[] LeaderPrefixes = new[]
        {
            "High Priest", "Archon", "Patriarch", "Matriarch", "Hierophant",
            "Oracle", "Prophet", "Elder", "Pontiff", "Seer", "Prelate", "Acolyte"
        };

        private static readonly string[] LeaderRoots = new[]
        {
            "Aurelius", "Kaelen", "Seraphina", "Theron", "Valen", "Miriam",
            "Cyrus", "Nadia", "Solon", "Elowen", "Darius", "Lyra",
            "Malachi", "Talia", "Orin", "Zara", "Cassian", "Vesper"
        };

        private static readonly string[] SectPrefixes = new[]
        {
            "Reformed", "Orthodox", "New", "Pure", "True", "Eastern", "Western", "Ascetic", "Sacred", "Free"
        };

        private static readonly string[] SectSuffixes = new[]
        {
            "Sect", "Creed", "Order", "Covenant", "Rite", "Way", "Schism", "Communion"
        };

        public static void Reset()
        {
            Faiths.Clear();
            Nations.Clear();
            NationFaithCounts.Clear();
            GlobalFaithCounts.Clear();
            RecentEvents.Clear();
            AllowFaithOverwrite = false;
            NextAdoptIsFoundBlob = false;
            PendingCustomCardExecution = false;
            PendingCustomCardName = null;
            PendingDrawNationId = -1;
            LastCardTitle = "";
            LastCardSummary = "";
            PendingPolyOverrideForNextFound = false;
        }

        public static void LogEvent(string msg)
        {
            if (string.IsNullOrEmpty(msg)) return;
            RecentEvents.Insert(0, msg);
            if (RecentEvents.Count > 18)
                RecentEvents.RemoveAt(RecentEvents.Count - 1);
            MelonLoader.MelonLogger.Msg("[DynamicReligions] " + msg);
        }

        public static FaithMeta GetOrCreateFaithMeta(int faithId, int parentFaithId = -1, bool? isMono = null)
        {
            if (faithId <= 0) return null;
            if (!Faiths.TryGetValue(faithId, out var meta))
            {
                bool mono = isMono ?? (UnityEngine.Random.value >= 0.4f);
                meta = new FaithMeta
                {
                    FaithId = faithId,
                    ParentFaithId = parentFaithId,
                    IsMonotheistic = mono,
                    LeaderName = GenerateLeaderName(),
                    LeaderTrait = ReligiousTraits.None,
                    LeaderAge = 0,
                    MaxLeaderAge = UnityEngine.Random.Range(42, 72)
                };
                Faiths[faithId] = meta;
            }
            return meta;
        }

        public static NationMeta GetOrCreateNationMeta(int nationId)
        {
            if (nationId <= 0) return null;
            if (!Nations.TryGetValue(nationId, out var meta))
            {
                meta = new NationMeta
                {
                    NationId = nationId,
                    PrlFaithId = -1,
                    PrlLeaderName = "",
                    PeakTileCount = 0,
                    FavoredFaithId = -1
                };
                Nations[nationId] = meta;
            }
            return meta;
        }

        public static string GenerateLeaderName()
        {
            string p = LeaderPrefixes[UnityEngine.Random.Range(0, LeaderPrefixes.Length)];
            string r = LeaderRoots[UnityEngine.Random.Range(0, LeaderRoots.Length)];
            return p + " " + r;
        }

        public static string GenerateSectName(string parentName, List<global::Faiths> existing)
        {
            var used = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            if (existing != null)
            {
                for (int i = 0; i < existing.Count; i++)
                {
                    if (!string.IsNullOrEmpty(existing[i].name))
                        used.Add(existing[i].name);
                }
            }

            string cleanParent = string.IsNullOrEmpty(parentName) ? "Faith" : parentName.Trim();
            for (int attempt = 0; attempt < 25; attempt++)
            {
                string candidate = (attempt % 2 == 0)
                    ? SectPrefixes[UnityEngine.Random.Range(0, SectPrefixes.Length)] + " " + cleanParent
                    : cleanParent + " " + SectSuffixes[UnityEngine.Random.Range(0, SectSuffixes.Length)];
                if (!used.Contains(candidate))
                    return candidate;
            }
            return cleanParent + " #" + UnityEngine.Random.Range(10, 99);
        }

        public static string GetSidecarPath(string deSavePath)
        {
            if (string.IsNullOrEmpty(deSavePath)) return null;
            return deSavePath + ".religions.json";
        }

        public static void SaveSidecar(string deSavePath)
        {
            string sidecar = GetSidecarPath(deSavePath);
            if (string.IsNullOrEmpty(sidecar)) return;
            try
            {
                var payload = new ModSavePayload
                {
                    Weights = Weights,
                    RecentEvents = new List<string>(RecentEvents)
                };
                foreach (var kv in Faiths) payload.Faiths.Add(kv.Value);
                foreach (var kv in Nations) payload.Nations.Add(kv.Value);

                File.WriteAllText(sidecar, JsonConvert.SerializeObject(payload, Formatting.Indented));
            }
            catch (Exception ex)
            {
                MelonLoader.MelonLogger.Error("Failed saving religion sidecar: " + ex);
            }
        }

        public static bool LoadSidecar(string deSavePath)
        {
            string sidecar = GetSidecarPath(deSavePath);
            if (string.IsNullOrEmpty(sidecar) || !File.Exists(sidecar))
                return false;
            try
            {
                string json = File.ReadAllText(sidecar);
                var payload = JsonConvert.DeserializeObject<ModSavePayload>(json);
                if (payload == null) return false;

                Faiths.Clear();
                Nations.Clear();
                if (payload.Faiths != null)
                {
                    foreach (var f in payload.Faiths)
                    {
                        if (f != null && f.FaithId > 0) Faiths[f.FaithId] = f;
                    }
                }
                if (payload.Nations != null)
                {
                    foreach (var n in payload.Nations)
                    {
                        if (n != null && n.NationId > 0) Nations[n.NationId] = n;
                    }
                }
                if (payload.Weights != null)
                    Weights = payload.Weights;
                RecentEvents.Clear();
                if (payload.RecentEvents != null)
                    RecentEvents.AddRange(payload.RecentEvents);
                return true;
            }
            catch (Exception ex)
            {
                MelonLoader.MelonLogger.Error("Failed loading religion sidecar: " + ex);
                return false;
            }
        }
    }
}
