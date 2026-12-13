using System;
using System.Collections.Generic;
using System.IO;
using System.Reflection;
using HarmonyLib;
using UnityEngine;

namespace DynamicReligions
{
    public static class PatchInstaller
    {
        public static void ApplyAll(HarmonyLib.Harmony harmony)
        {
            harmony.PatchAll(typeof(TilemapPatches));
            harmony.PatchAll(typeof(DrawCardPatches));
            harmony.PatchAll(typeof(MouseBrushPatches));
            harmony.PatchAll(typeof(SaveLoadPatches));
        }
    }

    [HarmonyPatch(typeof(TilemapManager))]
    internal static class TilemapPatches
    {
        // Preserves independent territorial faith layer during political border painting/conquest
        [HarmonyPatch(nameof(TilemapManager.SetTile))]
        [HarmonyPrefix]
        public static void SetTilePrefix(
            TilemapManager __instance,
            Vector3Int tilePosition,
            int kingdomIndex,
            int originIndex,
            ref int faithIndex,
            int groupIndex,
            out (bool hadPrev, int oldK, int oldF) __state)
        {
            ModState.CachedTileMan = __instance;
            __state = (false, 0, 0);

            if (__instance.tileDataDict != null &&
                __instance.tileDataDict.TryGetValue(tilePosition, out var existing) &&
                existing != null)
            {
                __state = (true, existing.kingdomIndex, existing.faithIndex);
                if (!ModState.AllowFaithOverwrite)
                    faithIndex = kingdomIndex <= 0 ? 0 : existing.faithIndex;
            }
            else if (!ModState.AllowFaithOverwrite)
            {
                faithIndex = 0;
            }
        }

        [HarmonyPatch(nameof(TilemapManager.SetTile))]
        [HarmonyPostfix]
        public static void SetTilePostfix(
            int kingdomIndex,
            int faithIndex,
            (bool hadPrev, int oldK, int oldF) __state)
        {
            if (ModState.StatsInitialized)
            {
                if (__state.hadPrev && __state.oldF > 0 && (__state.oldK != kingdomIndex || __state.oldF != faithIndex))
                    ModState.AdjustTileFaithCount(__state.oldK, __state.oldF, -1);

                if (faithIndex > 0 && (!__state.hadPrev || __state.oldK != kingdomIndex || __state.oldF != faithIndex))
                    ModState.AdjustTileFaithCount(kingdomIndex, faithIndex, +1);
            }
            ModState.StatsDirty = true;
        }

        // Intercept AdoptFaith when triggered by Found Religion so it seeds a blob instead of 100% fill
        [HarmonyPatch(nameof(TilemapManager.AdoptFaith))]
        [HarmonyPrefix]
        public static bool AdoptFaithPrefix(TilemapManager __instance, int adoptingKingdom, int adoptedFaith)
        {
            if (!ModState.NextAdoptIsFoundBlob) return true;

            ModState.NextAdoptIsFoundBlob = false;
            var faith = ReligionEngine.FindFaith(__instance, adoptedFaith);
            if (faith == null) return true;

            ReligionEngine.FoundReligionBlob(__instance, adoptingKingdom, faith);
            return false;
        }

        [HarmonyPatch("Start")]
        [HarmonyPostfix]
        public static void StartPostfix(TilemapManager __instance)
        {
            ModState.CachedTileMan = __instance;
            ModState.Reset();
            ReligionEngine.RebuildFaithStatsFromMap(__instance);
        }

        [HarmonyPatch("ApplyLoadedData")]
        [HarmonyPostfix]
        public static void ApplyLoadedDataPostfix(TilemapManager __instance)
        {
            ModState.CachedTileMan = __instance;
            if (!string.IsNullOrEmpty(ModState.PendingLoadFilePath) && ModState.LoadSidecar(ModState.PendingLoadFilePath))
            {
                ModState.LogEvent("Loaded religion layer sidecar data.");
            }
            else
            {
                ModState.Reset();
            }
            ReligionEngine.RebuildFaithStatsFromMap(__instance);
        }

        [HarmonyPatch(nameof(TilemapManager.switchFaiths))]
        [HarmonyPostfix]
        public static void SwitchFaithsPostfix(TilemapManager __instance)
        {
            ReligionEngine.RecalculateFaithStats(__instance);
        }
    }

