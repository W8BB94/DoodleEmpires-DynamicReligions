using System;
using System.Collections.Generic;
using UnityEngine;

namespace DynamicReligions
{
    public static class ModUI
    {
        public static bool ShowWindow = false;
        private static int _tab = 0; // 0 = Nation, 1 = Religions & Leaders, 2 = Deck & Log
        private static Rect _windowRect = new Rect(20, 60, 440, 560);
        private static Vector2 _scrollNation;
        private static Vector2 _scrollFaiths;
        private static Vector2 _scrollLog;

        public static void OnGUI()
        {
            var tm = ModState.CachedTileMan;
            if (tm == null) return;

            // Floating toast when a custom Religion Card executes
            if (Time.realtimeSinceStartup < ModState.CardToastUntil && !string.IsNullOrEmpty(ModState.CardToastDesc))
            {
                float w = Mathf.Min(540f, Screen.width - 40f);
                Rect toastRect = new Rect((Screen.width - w) * 0.5f, 12f, w, 54f);
                GUI.Box(toastRect, $"<b>{ModState.CardToastTitle}</b>\n{ModState.CardToastDesc}");
            }

            // Compact always-visible toggle pill
            if (GUI.Button(new Rect(Screen.width - 150f, 10f, 138f, 26f), ShowWindow ? "Close Faiths [F8]" : "Religions [F8]"))
                ShowWindow = !ShowWindow;

            if (!ShowWindow) return;

            _windowRect = GUI.Window(94821, _windowRect, id => DrawWindow(tm), "Dynamic Religions & Theocracies");
        }

        private static void DrawWindow(TilemapManager tm)
        {
            if (ModState.StatsDirty)
            {
                ReligionEngine.RecalculateFaithStats(tm);
                ModState.StatsDirty = false;
            }

            GUILayout.BeginHorizontal();
            if (GUILayout.Toggle(_tab == 0, "Selected Nation", GUI.skin.button)) _tab = 0;
            if (GUILayout.Toggle(_tab == 1, "Religions & Leaders", GUI.skin.button)) _tab = 1;
            if (GUILayout.Toggle(_tab == 2, "Deck & Log", GUI.skin.button)) _tab = 2;
            GUILayout.EndHorizontal();

            GUILayout.Space(6);

            if (_tab == 0) DrawNationTab(tm);
            else if (_tab == 1) DrawReligionsTab(tm);
            else DrawDeckAndLogTab();

            GUI.DragWindow(new Rect(0, 0, 10000, 24));
        }

