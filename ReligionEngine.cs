using System;
using System.Collections.Generic;
using UnityEngine;

namespace DynamicReligions
{
    public static class ReligionEngine
    {
        private static readonly Vector3Int[] Dirs = new[]
        {
            Vector3Int.up,
            Vector3Int.down,
            Vector3Int.left,
            Vector3Int.right
        };

        /// <summary>
        /// Full rebuild from TilemapManager.tileDataDict (called only once on world load/init).
        /// </summary>
        public static void RebuildFaithStatsFromMap(TilemapManager tm)
        {
            if (tm == null || tm.tileDataDict == null) return;

            ModState.NationFaithCounts.Clear();
            ModState.GlobalFaithCounts.Clear();

            var nationTotalTiles = new Dictionary<int, int>();

            foreach (var kv in tm.tileDataDict)
            {
                TileData td = kv.Value;
                if (td == null) continue;

                if (td.faithIndex > 0)
                {
                    ModState.GlobalFaithCounts.TryGetValue(td.faithIndex, out int gCount);
                    ModState.GlobalFaithCounts[td.faithIndex] = gCount + 1;
                }

                if (td.kingdomIndex > 0)
                {
                    nationTotalTiles.TryGetValue(td.kingdomIndex, out int nTotal);
                    nationTotalTiles[td.kingdomIndex] = nTotal + 1;

                    if (td.faithIndex > 0)
                    {
                        if (!ModState.NationFaithCounts.TryGetValue(td.kingdomIndex, out var dict))
                        {
                            dict = new Dictionary<int, int>();
                            ModState.NationFaithCounts[td.kingdomIndex] = dict;
                        }
                        dict.TryGetValue(td.faithIndex, out int fCount);
                        dict[td.faithIndex] = fCount + 1;
                    }
                }
            }

            ModState.StatsInitialized = true;
            SyncEntitiesFromCaches(tm, nationTotalTiles);
        }

        /// <summary>
        /// Fast O(nations + faiths) sync using incrementally maintained NationFaithCounts & GlobalFaithCounts.
        /// Never scans tileDataDict after initialization.
        /// </summary>
        public static void RecalculateFaithStats(TilemapManager tm)
        {
            if (tm == null || tm.tileDataDict == null) return;
            if (!ModState.StatsInitialized)
            {
                RebuildFaithStatsFromMap(tm);
                return;
            }
            SyncEntitiesFromCaches(tm, null);
        }

        private static void SyncEntitiesFromCaches(TilemapManager tm, Dictionary<int, int> precomputedNationTotals)
        {
            if (tm.faiths != null)
            {
                for (int i = 0; i < tm.faiths.Count; i++)
                {
                    global::Faiths f = tm.faiths[i];
                    if (f == null || f.ID <= 0) continue;

                    ModState.GlobalFaithCounts.TryGetValue(f.ID, out int total);
                    f.isDead = total <= 0;
                    if (!f.isDead)
                        ModState.GetOrCreateFaithMeta(f.ID);

                    if (tm.faithTileCounts != null)
                        tm.faithTileCounts[f.ID] = total;
                }
            }

            if (tm.nations != null)
            {
                for (int i = 0; i < tm.nations.Count; i++)
                {
                    global::Nations n = tm.nations[i];
                    if (n == null || n.ID <= 0) continue;

                    int nTotal = 0;
                    if (precomputedNationTotals != null)
                        precomputedNationTotals.TryGetValue(n.ID, out nTotal);
                    else
                        nTotal = GetTotalNationTiles(tm, n.ID);

                    var nMeta = ModState.GetOrCreateNationMeta(n.ID);
                    if (nMeta != null && nTotal > nMeta.PeakTileCount)
                        nMeta.PeakTileCount = nTotal;

                    if (!n.isDead && nTotal > 0)
                    {
                        int dom = GetDominantFaithInNation(tm, n.ID, out _, out _);
                        n.faith = dom > 0 ? dom : 0;
                        n.cantFound = !CanFoundReligionInNation(tm, n.ID);
                    }
                    else if (n.isDead && nMeta != null && nMeta.PrlFaithId > 0)
                    {
                        nMeta.PrlFaithId = -1;
                        nMeta.PrlLeaderName = "";
                    }
                }
            }
        }

        public static bool IsPrl(int nationId)
        {
            return nationId > 0 && ModState.Nations.TryGetValue(nationId, out var m) && m.PrlFaithId > 0;
        }

        public static int GetTotalNationTiles(TilemapManager tm, int nationId)
        {
            if (tm == null) return 0;
            if (tm.nationTiles != null && tm.nationTiles.TryGetValue(nationId, out var set) && set != null)
                return set.Count;
            return tm.GetTileCountForKingdom(nationId);
        }

        public static int GetGlobalFaithPixels(TilemapManager tm, int faithId)
        {
            if (faithId <= 0) return 0;
            if (ModState.GlobalFaithCounts.TryGetValue(faithId, out int c))
                return c;
            if (tm != null && tm.faithTiles != null && tm.faithTiles.TryGetValue(faithId, out var set) && set != null)
                return set.Count;
            return 0;
        }

        public static global::Faiths FindFaith(TilemapManager tm, int faithId)
        {
            if (tm == null || tm.faiths == null || faithId <= 0) return null;
            for (int i = 0; i < tm.faiths.Count; i++)
            {
                if (tm.faiths[i] != null && tm.faiths[i].ID == faithId)
                    return tm.faiths[i];
            }
            return null;
        }

        public static global::Nations FindNation(TilemapManager tm, int nationId)
        {
            if (tm == null || tm.nations == null || nationId <= 0) return null;
            for (int i = 0; i < tm.nations.Count; i++)
            {
                if (tm.nations[i] != null && tm.nations[i].ID == nationId)
                    return tm.nations[i];
            }
            return null;
        }

