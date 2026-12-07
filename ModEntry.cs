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

        public override void OnSceneWasLoaded(int buildIndex, string sceneName)
        {
            ModState.StatsDirty = true;
            var tm = Object.FindObjectOfType<TilemapManager>();
            if (tm == null)
            {
                // Returned to menu / cleared world
                ModState.PendingLoadFilePath = null;
            }
        }

        public override void OnUpdate()
        {
            if (Input.GetKeyDown(KeyCode.F8))
                ModUI.ShowWindow = !ModUI.ShowWindow;
        }

        public override void OnGUI()
        {
            ModUI.OnGUI();
        }
    }
}
