using HarmonyLib;
using MelonLoader;
using UnityEngine;

[assembly: MelonInfo(typeof(DynamicReligions.ModEntry), "Dynamic Religions", "1.0.0", "Antigravity")]
[assembly: MelonGame("Turtle Stack Games", "Doodle Empires")]

namespace DynamicReligions
{
    public class ModEntry : MelonMod
    {
        public override void OnInitializeMelon()
        {
            PatchInstaller.ApplyAll(HarmonyInstance);
            MelonLogger.Msg("DynamicReligions initialized (Territorial Blobs, Splits, Leaders, Monotheism/Polytheism, PRLs).");
        }

        private float _nextLookupTime = 0f;

        public override void OnSceneWasLoaded(int buildIndex, string sceneName)
        {
            ModState.CachedTileMan = Object.FindObjectOfType<TilemapManager>();
            ModState.StatsDirty = true;
            if (ModState.CachedTileMan == null)
            {
                // Returned to menu / cleared world
                ModState.PendingLoadFilePath = null;
                ModState.StatsInitialized = false;
            }
        }

        public override void OnUpdate()
        {
            if (ModState.CachedTileMan == null && Time.realtimeSinceStartup >= _nextLookupTime)
            {
                _nextLookupTime = Time.realtimeSinceStartup + 1.0f;
                ModState.CachedTileMan = Object.FindObjectOfType<TilemapManager>();
            }

            if (Input.GetKeyDown(KeyCode.F8))
                ModUI.ShowWindow = !ModUI.ShowWindow;
        }

        public override void OnGUI()
        {
            ModUI.OnGUI();
        }
    }
}