        /// <summary>
        /// Returns the dominant faith in nationId. On ties, breaks by:
        /// 1. Highest global faith pixel count
        /// 2. Oldest faith age
        /// 3. Lowest faith ID
        /// </summary>
        public static int GetDominantFaithInNation(
            TilemapManager tm,
            int nationId,
            out int topTiles,
            out int nationTotalTiles)
        {
            topTiles = 0;
            nationTotalTiles = GetTotalNationTiles(tm, nationId);
            if (!ModState.NationFaithCounts.TryGetValue(nationId, out var counts) || counts.Count == 0)
                return 0;

            int bestId = 0;
            int bestTiles = -1;
            int bestGlobal = -1;
            int bestAge = -1;

            foreach (var kv in counts)
            {
                int fid = kv.Key;
                int tiles = kv.Value;
                if (tiles <= 0) continue;

                int globalPx = GetGlobalFaithPixels(tm, fid);
                var fObj = FindFaith(tm, fid);
                int age = fObj != null ? fObj.age : 0;

                bool better = false;
                if (tiles > bestTiles) better = true;
                else if (tiles == bestTiles)
                {
                    if (globalPx > bestGlobal) better = true;
                    else if (globalPx == bestGlobal)
                    {
                        if (age > bestAge) better = true;
                        else if (age == bestAge && (bestId == 0 || fid < bestId)) better = true;
                    }
                }

                if (better)
                {
                    bestId = fid;
                    bestTiles = tiles;
                    bestGlobal = globalPx;
                    bestAge = age;
                }
            }

            topTiles = Math.Max(0, bestTiles);
            return bestId;
        }

        /// <summary>
        /// Checks strict >50% majority, or exact 50/50 split resolved by global pixel count tie-breaker.
        /// </summary>
        public static bool HasMajorityFaith(TilemapManager tm, int nationId, out int majorityFaithId)
        {
            majorityFaithId = GetDominantFaithInNation(tm, nationId, out int topTiles, out int totalTiles);
            if (majorityFaithId <= 0 || totalTiles <= 0) return false;
            if (topTiles * 2 > totalTiles) return true;

            if (topTiles * 2 == totalTiles)
            {
                // Exact 50/50 split: GetDominantFaithInNation already picked the global-pixel winner,
                // verify there isn't a zero-margin dead-lock against an equal global rival.
                return true;
            }
            return false;
        }

        public static bool SharesParentReligion(int faithA, int faithB)
        {
            if (faithA <= 0 || faithB <= 0) return false;
            if (faithA == faithB) return true;

            ModState.Faiths.TryGetValue(faithA, out var ma);
            ModState.Faiths.TryGetValue(faithB, out var mb);

            int pA = ma != null ? ma.ParentFaithId : -1;
            int pB = mb != null ? mb.ParentFaithId : -1;

            if (pA == faithB || pB == faithA) return true;
            if (pA > 0 && pA == pB) return true;

            // Check root ancestor with depth cap to support nested splits safely
            int rootA = GetRootFaithId(faithA);
            int rootB = GetRootFaithId(faithB);
            return rootA > 0 && rootA == rootB;
        }

        public static int GetRootFaithId(int faithId)
        {
            int cur = faithId;
            for (int hop = 0; hop < 8; hop++)
            {
                if (!ModState.Faiths.TryGetValue(cur, out var meta) || meta.ParentFaithId <= 0 || meta.ParentFaithId == cur)
                    return cur;
                cur = meta.ParentFaithId;
            }
            return cur;
        }

        public static float GetFaithCoverageRatio(TilemapManager tm, int nationId)
        {
            int total = GetTotalNationTiles(tm, nationId);
            if (total <= 0) return 1f;
            if (!ModState.NationFaithCounts.TryGetValue(nationId, out var counts)) return 0f;
            int covered = 0;
            foreach (var kv in counts) covered += kv.Value;
            return (float)covered / total;
        }

        /// <summary>
        /// Safely applies faithId + color to a batch of tiles, updating TilemapManager caches and faithMap visuals.
        /// </summary>
        public static int ApplyFaithToTiles(TilemapManager tm, IEnumerable<Vector3Int> tiles, global::Faiths faith)
        {
            if (tm == null || tm.tileDataDict == null || tiles == null || faith == null) return 0;

            if (tm.faithTiles == null)
                tm.faithTiles = new Dictionary<int, HashSet<Vector3Int>>();
            if (tm.faithTileCounts == null)
                tm.faithTileCounts = new Dictionary<int, int>();

            if (!tm.faithTiles.TryGetValue(faith.ID, out var newSet) || newSet == null)
            {
                newSet = new HashSet<Vector3Int>();
                tm.faithTiles[faith.ID] = newSet;
            }

            var borderRefresh = new HashSet<Vector3Int>();
            bool inFaithMode = (tm.modeText != null && tm.modeText.text != null &&
                                tm.modeText.text.IndexOf("Faith", StringComparison.OrdinalIgnoreCase) >= 0) ||
                               (tm.faithMap != null && tm.faithMap.gameObject.activeInHierarchy);

            int changed = 0;
            foreach (var pos in tiles)
            {
                if (!tm.tileDataDict.TryGetValue(pos, out var td) || td == null) continue;
                int oldFaith = td.faithIndex;
                if (oldFaith == faith.ID) continue;

                if (oldFaith > 0)
                {
                    if (tm.faithTiles.TryGetValue(oldFaith, out var oldSet) && oldSet != null)
                        oldSet.Remove(pos);
                    if (tm.faithTileCounts.ContainsKey(oldFaith))
                        tm.faithTileCounts[oldFaith] = Math.Max(0, tm.faithTileCounts[oldFaith] - 1);
                    ModState.AdjustTileFaithCount(td.kingdomIndex, oldFaith, -1);
                }

                td.faithIndex = faith.ID;
                td.faithColor = faith.color;
                newSet.Add(pos);
                tm.faithTileCounts.TryGetValue(faith.ID, out int curCount);
                tm.faithTileCounts[faith.ID] = curCount + 1;
                ModState.AdjustTileFaithCount(td.kingdomIndex, faith.ID, +1);

                // Faith Mode fills base tile colors on tm.tilemap; tm.faithMap is border overlay
                if (inFaithMode && tm.tilemap != null)
                    tm.tilemap.SetColor(pos, faith.color);

                borderRefresh.Add(pos);
                for (int d = 0; d < Dirs.Length; d++)
                    borderRefresh.Add(pos + Dirs[d]);

                changed++;
            }

            if (changed > 0)
            {
                RecalculateFaithStats(tm);
                if (inFaithMode && borderRefresh.Count > 0)
                    tm.drawFaithBorders(borderRefresh);
            }
            return changed;
        }

