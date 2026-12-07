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

            // Patch async state machine drawCard.<Draw>d__153.MoveNext dynamically
            var drawSm = AccessTools.Inner(typeof(drawCard), "<Draw>d__153");
            if (drawSm != null)
            {
                var moveNext = AccessTools.Method(drawSm, "MoveNext");
                if (moveNext != null)
                {
                    harmony.Patch(
                        moveNext,
                        postfix: new HarmonyMethod(typeof(DrawStateMachinePatch), nameof(DrawStateMachinePatch.Postfix))
                    );
                    MelonLoader.MelonLogger.Msg("Patched drawCard.<Draw>d__153.MoveNext.");
                }
            }
            else
            {
                MelonLoader.MelonLogger.Warning("Could not locate drawCard.<Draw>d__153 state machine.");
            }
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
            int groupIndex)
        {
            if (ModState.AllowFaithOverwrite) return;
            if (kingdomIndex <= 0)
            {
                faithIndex = 0;
                return;
            }

            if (__instance.tileDataDict != null &&
                __instance.tileDataDict.TryGetValue(tilePosition, out var existing) &&
                existing != null)
            {
                // Preserve whatever faith (or unfaith'd 0) currently exists on the tile
                faithIndex = existing.faithIndex;
            }
            else
            {
                // Brand new tile outside previous territory starts unfaith'd unless faith tools paint it
                faithIndex = 0;
            }
        }

        [HarmonyPatch(nameof(TilemapManager.SetTile))]
        [HarmonyPostfix]
        public static void SetTilePostfix()
        {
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

        [HarmonyPatch("ApplyLoadedData")]
        [HarmonyPostfix]
        public static void ApplyLoadedDataPostfix(TilemapManager __instance)
        {
            if (!string.IsNullOrEmpty(ModState.PendingLoadFilePath) && ModState.LoadSidecar(ModState.PendingLoadFilePath))
            {
                ModState.LogEvent("Loaded religion layer sidecar data.");
            }
            else
            {
                ModState.Reset();
            }
            ReligionEngine.RecalculateFaithStats(__instance);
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

        [HarmonyPatch(nameof(drawCard.NewFaithMaker))]
        [HarmonyPrefix]
        public static void NewFaithMakerPrefix()
        {
            ModState.NextAdoptIsFoundBlob = true;
        }

        [HarmonyPatch(nameof(drawCard.pickCard))]
        [HarmonyPostfix]
        public static void PickCardPostfix(drawCard __instance, ref Card __result)
        {
            if (__instance == null || __instance.tileMan == null || __instance.brush == null) return;

            int nationId = __instance.brush.selectedNation;
            var tm = __instance.tileMan;

            if (ModState.StatsDirty)
            {
                ReligionEngine.RecalculateFaithStats(tm);
                ModState.StatsDirty = false;
            }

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

            if (customTotal > 0f && (invalidVanilla || UnityEngine.Random.Range(0f, vanillaTotal + customTotal) < customTotal))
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
            ModState.PendingCustomCardName = null;
            ModState.PendingDrawNationId = nationId;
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

    internal static class DrawStateMachinePatch
    {
        private static FieldInfo _stateField;
        private static FieldInfo _thisField;

        public static void Postfix(object __instance)
        {
            if (__instance == null) return;
            if (_stateField == null) _stateField = AccessTools.Field(__instance.GetType(), "<>1__state");
            if (_thisField == null) _thisField = AccessTools.Field(__instance.GetType(), "<>4__this");

            if (_stateField == null || _thisField == null) return;

            int state = (int)_stateField.GetValue(__instance);
            if (state != -2) return; // Only run once the async Draw() method finishes

            var dc = _thisField.GetValue(__instance) as drawCard;
            if (dc == null || dc.tileMan == null) return;

            int nationId = ModState.PendingDrawNationId > 0
                ? ModState.PendingDrawNationId
                : (dc.brush != null ? dc.brush.selectedNation : -1);

            if (ModState.PendingCustomCardExecution && !string.IsNullOrEmpty(ModState.PendingCustomCardName))
            {
                string card = ModState.PendingCustomCardName;
                ModState.PendingCustomCardExecution = false;
                ModState.PendingCustomCardName = null;

                ExecuteCustomCardOnDraw(dc, nationId, card);
            }
            else if (dc.cardName == ReligionCardNames.NewLeader && nationId > 0 && ReligionEngine.IsPrl(nationId))
            {
                // Secular Restoration trigger when New Leader hits a PRL nation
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

            ModState.LastCardTitle = title;
            ModState.LastCardSummary = desc;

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