    [HarmonyPatch(typeof(drawCard))]
    internal static class DrawCardPatches
    {
        [HarmonyPatch(nameof(drawCard.NewFaith))]
        [HarmonyPrefix]
        public static void NewFaithPrefix()
        {
            ModState.NextAdoptIsFoundBlob = true;
        }

        [HarmonyPatch(nameof(drawCard.NewFaith))]
        [HarmonyPostfix]
        public static void NewFaithPostfix(drawCard __instance)
        {
            ModState.NextAdoptIsFoundBlob = false;
            if (__instance != null && __instance.tileMan != null && __instance.brush != null)
            {
                var n = ReligionEngine.FindNation(__instance.tileMan, __instance.brush.selectedNation);
                if (n != null)
                    n.cantFound = !ReligionEngine.CanFoundReligionInNation(__instance.tileMan, n.ID);
            }
        }

        [HarmonyPatch(nameof(drawCard.NewFaithMaker))]
        [HarmonyPrefix]
        public static void NewFaithMakerPrefix()
        {
            ModState.NextAdoptIsFoundBlob = true;
        }

        [HarmonyPatch(nameof(drawCard.NewFaithMaker))]
        [HarmonyPostfix]
        public static void NewFaithMakerPostfix(drawCard __instance)
        {
            ModState.NextAdoptIsFoundBlob = false;
            if (__instance != null && __instance.tileMan != null && __instance.brush != null)
            {
                var n = ReligionEngine.FindNation(__instance.tileMan, __instance.brush.selectedNation);
                if (n != null)
                    n.cantFound = !ReligionEngine.CanFoundReligionInNation(__instance.tileMan, n.ID);
            }
        }

        [HarmonyPatch(nameof(drawCard.pickCard))]
        [HarmonyPostfix]
        public static void PickCardPostfix(drawCard __instance, ref Card __result)
        {
            if (__instance == null || __instance.tileMan == null || __instance.brush == null) return;

            var tm = __instance.tileMan;
            ModState.CachedTileMan = tm;
            int nationId = __instance.brush.selectedNation;

            if (ModState.StatsDirty || !ModState.StatsInitialized)
            {
                ReligionEngine.RecalculateFaithStats(tm);
                ModState.StatsDirty = false;
            }

            // Ensure Found Religion is allowed on partially-covered nations
            var activeNation = ReligionEngine.FindNation(tm, nationId);
            if (activeNation != null)
                activeNation.cantFound = !ReligionEngine.CanFoundReligionInNation(tm, nationId);

            // Never allow removed Adopt Religion card to resolve
            bool invalidVanilla = __result == null || __result.cardName == ReligionCardNames.AdoptReligion;
            if (!invalidVanilla && __result.cardName == ReligionCardNames.FoundReligion &&
                !ReligionEngine.CanFoundReligionInNation(tm, nationId))
            {
                invalidVanilla = true;
            }

            var customCandidates = BuildEligibleCustomCards(tm, nationId);
            float customTotal = 0f;
            for (int i = 0; i < customCandidates.Count; i++)
                customTotal += customCandidates[i].Value;

            // Total eligible vanilla weight (excluding Adopt Religion, and Found Religion if capped)
            float vanillaTotal = 0f;
            var validVanilla = new List<Card>();
            if (__instance.allCards != null)
            {
                for (int i = 0; i < __instance.allCards.Count; i++)
                {
                    var c = __instance.allCards[i];
                    if (c == null || c.weight <= 0f) continue;
                    if (c.cardName == ReligionCardNames.AdoptReligion) continue;
                    if (c.cardName == ReligionCardNames.FoundReligion &&
                        !ReligionEngine.CanFoundReligionInNation(tm, nationId))
                        continue;

                    validVanilla.Add(c);
                    vanillaTotal += c.weight;
                }
            }

            // Cap custom deck draw share vs vanilla deck so enabling specific vanilla cards (Split, Union, etc.) works reliably
            float effectiveCustom = vanillaTotal > 0f ? Mathf.Min(customTotal, vanillaTotal * 0.50f) : customTotal;

            if (customTotal > 0f && (invalidVanilla && validVanilla.Count == 0 ||
                                     (invalidVanilla && UnityEngine.Random.Range(0f, vanillaTotal + effectiveCustom) < effectiveCustom) ||
                                     (!invalidVanilla && UnityEngine.Random.Range(0f, vanillaTotal + effectiveCustom) < effectiveCustom)))
            {
                float r = UnityEngine.Random.Range(0f, customTotal);
                float acc = 0f;
                string pickedCustom = customCandidates[customCandidates.Count - 1].Key;
                for (int i = 0; i < customCandidates.Count; i++)
                {
                    acc += customCandidates[i].Value;
                    if (r <= acc)
                    {
                        pickedCustom = customCandidates[i].Key;
                        break;
                    }
                }

                __result = new Card { cardName = pickedCustom, weight = 1f };
                ModState.PendingCustomCardExecution = true;
                ModState.PendingCustomCardName = pickedCustom;
                ModState.PendingDrawNationId = nationId;
                ModState.AwaitingDrawFinish = true;
                ModState.DrawStartFrame = Time.frameCount;
                return;
            }

            if (invalidVanilla)
            {
                if (validVanilla.Count > 0)
                {
                    float r = UnityEngine.Random.Range(0f, vanillaTotal);
                    float acc = 0f;
                    __result = validVanilla[validVanilla.Count - 1];
                    for (int i = 0; i < validVanilla.Count; i++)
                    {
                        acc += validVanilla[i].weight;
                        if (r <= acc) { __result = validVanilla[i]; break; }
                    }
                }
                else
                {
                    __result = new Card { cardName = "Nothing", weight = 1f };
                }
            }

            ModState.PendingCustomCardExecution = false;
            ModState.PendingCustomCardName = __result != null ? __result.cardName : null;
            ModState.PendingDrawNationId = nationId;
            ModState.AwaitingDrawFinish = true;
            ModState.DrawStartFrame = Time.frameCount;
        }