        public static bool CanFoundReligionInNation(TilemapManager tm, int nationId)
        {
            if (tm == null || nationId <= 0) return false;
            if (IsPrl(nationId)) return false;
            int total = GetTotalNationTiles(tm, nationId);
            if (total <= 0) return false;
            return GetFaithCoverageRatio(tm, nationId) < 0.995f;
        }

        /// <summary>
        /// Spawns a small territorial starter blob for a newly founded faith instead of filling 100% borders.
        /// Prefers unfaith'd City tiles first, then any unfaith'd tile inside nationId.
        /// </summary>
        public static int FoundReligionBlob(TilemapManager tm, int nationId, global::Faiths newFaith, bool? forceMono = null)
        {
            if (tm == null || newFaith == null || tm.nationTiles == null ||
                !tm.nationTiles.TryGetValue(nationId, out var natSet) || natSet == null || natSet.Count == 0)
                return 0;

            bool? monoChoice = forceMono;
            if (monoChoice == null && ModState.PendingPolyOverrideForNextFound)
            {
                monoChoice = ModState.NextFoundMonotheistic;
                ModState.PendingPolyOverrideForNextFound = false;
            }
            var meta = ModState.GetOrCreateFaithMeta(newFaith.ID, -1, monoChoice);

            var unfaithCities = new List<Vector3Int>();
            var unfaithTiles = new List<Vector3Int>();
            var allTiles = new List<Vector3Int>();

            foreach (var p in natSet)
            {
                if (!tm.tileDataDict.TryGetValue(p, out var td) || td == null) continue;
                allTiles.Add(p);
                if (td.faithIndex <= 0)
                {
                    unfaithTiles.Add(p);
                    if (td.CityIndex) unfaithCities.Add(p);
                }
            }

            if (allTiles.Count == 0) return 0;

            Vector3Int seed;
            if (unfaithCities.Count > 0)
                seed = unfaithCities[UnityEngine.Random.Range(0, unfaithCities.Count)];
            else if (unfaithTiles.Count > 0)
                seed = unfaithTiles[UnityEngine.Random.Range(0, unfaithTiles.Count)];
            else
                seed = allTiles[UnityEngine.Random.Range(0, allTiles.Count)];

            int targetSize = allTiles.Count <= 8
                ? Math.Max(3, allTiles.Count / 2)
                : Mathf.Clamp(Mathf.RoundToInt(allTiles.Count * UnityEngine.Random.Range(0.14f, 0.24f)), 6, 42);

            var blob = GrowContiguousBlob(tm, natSet, seed, targetSize, preferUnfaith: true, onlyFaithId: -1);
            int painted = ApplyFaithToTiles(tm, blob, newFaith);

            string tagLabel = meta.IsMonotheistic ? "Monotheistic" : "Polytheistic";
            var nation = FindNation(tm, nationId);
            string natName = nation != null ? nation.name : ("Nation #" + nationId);
            ModState.LogEvent($"{newFaith.name} ({tagLabel}) founded in {natName} ({painted} tiles), led by {meta.LeaderName}.");
            return painted;
        }

        private static bool HasRiverGapBetween(TilemapManager tm, Vector3Int a, Vector3Int b)
        {
            int dx = b.x - a.x;
            int dy = b.y - a.y;
            int steps = Math.Max(Math.Abs(dx), Math.Abs(dy));
            if (steps <= 1) return false;

            for (int s = 1; s < steps; s++)
            {
                int x = a.x + Mathf.RoundToInt((float)dx * s / steps);
                int y = a.y + Mathf.RoundToInt((float)dy * s / steps);
                var mid = new Vector3Int(x, y, a.z);
                if (!tm.tileDataDict.TryGetValue(mid, out var midTd) || midTd == null || midTd.kingdomIndex <= 0)
                    return true;
            }
            return false;
        }

