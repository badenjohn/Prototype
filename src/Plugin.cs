using BepInEx;
using BepInEx.Logging;
using HarmonyLib;
using UnityEngine;

namespace Prototype
{
    /// <summary>
    /// Standard BepInEx entry point. Boots the menu controller and applies Harmony patches.
    /// Scope: private friends-only lobbies, PvE co-op, no anticheat. See README.
    /// </summary>
    [BepInPlugin(Guid, Name, Version)]
    public class Plugin : BaseUnityPlugin
    {
        public const string Guid = "local.prototype.menu";
        public const string Name = "Prototype";
        public const string Version = "0.1.0";

        public static Plugin Instance { get; private set; }
        public static ManualLogSource Log { get; private set; }

        private Harmony _harmony;

        private void Awake()
        {
            Instance = this;
            Log = Logger;

            // Apply all [HarmonyPatch] classes in this assembly (god mode, fall damage, etc.)
            _harmony = new Harmony(Guid);
            _harmony.PatchAll();

            // Host all our components on a dedicated persistent GameObject.
            // The BepInEx plugin object does NOT reliably dispatch OnGUI/Update in
            // Lethal Company, so we use our own DontDestroyOnLoad object (the same
            // pattern LethalExplorer uses for its canvas/ESP).
            var host = new GameObject("Prototype_Host");
            DontDestroyOnLoad(host);
            host.hideFlags = HideFlags.HideAndDontSave;
            host.AddComponent<MenuController>();   // IMGUI menu: OnGUI drawing
            host.AddComponent<FeatureRunner>();    // per-frame overrides (stamina, etc.)
            host.AddComponent<Esp>();              // world-space ESP labels

            Log.LogInfo($"{Name} {Version} loaded. F4 = toggle menu, hold TAB for cursor.");
        }

        private void OnDestroy() => _harmony?.UnpatchSelf();
    }
}