        [HarmonyPatch(nameof(drawCard.Draw))]
        [HarmonyPrefix]
        public static void DrawPrefix()
        {
            ModState.AwaitingDrawFinish = false;
            ModState.PendingCustomCardExecution = false;
            ModState.PendingCustomCardName = null;
        }

        [HarmonyPatch(nameof(drawCard.Draw))]
        [HarmonyPostfix]
        public static void DrawPostfix(drawCard __instance)
        {
            if (__instance == null || __instance.tileMan == null) return;
            if (!ModState.AwaitingDrawFinish) return;

            bool hasPendingAffected = __instance.tileMan.affectedNations != null && __instance.tileMan.affectedNations.Count > 0;
            bool isDiverge = ModState.PendingCustomCardName == "Diverge Origin";
            if (!hasPendingAffected && !isDiverge)
            {
                DrawCardTurnHelper.FinalizeDrawnTurn(__instance);
            }
        }

        [HarmonyPatch("Update")]
        [HarmonyPostfix]
        public static void UpdatePostfix(drawCard __instance)
        {
            if (__instance == null || __instance.tileMan == null) return;
            if (!ModState.AwaitingDrawFinish) return;

            bool hasPendingAffected = __instance.tileMan.affectedNations != null && __instance.tileMan.affectedNations.Count > 0;
            if (!hasPendingAffected && Time.frameCount > ModState.DrawStartFrame)
            {
                DrawCardTurnHelper.FinalizeDrawnTurn(__instance);
            }
        }

        private static List<KeyValuePair<string, float>> BuildEligibleCustomCards(TilemapManager tm, int nationId)
        {
            var list = new List<KeyValuePair<string, float>>();
            if (tm == null || nationId <= 0) return list;

            bool hasAnyFaithInNation = ModState.NationFaithCounts.TryGetValue(nationId, out var counts) && counts.Count > 0;

            if (hasAnyFaithInNation && ModState.Weights.ExpandReligion > 0f)
                list.Add(new KeyValuePair<string, float>(ReligionCardNames.ExpandReligion, ModState.Weights.ExpandReligion));

            if (ModState.Weights.ReligiousSplit > 0f && ReligionEngine.CanReligiousSplit(tm, nationId))
                list.Add(new KeyValuePair<string, float>(ReligionCardNames.ReligiousSplit, ModState.Weights.ReligiousSplit));

            if (ModState.Weights.SmallReligiousSplit > 0f && ReligionEngine.CanReligiousSplit(tm, nationId))
                list.Add(new KeyValuePair<string, float>(ReligionCardNames.SmallReligiousSplit, ModState.Weights.SmallReligiousSplit));

            if (hasAnyFaithInNation && ModState.Weights.NewReligiousLeader > 0f)
                list.Add(new KeyValuePair<string, float>(ReligionCardNames.NewReligiousLeader, ModState.Weights.NewReligiousLeader));

            if (ModState.Weights.ReligiousCoup > 0f && ReligionEngine.CanTriggerReligiousCoup(tm, nationId, out int majFaithId))
            {
                float coupW = ModState.Weights.ReligiousCoup;
                if (ModState.Faiths.TryGetValue(majFaithId, out var fm))
                {
                    if (fm.IsMonotheistic) coupW *= 1.35f;
                    if (fm.LeaderTrait == ReligiousTraits.Theocratic || fm.LeaderTrait == ReligiousTraits.Martyr)
                        coupW *= 1.45f;
                }
                list.Add(new KeyValuePair<string, float>(ReligionCardNames.ReligiousCoup, coupW));
            }

            if (ModState.Weights.ReligiousUnification > 0f && ReligionEngine.FindUnificationTargets(tm, nationId).Count > 0)
                list.Add(new KeyValuePair<string, float>(ReligionCardNames.ReligiousUnification, ModState.Weights.ReligiousUnification));

            return list;
        }
    }