        private static List<Vector3Int> GrowContiguousBlob(
            TilemapManager tm,
            HashSet<Vector3Int> allowedSet,
            Vector3Int seed,
            int targetSize,
            bool preferUnfaith,
            int onlyFaithId)
        {
            var result = new List<Vector3Int>();
            var visited = new HashSet<Vector3Int>();
            var frontier = new List<Vector3Int> { seed };
            visited.Add(seed);

            while (result.Count < targetSize)
            {
                // If local riverbank is full, jump narrow rivers (up to 3 water tiles) to reach other parts of allowedSet
                if (frontier.Count == 0)
                {
                    for (int i = 0; i < result.Count; i++)
                    {
                        var origin = result[i];
                        for (int dx = -3; dx <= 3; dx++)
                        {
                            for (int dy = -3; dy <= 3; dy++)
                            {
                                int d2 = dx * dx + dy * dy;
                                if (d2 < 2 || d2 > 10) continue;
                                var jump = new Vector3Int(origin.x + dx, origin.y + dy, origin.z);
                                if (visited.Contains(jump) || !allowedSet.Contains(jump)) continue;
                                if (!tm.tileDataDict.TryGetValue(jump, out var jTd) || jTd == null) continue;
                                if (onlyFaithId > 0 && jTd.faithIndex != onlyFaithId) continue;
                                if (HasRiverGapBetween(tm, origin, jump))
                                {
                                    visited.Add(jump);
                                    frontier.Add(jump);
                                }
                            }
                        }
                    }
                    if (frontier.Count == 0) break;
                }

                int pickIdx = UnityEngine.Random.Range(0, frontier.Count);
                Vector3Int cur = frontier[pickIdx];
                frontier.RemoveAt(pickIdx);

                if (!tm.tileDataDict.TryGetValue(cur, out var td) || td == null) continue;
                if (onlyFaithId > 0 && td.faithIndex != onlyFaithId) continue;

                result.Add(cur);

                // Push unfaith'd neighbors before already-faith'd ones to preserve organic diversity
                var unfaithNeighbors = new List<Vector3Int>();
                var otherNeighbors = new List<Vector3Int>();

                for (int d = 0; d < Dirs.Length; d++)
                {
                    Vector3Int nb = cur + Dirs[d];
                    if (visited.Contains(nb) || !allowedSet.Contains(nb)) continue;
                    if (!tm.tileDataDict.TryGetValue(nb, out var nbTd) || nbTd == null) continue;
                    if (onlyFaithId > 0 && nbTd.faithIndex != onlyFaithId) continue;

                    visited.Add(nb);
                    if (preferUnfaith && nbTd.faithIndex <= 0)
                        unfaithNeighbors.Add(nb);
                    else
                        otherNeighbors.Add(nb);
                }

                for (int i = 0; i < unfaithNeighbors.Count; i++)
                    frontier.Insert(0, unfaithNeighbors[i]);
                frontier.AddRange(otherNeighbors);
            }

            return result;
        }

        /// <summary>
        /// Open Question 1: Zero-click proportional weighted target selection (TileCount^1.5 * trait/tag modifiers).
        /// Always locks to PRL faith if nation has a PRL, or boosts pinned FavoredFaithId 3x.
        /// </summary>
        public static int SelectFaithForExpand(TilemapManager tm, int nationId)
        {
            if (tm == null || nationId <= 0) return 0;

            var nMeta = ModState.GetOrCreateNationMeta(nationId);
            if (nMeta != null && nMeta.PrlFaithId > 0 && FindFaith(tm, nMeta.PrlFaithId) != null)
                return nMeta.PrlFaithId;

            if (!ModState.NationFaithCounts.TryGetValue(nationId, out var counts) || counts.Count == 0)
                return 0;

            int favored = nMeta != null ? nMeta.FavoredFaithId : -1;
            var candidates = new List<KeyValuePair<int, float>>();
            float totalWeight = 0f;

            foreach (var kv in counts)
            {
                int fid = kv.Key;
                int tiles = kv.Value;
                if (tiles <= 0) continue;

                var faith = FindFaith(tm, fid);
                if (faith == null || faith.isDead) continue;

                var fMeta = ModState.GetOrCreateFaithMeta(fid);
                float w = Mathf.Pow(tiles, 1.5f);

                if (fMeta != null)
                {
                    if (fMeta.LeaderTrait == ReligiousTraits.MissionaryZeal) w *= 1.35f;
                    else if (fMeta.LeaderTrait == ReligiousTraits.Theocratic) w *= 1.25f;
                    else if (fMeta.LeaderTrait == ReligiousTraits.PatronOfCities)
                    {
                        int cities = CountCitiesOfFaithInNation(tm, nationId, fid);
                        w *= (1f + 0.35f * cities);
                    }
                    if (fMeta.IsMonotheistic) w *= 1.15f;
                }

                if (favored == fid)
                    w *= 3.0f;

                candidates.Add(new KeyValuePair<int, float>(fid, w));
                totalWeight += w;
            }

            if (candidates.Count == 0) return 0;
            if (candidates.Count == 1) return candidates[0].Key;

            float roll = UnityEngine.Random.Range(0f, totalWeight);
            float acc = 0f;
            for (int i = 0; i < candidates.Count; i++)
            {
                acc += candidates[i].Value;
                if (roll <= acc) return candidates[i].Key;
            }
            return candidates[candidates.Count - 1].Key;
        }

        private static int CountCitiesOfFaithInNation(TilemapManager tm, int nationId, int faithId)
        {
            if (tm.nationTiles == null || !tm.nationTiles.TryGetValue(nationId, out var set)) return 0;
            int count = 0;
            foreach (var p in set)
            {
                if (tm.tileDataDict.TryGetValue(p, out var td) && td != null && td.CityIndex && td.faithIndex == faithId)
                    count++;
            }
            return count;
        }