        private static void DrawNationTab(TilemapManager tm)
        {
            int nationId = tm.brush != null ? tm.brush.selectedNation : -1;
            var nation = ReligionEngine.FindNation(tm, nationId);
            if (nation == null || nation.isDead)
            {
                GUILayout.Label("Select a living nation on the map to inspect its religions.");
                return;
            }

            int totalTiles = ReligionEngine.GetTotalNationTiles(tm, nation.ID);
            var nMeta = ModState.GetOrCreateNationMeta(nation.ID);
            bool isPrl = nMeta.PrlFaithId > 0;

            GUILayout.Label($"<b>{nation.name}</b>  |  Tiles: {totalTiles}  |  Secular Leader: {nation.leaderName} ({nation.leaderTrait})");

            if (isPrl)
            {
                var prlFaith = ReligionEngine.FindFaith(tm, nMeta.PrlFaithId);
                GUI.color = new Color(1f, 0.85f, 0.45f);
                GUILayout.Box($"THEOCRACY (PRL): {nMeta.PrlLeaderName} of {prlFaith?.name ?? "Unknown"}\n" +
                            "Effects: 100% Faith Unity | Splits Blocked | Crusade/Jihad Active");
                GUI.color = Color.white;

                var targets = ReligionEngine.FindUnificationTargets(tm, nation.ID);
                GUILayout.Label($"Religious Unification Targets (>50% same faith): {targets.Count}");
                GUILayout.BeginHorizontal();
                if (targets.Count > 0 && GUILayout.Button("Unify With " + targets[0].name))
                {
                    ReligionEngine.ExecuteReligiousUnification(tm, nation.ID, targets[0].ID);
                }
                if (GUILayout.Button("Force Depose PRL"))
                {
                    ReligionEngine.DeposePrl(tm, nation, "manually deposed", rollSecularLeader: true);
                }
                GUILayout.EndHorizontal();
            }
            else
            {
                string pinName = "Auto (TileCount^1.5)";
                if (nMeta.FavoredFaithId > 0)
                {
                    var pf = ReligionEngine.FindFaith(tm, nMeta.FavoredFaithId);
                    if (pf != null) pinName = pf.name + " (3x Boost)";
                }
                GUILayout.BeginHorizontal();
                GUILayout.Label("Expand Target Mode: " + pinName);
                if (nMeta.FavoredFaithId > 0 && GUILayout.Button("Reset Auto", GUILayout.Width(90)))
                    nMeta.FavoredFaithId = -1;
                GUILayout.EndHorizontal();
            }

            GUILayout.Space(4);
            GUILayout.Label("<b>Religions Inside Borders:</b>");
            _scrollNation = GUILayout.BeginScrollView(_scrollNation, GUILayout.Height(220));

            if (ModState.NationFaithCounts.TryGetValue(nation.ID, out var counts) && counts.Count > 0)
            {
                var sorted = new List<KeyValuePair<int, int>>(counts);
                sorted.Sort((a, b) => b.Value.CompareTo(a.Value));
                int covered = 0;

                foreach (var kv in sorted)
                {
                    covered += kv.Value;
                    var f = ReligionEngine.FindFaith(tm, kv.Key);
                    if (f == null) continue;
                    var fm = ModState.GetOrCreateFaithMeta(f.ID);
                    float pct = totalTiles > 0 ? (kv.Value * 100f / totalTiles) : 0f;
                    string tag = fm.IsMonotheistic ? "Mono" : "Poly";

                    GUILayout.BeginHorizontal("box");
                    GUI.color = f.color;
                    GUILayout.Label("■", GUILayout.Width(16));
                    GUI.color = Color.white;
                    GUILayout.Label($"{f.name} [{tag}] — {pct:F1}% ({kv.Value} px)\nLeader: {fm.LeaderName} ({fm.LeaderTrait})");
                    if (!isPrl)
                    {
                        bool pinned = nMeta.FavoredFaithId == f.ID;
                        if (GUILayout.Button(pinned ? "Pinned" : "Pin", GUILayout.Width(58)))
                            nMeta.FavoredFaithId = pinned ? -1 : f.ID;
                    }
                    GUILayout.EndHorizontal();
                }

                int unfaith = Math.Max(0, totalTiles - covered);
                if (unfaith > 0)
                    GUILayout.Label($"Unconverted / Secular Land: {(unfaith * 100f / Math.Max(1, totalTiles)):F1}% ({unfaith} px)");
            }
            else
            {
                GUILayout.Label("100% Unfaith'd (No religion inside borders yet).");
            }

            GUILayout.EndScrollView();

            GUILayout.Space(6);
            GUILayout.Label("<b>Direct Card / Action Triggers:</b>");
            GUILayout.BeginHorizontal();
            if (GUILayout.Button("Expand Religion")) ReligionEngine.ExecuteExpandReligion(tm, nation.ID);
            if (GUILayout.Button("Religious Split")) ReligionEngine.ExecuteReligiousSplit(tm, nation.ID, false);
            if (GUILayout.Button("Small Split")) ReligionEngine.ExecuteReligiousSplit(tm, nation.ID, true);
            GUILayout.EndHorizontal();

            GUILayout.BeginHorizontal();
            if (GUILayout.Button("New Rel. Leader")) ReligionEngine.ExecuteNewReligiousLeader(tm, nation.ID);
            if (GUILayout.Button("Religious Coup")) ReligionEngine.ExecuteReligiousCoup(tm, nation.ID);
            if (GUILayout.Button("Rel. Unification")) ReligionEngine.ExecuteReligiousUnification(tm, nation.ID);
            GUILayout.EndHorizontal();

            if (!string.IsNullOrEmpty(ModState.LastCardSummary))
            {
                GUILayout.Space(4);
                GUILayout.Box($"Last Card: {ModState.LastCardTitle}\n{ModState.LastCardSummary}");
            }
        }