    internal static class DrawCardTurnHelper
    {
        private static bool IsCustomCardName(string name)
        {
            return name == ReligionCardNames.ExpandReligion ||
                   name == ReligionCardNames.ReligiousSplit ||
                   name == ReligionCardNames.SmallReligiousSplit ||
                   name == ReligionCardNames.NewReligiousLeader ||
                   name == ReligionCardNames.ReligiousCoup ||
                   name == ReligionCardNames.ReligiousUnification;
        }

        public static void FinalizeDrawnTurn(drawCard dc)
        {
            if (!ModState.AwaitingDrawFinish || dc == null || dc.tileMan == null) return;

            ModState.AwaitingDrawFinish = false;
            ModState.CachedTileMan = dc.tileMan;

            int nationId = ModState.PendingDrawNationId;
            string card = ModState.PendingCustomCardName ?? dc.cardName;
            bool wasCustom = ModState.PendingCustomCardExecution || IsCustomCardName(card);

            ModState.PendingCustomCardExecution = false;
            ModState.PendingCustomCardName = null;
            ModState.PendingDrawNationId = -1;

            if (nationId <= 0 || string.IsNullOrEmpty(card))
                return;

            if (wasCustom)
            {
                ExecuteCustomCardOnDraw(dc, nationId, card);
            }
            else if (card == ReligionCardNames.NewLeader && ReligionEngine.IsPrl(nationId))
            {
                var nation = ReligionEngine.FindNation(dc.tileMan, nationId);
                ReligionEngine.DeposePrl(dc.tileMan, nation, "New Leader card triggered Secular Restoration", rollSecularLeader: false);
            }

            ReligionEngine.OnTurnTick(dc.tileMan);
            ModState.StatsDirty = false;
        }

        public static void ExecuteCustomCardOnDraw(drawCard dc, int nationId, string card)
        {
            if (dc == null || dc.tileMan == null || nationId <= 0) return;

            string title = card.ToUpperInvariant();
            string desc;

            switch (card)
            {
                case ReligionCardNames.ExpandReligion:
                    desc = ReligionEngine.ExecuteExpandReligion(dc.tileMan, nationId);
                    break;
                case ReligionCardNames.ReligiousSplit:
                    desc = ReligionEngine.ExecuteReligiousSplit(dc.tileMan, nationId, smallSplit: false);
                    break;
                case ReligionCardNames.SmallReligiousSplit:
                    desc = ReligionEngine.ExecuteReligiousSplit(dc.tileMan, nationId, smallSplit: true);
                    break;
                case ReligionCardNames.NewReligiousLeader:
                    desc = ReligionEngine.ExecuteNewReligiousLeader(dc.tileMan, nationId);
                    break;
                case ReligionCardNames.ReligiousCoup:
                    desc = ReligionEngine.ExecuteReligiousCoup(dc.tileMan, nationId);
                    break;
                case ReligionCardNames.ReligiousUnification:
                    desc = ReligionEngine.ExecuteReligiousUnification(dc.tileMan, nationId);
                    break;
                default:
                    return;
            }

            ModState.ShowCardToast(title, desc, 6f);

            if (dc.cardText != null)
            {
                dc.cardText.text = title;
                dc.cardText.gameObject.SetActive(true);
            }
            if (dc.cardHintText != null)
            {
                dc.cardHintText.text = desc;
                dc.cardHintText.gameObject.SetActive(true);
            }

            dc.nextTurn = true;
            dc.isSplitting = false;
            dc.isUniting = false;
            dc.isCreated = false;
            dc.isBuilt = false;
            dc.hasUnited = false;

            if (dc.brush != null && dc.brush.selectedNation == nationId)
                dc.brush.StartCoroutine(dc.brush.inspectNation());
        }
    }