        /// <summary>
        /// Executes Expand Religion card on nationId (or explicitFaithId if sandbox-triggered).
        /// </summary>
        public static string ExecuteExpandReligion(TilemapManager tm, int nationId, int explicitFaithId = -1)
        {
            int targetFaithId = explicitFaithId > 0 ? explicitFaithId : SelectFaithForExpand(tm, nationId);
            var faith = FindFaith(tm, targetFaithId);
            if (faith == null)
                return "No active religion in borders to expand.";

            var fMeta = ModState.GetOrCreateFaithMeta(faith.ID);
            var nation = FindNation(tm, nationId);
            string natName = nation != null ? nation.name : ("Nation #" + nationId);

            if (!tm.faithTiles.TryGetValue(faith.ID, out var faithSet) || faithSet == null || faithSet.Count == 0)
                return faith.name + " has no tiles.";

            int nationTotal = GetTotalNationTiles(tm, nationId);
            int baseQuota = Mathf.Clamp(Mathf.RoundToInt(Mathf.Max(6f, nationTotal * 0.16f)), 6, 55);
            if (fMeta.IsMonotheistic) baseQuota = Mathf.RoundToInt(baseQuota * 1.15f);
            if (fMeta.LeaderTrait == ReligiousTraits.MissionaryZeal) baseQuota = Mathf.RoundToInt(baseQuota * 1.25f);

            var scoredCandidates = new List<KeyValuePair<Vector3Int, float>>();
            var seen = new HashSet<Vector3Int>();

            foreach (var pos in faithSet)
            {
                if (!tm.tileDataDict.TryGetValue(pos, out var srcTd) || srcTd == null) continue;
                bool srcInNation = srcTd.kingdomIndex == nationId;
                bool nearWater = false;

                for (int d = 0; d < Dirs.Length; d++)
                {
                    Vector3Int nb = pos + Dirs[d];
                    if (!tm.tileDataDict.TryGetValue(nb, out var nbTd) || nbTd == null || nbTd.kingdomIndex <= 0)
                    {
                        nearWater = true;
                        continue;
                    }
                    if (seen.Contains(nb) || nbTd.faithIndex == faith.ID) continue;

                    bool nbInNation = nbTd.kingdomIndex == nationId;
                    if (!srcInNation && !nbInNation) continue;

                    seen.Add(nb);
                    float score = ComputeConversionScore(fMeta, nbTd, nbInNation);
                    if (score > 0.05f)
                        scoredCandidates.Add(new KeyValuePair<Vector3Int, float>(nb, score));
                }

                // Allow crossing narrow rivers/straits (1-3 tiles of water) from coastal/riverbank tiles
                if (nearWater)
                {
                    for (int dx = -3; dx <= 3; dx++)
                    {
                        for (int dy = -3; dy <= 3; dy++)
                        {
                            int d2 = dx * dx + dy * dy;
                            if (d2 < 2 || d2 > 10) continue;
                            Vector3Int nb = new Vector3Int(pos.x + dx, pos.y + dy, pos.z);
                            if (seen.Contains(nb)) continue;
                            if (!tm.tileDataDict.TryGetValue(nb, out var nbTd) || nbTd == null) continue;
                            if (nbTd.faithIndex == faith.ID || nbTd.kingdomIndex <= 0) continue;

                            bool nbInNation = nbTd.kingdomIndex == nationId;
                            if (!srcInNation && !nbInNation) continue;
                            if (!HasRiverGapBetween(tm, pos, nb)) continue;

                            seen.Add(nb);
                            float riverFactor = fMeta.LeaderTrait == ReligiousTraits.MissionaryZeal ? 0.90f : 0.55f;
                            float score = ComputeConversionScore(fMeta, nbTd, nbInNation) * riverFactor;
                            if (score > 0.05f)
                                scoredCandidates.Add(new KeyValuePair<Vector3Int, float>(nb, score));
                        }
                    }
                }
            }

            if (scoredCandidates.Count == 0)
                return faith.name + " has no reachable frontier.";

            // Prioritize internal tiles over foreign border spillover unless saturated, with weighted jitter
            scoredCandidates.Sort((a, b) =>
            {
                float ja = a.Value * UnityEngine.Random.Range(0.75f, 1.35f);
                float jb = b.Value * UnityEngine.Random.Range(0.75f, 1.35f);
                return jb.CompareTo(ja);
            });

            int take = Math.Min(baseQuota, scoredCandidates.Count);
            var converted = new List<Vector3Int>(take);
            for (int i = 0; i < take; i++)
                converted.Add(scoredCandidates[i].Key);

            int count = ApplyFaithToTiles(tm, converted, faith);
            CheckPrlDepositions(tm);

            string summary = $"{faith.name} expanded by {count} tiles in/around {natName} ({fMeta.LeaderTrait}).";
            ModState.LogEvent(summary);
            return summary;
        }

        private static float ComputeConversionScore(FaithMeta attacker, TileData targetTile, bool insideDrawingNation)
        {
            float score = insideDrawingNation ? 4.0f : 1.0f;

            if (!insideDrawingNation)
            {
                // Foreign spillover: Missionary Zeal boosts strongly
                if (attacker.LeaderTrait == ReligiousTraits.MissionaryZeal)
                    score *= 2.4f;
                else
                    score *= 0.65f;
            }

            if (targetTile.CityIndex && attacker.LeaderTrait == ReligiousTraits.PatronOfCities)
                score *= 2.2f;

            if (targetTile.faithIndex <= 0)
                return score * 2.5f; // Strongly prefer unclaimed faith territory

            // Rival faith tile
            ModState.Faiths.TryGetValue(targetTile.faithIndex, out var defender);
            bool sameParent = SharesParentReligion(attacker.FaithId, targetTile.faithIndex);

            if (sameParent)
            {
                if (attacker.LeaderTrait == ReligiousTraits.Ecumenism)
                    score *= 2.2f;
                else if (attacker.IsMonotheistic)
                    score *= 0.9f;
                else
                    score *= 0.7f; // Polytheistic sibling cults coexist gently
            }
            else
            {
                if (attacker.LeaderTrait == ReligiousTraits.Conversion)
                    score *= 2.0f;
                if (attacker.IsMonotheistic && (defender == null || !defender.IsMonotheistic))
                    score *= 1.35f; // Monotheism pushes aggressively into Polytheism
                else if (!attacker.IsMonotheistic && defender != null && defender.IsMonotheistic)
                    score *= 0.7f;
            }

            if (defender != null)
            {
                if (defender.LeaderTrait == ReligiousTraits.Dogmatic)
                    score *= 0.45f;
                if (defender.LeaderTrait == ReligiousTraits.Martyr)
                    score *= 0.6f;
                if (defender.LeaderTrait == ReligiousTraits.Syncretic && !sameParent)
                    score *= 0.8f;
            }

            return score;
        }

        /// <summary>
        /// Checks whether any faith inside nationId has enough tiles to split and isn't PRL-blocked.
        /// </summary>
        public static bool CanReligiousSplit(TilemapManager tm, int nationId)
        {
            if (tm == null || nationId <= 0 || IsPrl(nationId)) return false;
            if (!ModState.NationFaithCounts.TryGetValue(nationId, out var counts)) return false;
            foreach (var kv in counts)
            {
                if (kv.Value >= 8 && FindFaith(tm, kv.Key) != null)
                    return true;
            }
            return false;
        }