        private static void DrawReligionsTab(TilemapManager tm)
        {
            GUILayout.BeginHorizontal();
            GUILayout.Label("Next Found Religion Tag:");
            string modeLabel = !ModState.PendingPolyOverrideForNextFound
                ? "Auto (Random)"
                : (ModState.NextFoundMonotheistic ? "Force Monotheistic" : "Force Polytheistic");
            if (GUILayout.Button(modeLabel))
            {
                if (!ModState.PendingPolyOverrideForNextFound)
                {
                    ModState.PendingPolyOverrideForNextFound = true;
                    ModState.NextFoundMonotheistic = true;
                }
                else if (ModState.NextFoundMonotheistic)
                {
                    ModState.NextFoundMonotheistic = false;
                }
                else
                {
                    ModState.PendingPolyOverrideForNextFound = false;
                }
            }
            GUILayout.EndHorizontal();

            GUILayout.Space(4);
            _scrollFaiths = GUILayout.BeginScrollView(_scrollFaiths, GUILayout.Height(460));

            if (tm.faiths == null || tm.faiths.Count == 0)
            {
                GUILayout.Label("No religions exist on the map yet.");
            }
            else
            {
                for (int i = 0; i < tm.faiths.Count; i++)
                {
                    var f = tm.faiths[i];
                    if (f == null || f.ID <= 0) continue;

                    var meta = ModState.GetOrCreateFaithMeta(f.ID);
                    int globalPx = ReligionEngine.GetGlobalFaithPixels(tm, f.ID);
                    string parentStr = "";
                    if (meta.ParentFaithId > 0)
                    {
                        var p = ReligionEngine.FindFaith(tm, meta.ParentFaithId);
                        if (p != null) parentStr = $" (Sect of {p.name})";
                    }

                    GUILayout.BeginVertical("box");
                    GUILayout.BeginHorizontal();
                    GUI.color = f.color;
                    GUILayout.Label("■", GUILayout.Width(16));
                    GUI.color = Color.white;
                    string status = f.isDead ? " [EXTINCT]" : $" [{globalPx} px]";
                    GUILayout.Label($"<b>{f.name}</b>{parentStr}{status}");
                    if (GUILayout.Button(meta.IsMonotheistic ? "Monotheistic" : "Polytheistic", GUILayout.Width(100)))
                        meta.IsMonotheistic = !meta.IsMonotheistic;
                    GUILayout.EndHorizontal();

                    GUILayout.Label($"Leader: {meta.LeaderName} (Age {meta.LeaderAge}/{meta.MaxLeaderAge}) — <b>{meta.LeaderTrait}</b>");
                    GUILayout.Label($"<i>{ReligiousTraits.Describe(meta.LeaderTrait)}</i>");
                    GUILayout.EndVertical();
                }
            }

            GUILayout.EndScrollView();
        }

        private static void DrawDeckAndLogTab()
        {
            GUILayout.BeginHorizontal();
            GUILayout.Label("<b>Religion Card Weights</b> (0.00 - 1.50 vanilla scale):");
            if (GUILayout.Button("Reset Defaults", GUILayout.Width(105)))
                ModState.Weights = new ReligionDeckWeights();
            GUILayout.EndHorizontal();

            DrawWeightSlider("Expand Religion", ref ModState.Weights.ExpandReligion, 1.5f);
            DrawWeightSlider("Religious Split", ref ModState.Weights.ReligiousSplit, 1.5f);
            DrawWeightSlider("Small Religious Split", ref ModState.Weights.SmallReligiousSplit, 1.5f);
            DrawWeightSlider("New Religious Leader", ref ModState.Weights.NewReligiousLeader, 1.5f);
            DrawWeightSlider("Religious Coup", ref ModState.Weights.ReligiousCoup, 1.5f);
            DrawWeightSlider("Religious Unification", ref ModState.Weights.ReligiousUnification, 1.5f);

            GUILayout.Space(8);
            GUILayout.Label("<b>Recent Religious History:</b>");
            _scrollLog = GUILayout.BeginScrollView(_scrollLog, GUILayout.Height(240));
            if (ModState.RecentEvents.Count == 0)
            {
                GUILayout.Label("No religious events recorded yet.");
            }
            else
            {
                for (int i = 0; i < ModState.RecentEvents.Count; i++)
                    GUILayout.Label("• " + ModState.RecentEvents[i]);
            }
            GUILayout.EndScrollView();
        }

        private static void DrawWeightSlider(string label, ref float value, float max)
        {
            GUILayout.BeginHorizontal();
            GUILayout.Label(label, GUILayout.Width(160));
            value = GUILayout.HorizontalSlider(value, 0f, max, GUILayout.Width(185));
            GUILayout.Label(value.ToString("F2"), GUILayout.Width(40));
            GUILayout.EndHorizontal();
        }
    }
}