    [HarmonyPatch(typeof(mouseBrush))]
    internal static class MouseBrushPatches
    {
        // Note: DrawPrice returns negative cost (closer to 0 = faster/cheaper; more negative = slower/more expensive).
        [HarmonyPatch("DrawPrice")]
        [HarmonyPostfix]
        public static void DrawPricePostfix(mouseBrush __instance, TileData tileData, Nations nation, ref float __result)
        {
            if (tileData == null || nation == null || nation.ID <= 0) return;
            if (__instance == null || __instance.tileMan == null) return;

            var tm = __instance.tileMan;
            int attackerFaithId = nation.faith;
            int targetFaithId = tileData.kingdomIndex > 0 ? tileData.faithIndex : 0;

            bool isPrl = ReligionEngine.IsPrl(nation.ID);
            int prlFaithId = isPrl ? ModState.Nations[nation.ID].PrlFaithId : -1;

            ModState.Faiths.TryGetValue(attackerFaithId, out var attackerMeta);

            // Crusade/Jihad Mechanic (PRL nation expands fast into rival faiths, slow into co-religionists)
            if (isPrl && tileData.kingdomIndex > 0)
            {
                if (targetFaithId == prlFaithId)
                {
                    __result -= 2.5f;
                }
                else
                {
                    __result = Mathf.Min(-0.25f, __result * 0.50f + 0.35f);
                }
            }
            else if (attackerMeta != null && tileData.kingdomIndex > 0)
            {
                // Shared Faith Bonus trait: buffs host nation political expansion against co-religionist nations
                if (attackerMeta.LeaderTrait == ReligiousTraits.SharedFaithBonus)
                {
                    var defender = tm.nations != null ? ReligionEngine.FindNation(tm, tileData.kingdomIndex) : null;
                    int defenderFaith = targetFaithId > 0 ? targetFaithId : (defender != null ? defender.faith : 0);
                    bool shared = defenderFaith == attackerFaithId ||
                                  (!attackerMeta.IsMonotheistic && ReligionEngine.SharesParentReligion(attackerFaithId, defenderFaith));
                    if (shared)
                        __result = Mathf.Min(-0.25f, __result + 0.55f);
                }

                // Theocratic trait grants minor zeal vs rival faiths pre-PRL
                if (attackerMeta.LeaderTrait == ReligiousTraits.Theocratic && targetFaithId > 0 && targetFaithId != attackerFaithId)
                    __result = Mathf.Min(-0.25f, __result + 0.25f);
            }
        }
    }

    [HarmonyPatch]
    internal static class SaveLoadPatches
    {
        [HarmonyPatch(typeof(saveData), nameof(saveData.SerializationSave))]
        [HarmonyPostfix]
        public static void SerializationSavePostfix(saveData __instance)
        {
            if (__instance == null) return;
            var trav = Traverse.Create(__instance);
            string path = trav.Field<string>("filePath").Value;
            string saveDir = trav.Field<string>("saveDirectory").Value;
            string ext = trav.Field<string>("fileExtension").Value;
            if (string.IsNullOrEmpty(ext)) ext = ".de";

            if (string.IsNullOrEmpty(path) && !string.IsNullOrEmpty(saveDir) && __instance.saveName != null)
            {
                string name = string.IsNullOrEmpty(__instance.saveName.text) ? "Save" : __instance.saveName.text;
                if (!name.EndsWith(ext, StringComparison.OrdinalIgnoreCase)) name += ext;
                path = Path.Combine(saveDir, name);
            }
            ModState.SaveSidecar(path);
        }

        [HarmonyPatch(typeof(loadData), "SerializationLoad")]
        [HarmonyPrefix]
        public static void SerializationLoadPrefix(loadData __instance, string fileName)
        {
            if (__instance == null || string.IsNullOrEmpty(fileName)) return;
            var trav = Traverse.Create(__instance);
            string dir = trav.Field<string>("saveDirectory").Value ?? "";
            string ext = trav.Field<string>("fileExtension").Value;
            if (string.IsNullOrEmpty(ext)) ext = ".de";
            string target = Path.IsPathRooted(fileName) ? fileName : Path.Combine(dir, fileName);
            if (!target.EndsWith(ext, StringComparison.OrdinalIgnoreCase))
                target += ext;
            ModState.PendingLoadFilePath = target;
        }
    }
}