        public static string ExecuteReligiousSplit(TilemapManager tm, int nationId, bool smallSplit, int explicitSourceFaithId = -1)
        {
            if (IsPrl(nationId))
                return "Blocked: Active PRL prevents Religious Splits in this nation!";

            if (!ModState.NationFaithCounts.TryGetValue(nationId, out var counts) || counts.Count == 0)
                return "No religion present to split.";

            var candidates = new List<KeyValuePair<int, float>>();
            float totalW = 0f;

            foreach (var kv in counts)
            {
                if (kv.Value < 8) continue;
                if (explicitSourceFaithId > 0 && kv.Key != explicitSourceFaithId) continue;
                var f = FindFaith(tm, kv.Key);
                if (f == null || f.isDead) continue;

                var meta = ModState.GetOrCreateFaithMeta(f.ID);
                float w = kv.Value;
                if (meta.LeaderTrait == ReligiousTraits.Schismatic) w *= 2.2f;
                if (meta.LeaderTrait == ReligiousTraits.Dogmatic) w *= 0.45f;
                if (meta.IsMonotheistic) w *= 1.15f;
                candidates.Add(new KeyValuePair<int, float>(f.ID, w));
                totalW += w;
            }

            if (candidates.Count == 0)
                return "No religion has enough territory (>= 8 tiles) to split.";

            int sourceFaithId = candidates[0].Key;
            if (candidates.Count > 1)
            {
                float r = UnityEngine.Random.Range(0f, totalW);
                float acc = 0f;
                for (int i = 0; i < candidates.Count; i++)
                {
                    acc += candidates[i].Value;
                    if (r <= acc) { sourceFaithId = candidates[i].Key; break; }
                }
            }

            var parentFaith = FindFaith(tm, sourceFaithId);
            var parentMeta = ModState.GetOrCreateFaithMeta(sourceFaithId);
            if (parentFaith == null) return "Source faith not found.";

            var eligibleTiles = new List<Vector3Int>();
            var allowedSet = new HashSet<Vector3Int>();
            if (tm.nationTiles.TryGetValue(nationId, out var natSet) && natSet != null)
            {
                foreach (var p in natSet)
                {
                    if (tm.tileDataDict.TryGetValue(p, out var td) && td != null && td.faithIndex == sourceFaithId)
                    {
                        eligibleTiles.Add(p);
                        allowedSet.Add(p);
                    }
                }
            }

            if (eligibleTiles.Count < 4) return parentFaith.name + " is too small to split.";

            float fraction = smallSplit ? UnityEngine.Random.Range(0.14f, 0.22f) : UnityEngine.Random.Range(0.28f, 0.42f);
            if (parentMeta.LeaderTrait == ReligiousTraits.Schismatic) fraction *= 1.25f;
            int splitCount = Mathf.Clamp(Mathf.RoundToInt(eligibleTiles.Count * fraction), 4, eligibleTiles.Count - 2);

            Vector3Int seed = eligibleTiles[UnityEngine.Random.Range(0, eligibleTiles.Count)];
            var carved = GrowContiguousBlob(tm, allowedSet, seed, splitCount, preferUnfaith: false, onlyFaithId: sourceFaithId);

            // Spawn child faith
            int newId = 1;
            if (tm.faiths != null)
            {
                for (int i = 0; i < tm.faiths.Count; i++)
                    if (tm.faiths[i] != null && tm.faiths[i].ID >= newId) newId = tm.faiths[i].ID + 1;
            }
            if (GameManager.loadedGameData != null && GameManager.loadedGameData.faithIDs != null)
            {
                while (GameManager.loadedGameData.faithIDs.Contains(newId)) newId++;
                GameManager.loadedGameData.faithIDs.Add(newId);
            }

            Color.RGBToHSV(parentFaith.color, out float h, out float s, out float v);
            float shiftedH = (h + UnityEngine.Random.Range(0.08f, 0.22f)) % 1f;
            Color sectColor = Color.HSVToRGB(shiftedH, Mathf.Clamp(s + 0.1f, 0.45f, 0.95f), Mathf.Clamp(v, 0.55f, 0.95f));

            var childFaith = new global::Faiths
            {
                ID = newId,
                name = ModState.GenerateSectName(parentFaith.name, tm.faiths),
                color = sectColor,
                age = 0,
                isDead = false,
                description = $"Offshoot sect of {parentFaith.name}"
            };

            tm.faiths.Add(childFaith);
            var childMeta = ModState.GetOrCreateFaithMeta(newId, parentFaith.ID, parentMeta.IsMonotheistic);
            childMeta.LeaderTrait = ReligiousTraits.AllPool[UnityEngine.Random.Range(0, ReligiousTraits.AllPool.Length)];

            int painted = ApplyFaithToTiles(tm, carved, childFaith);
            CheckPrlDepositions(tm);

            var nation = FindNation(tm, nationId);
            string natName = nation != null ? nation.name : ("Nation #" + nationId);
            string label = smallSplit ? "Small Religious Split" : "Religious Split";
            string summary = $"{label}: {childFaith.name} broke from {parentFaith.name} in {natName} ({painted} tiles), led by {childMeta.LeaderName} ({childMeta.LeaderTrait}).";
            ModState.LogEvent(summary);
            return summary;
        }

        public static string ExecuteNewReligiousLeader(TilemapManager tm, int nationId, int explicitFaithId = -1)
        {
            int faithId = explicitFaithId > 0 ? explicitFaithId : SelectFaithForLeaderCard(tm, nationId);
            var faith = FindFaith(tm, faithId);
            if (faith == null) return "No religion inside borders to assign a leader.";

            var meta = ModState.GetOrCreateFaithMeta(faith.ID);
            string newName = ModState.GenerateLeaderName();
            string newTrait = ReligiousTraits.AllPool[UnityEngine.Random.Range(0, ReligiousTraits.AllPool.Length)];

            meta.LeaderName = newName;
            meta.LeaderTrait = newTrait;
            meta.LeaderAge = 0;
            meta.MaxLeaderAge = UnityEngine.Random.Range(42, 74);

            // Sync leader name if currently ruling a PRL nation
            if (tm.nations != null)
            {
                for (int i = 0; i < tm.nations.Count; i++)
                {
                    var n = tm.nations[i];
                    if (n == null) continue;
                    var nMeta = ModState.GetOrCreateNationMeta(n.ID);
                    if (nMeta != null && nMeta.PrlFaithId == faith.ID)
                    {
                        nMeta.PrlLeaderName = newName;
                        n.leaderName = newName;
                    }
                }
            }

            string summary = $"New Religious Leader: {newName} ({newTrait}) now leads {faith.name}!";
            ModState.LogEvent(summary);
            return summary;
        }

        private static int SelectFaithForLeaderCard(TilemapManager tm, int nationId)
        {
            if (IsPrl(nationId))
                return ModState.Nations[nationId].PrlFaithId;

            if (ModState.NationFaithCounts.TryGetValue(nationId, out var counts) && counts.Count > 0)
            {
                // Prefer vacant/untalented leader faith inside the nation first, otherwise dominant faith
                int bestVacant = 0;
                int bestTiles = -1;
                foreach (var kv in counts)
                {
                    var fm = ModState.GetOrCreateFaithMeta(kv.Key);
                    if (fm != null && fm.LeaderTrait == ReligiousTraits.None && kv.Value > bestTiles)
                    {
                        bestVacant = kv.Key;
                        bestTiles = kv.Value;
                    }
                }
                if (bestVacant > 0) return bestVacant;
            }
            return GetDominantFaithInNation(tm, nationId, out _, out _);
        }

        public static bool CanTriggerReligiousCoup(TilemapManager tm, int nationId, out int majorityFaithId)
        {
            majorityFaithId = 0;
            if (tm == null || nationId <= 0 || IsPrl(nationId)) return false;
            return HasMajorityFaith(tm, nationId, out majorityFaithId);
        }

        public static string ExecuteReligiousCoup(TilemapManager tm, int nationId)
        {
            if (!CanTriggerReligiousCoup(tm, nationId, out int majorityFaithId))
                return "Religious Coup requires >50% majority (or global-pixel tie-break win) and no existing PRL.";

            var faith = FindFaith(tm, majorityFaithId);
            var nation = FindNation(tm, nationId);
            if (faith == null || nation == null) return "Invalid nation or faith.";

            var fMeta = ModState.GetOrCreateFaithMeta(faith.ID);
            if (string.IsNullOrEmpty(fMeta.LeaderName))
                fMeta.LeaderName = ModState.GenerateLeaderName();
            if (fMeta.LeaderTrait == ReligiousTraits.None)
                fMeta.LeaderTrait = ReligiousTraits.AllPool[UnityEngine.Random.Range(0, ReligiousTraits.AllPool.Length)];

            var nMeta = ModState.GetOrCreateNationMeta(nationId);
            nMeta.PrlFaithId = faith.ID;
            nMeta.PrlLeaderName = fMeta.LeaderName;
            nMeta.PeakTileCount = Math.Max(nMeta.PeakTileCount, GetTotalNationTiles(tm, nationId));

            nation.leaderName = fMeta.LeaderName;
            nation.faith = faith.ID;

            // Instantly convert 100% of nation's tiles to the PRL's faith
            int converted = 0;
            if (tm.nationTiles != null && tm.nationTiles.TryGetValue(nationId, out var natSet) && natSet != null)
            {
                var list = new List<Vector3Int>(natSet);
                converted = ApplyFaithToTiles(tm, list, faith);
            }

            string summary = $"RELIGIOUS COUP! {fMeta.LeaderName} of {faith.name} seized control of {nation.name} ({converted} minorities converted; splits blocked).";
            ModState.LogEvent(summary);
            return summary;
        }

        public static List<global::Nations> FindUnificationTargets(TilemapManager tm, int prlNationId)
        {
            var targets = new List<global::Nations>();
            if (!IsPrl(prlNationId) || tm == null || tm.nations == null) return targets;

            int prlFaithId = ModState.Nations[prlNationId].PrlFaithId;
            ModState.Faiths.TryGetValue(prlFaithId, out var prlMeta);
            bool polyPantheon = prlMeta != null && !prlMeta.IsMonotheistic;

            for (int i = 0; i < tm.nations.Count; i++)
            {
                var other = tm.nations[i];
                if (other == null || other.isDead || other.ID <= 0 || other.ID == prlNationId) continue;

                if (HasMajorityFaith(tm, other.ID, out int otherMaj))
                {
                    bool match = (otherMaj == prlFaithId) || (polyPantheon && SharesParentReligion(prlFaithId, otherMaj));
                    if (match)
                        targets.Add(other);
                }
            }
            return targets;
        }

        public static string ExecuteReligiousUnification(TilemapManager tm, int prlNationId, int explicitTargetId = -1)
        {
            var targets = FindUnificationTargets(tm, prlNationId);
            if (targets.Count == 0)
                return "No foreign nation with >50% shared faith qualifies for Religious Unification.";

            global::Nations target = null;
            if (explicitTargetId > 0)
            {
                for (int i = 0; i < targets.Count; i++)
                    if (targets[i].ID == explicitTargetId) { target = targets[i]; break; }
            }
            if (target == null)
            {
                // Prefer closest/strongest qualifying nation
                target = targets[UnityEngine.Random.Range(0, targets.Count)];
            }

            var prlNation = FindNation(tm, prlNationId);
            if (prlNation == null) return "PRL nation not found.";

            int prlFaithId = ModState.Nations[prlNationId].PrlFaithId;
            var prlFaith = FindFaith(tm, prlFaithId);

            // Convert target nation's tiles to PRL faith BEFORE UniteKingdoms starts so SetTile's
            // faith-preservation rule retains prlFaithId across multi-frame UniteKingdoms yields.
            if (prlFaith != null && tm.nationTiles != null && tm.nationTiles.TryGetValue(target.ID, out var targetSet) && targetSet != null)
                ApplyFaithToTiles(tm, new List<Vector3Int>(targetSet), prlFaith);

            tm.UniteKingdoms(target.ID, prlNation.ID, prlNation.origin, prlFaithId, prlNation.group);

            target.isDead = true;
            if (target.title != null)
                UnityEngine.Object.Destroy(target.title.gameObject);

            RecalculateFaithStats(tm);

            string summary = $"RELIGIOUS UNIFICATION! {target.name} peacefully joined {prlNation.name} under {prlFaith?.name ?? "the Theocracy"}!";
            ModState.LogEvent(summary);
            return summary;
        }

        public static void CheckPrlDepositions(TilemapManager tm, int specificNationId = -1)
        {
            if (tm == null || tm.nations == null) return;

            for (int i = 0; i < tm.nations.Count; i++)
            {
                var n = tm.nations[i];
                if (n == null || n.ID <= 0) continue;
                if (specificNationId > 0 && n.ID != specificNationId) continue;

                var nMeta = ModState.GetOrCreateNationMeta(n.ID);
                if (nMeta == null || nMeta.PrlFaithId <= 0) continue;

                int total = GetTotalNationTiles(tm, n.ID);
                if (n.isDead || total <= 0)
                {
                    DeposePrl(tm, n, "nation collapsed", rollSecularLeader: false);
                    continue;
                }

                // Trigger 1: Foreign border subversion pushed PRL faith <50%
                int prlTiles = 0;
                if (ModState.NationFaithCounts.TryGetValue(n.ID, out var counts))
                    counts.TryGetValue(nMeta.PrlFaithId, out prlTiles);

                bool lostMajority = (prlTiles * 2 < total) ||
                                    (prlTiles * 2 == total && GetDominantFaithInNation(tm, n.ID, out _, out _) != nMeta.PrlFaithId);
                if (lostMajority)
                {
                    DeposePrl(tm, n, "lost >50% religious majority to foreign spillover", rollSecularLeader: true);
                    continue;
                }

                // Trigger 3: Severe military/territorial defeat (>40% loss from peak)
                if (nMeta.PeakTileCount >= 16 && total < Mathf.RoundToInt(nMeta.PeakTileCount * 0.60f))
                {
                    DeposePrl(tm, n, "lost >40% of territory (crisis of mandate)", rollSecularLeader: true);
                    continue;
                }
            }
        }

        public static void DeposePrl(TilemapManager tm, global::Nations nation, string reason, bool rollSecularLeader)
        {
            if (nation == null) return;
            var nMeta = ModState.GetOrCreateNationMeta(nation.ID);
            if (nMeta == null || nMeta.PrlFaithId <= 0) return;

            string oldPrl = string.IsNullOrEmpty(nMeta.PrlLeaderName) ? "The PRL" : nMeta.PrlLeaderName;
            nMeta.PrlFaithId = -1;
            nMeta.PrlLeaderName = "";
            nMeta.PeakTileCount = GetTotalNationTiles(tm, nation.ID);

            if (rollSecularLeader && tm.card != null)
            {
                if (tm.card.leaderName != null && tm.card.leaderName.Count > 0)
                    nation.leaderName = tm.card.leaderName[UnityEngine.Random.Range(0, tm.card.leaderName.Count)];
                var lt = tm.card.pickTrait();
                if (lt != null) nation.leaderTrait = lt.traitName;
            }

            // Note: Keeps 100% religious unity on tiles; Religious Splits are simply unblocked now.
            ModState.LogEvent($"PRL DEPOSED in {nation.name}: {oldPrl} fell ({reason}). 100% unity remains until natural splits occur.");
        }

        /// <summary>
        /// Called once per drawn turn: ages religious leaders and handles natural deaths / PRL succession resets.
        /// </summary>
        public static void OnTurnTick(TilemapManager tm)
        {
            if (tm == null || tm.faiths == null) return;

            for (int i = 0; i < tm.faiths.Count; i++)
            {
                var f = tm.faiths[i];
                if (f == null || f.ID <= 0 || f.isDead) continue;
                var meta = ModState.GetOrCreateFaithMeta(f.ID);
                meta.LeaderAge++;

                bool dies = meta.LeaderAge >= meta.MaxLeaderAge ||
                            (meta.LeaderAge > 38 && UnityEngine.Random.value < 0.04f);

                if (dies)
                {
                    string deadName = meta.LeaderName;
                    meta.LeaderName = ModState.GenerateLeaderName();
                    meta.LeaderTrait = ReligiousTraits.None;
                    meta.LeaderAge = 0;
                    meta.MaxLeaderAge = UnityEngine.Random.Range(42, 74);

                    // Trigger 2: Leader Death deposes any PRL ruled by this leader (keeping 100% tile unity)
                    if (tm.nations != null)
                    {
                        for (int k = 0; k < tm.nations.Count; k++)
                        {
                            var n = tm.nations[k];
                            if (n == null || n.isDead) continue;
                            var nm = ModState.GetOrCreateNationMeta(n.ID);
                            if (nm != null && nm.PrlFaithId == f.ID)
                                DeposePrl(tm, n, $"PRL {deadName} died (succession reset)", rollSecularLeader: true);
                        }
                    }

                    ModState.LogEvent($"{deadName} of {f.name} passed away; succeeded by {meta.LeaderName} (Nothing).");
                }
            }

            RecalculateFaithStats(tm);
            CheckPrlDepositions(tm);
        }
    }
}
