using MelonLoader;
using UnityEngine;

// MelonLoader discovers the mod from these two assembly attributes.
// MelonGame pins it to Lethal Company so ML refuses to load it elsewhere.
[assembly: MelonInfo(typeof(Prototype.PrototypeMod), "Prototype", "0.1.0", "Baden")]
[assembly: MelonGame("ZeekerssRBLX", "Lethal Company")]
[assembly: MelonOptionalDependencies()]

namespace Prototype
{
    /// <summary>
    /// MelonLoader entry point. Replaces the BepInEx BaseUnityPlugin bootstrap.
    ///
    /// Behaviour is identical to the BepInEx build:
    ///   - Harmony patches applied once on init (god mode, fall damage, movement postfix)
    ///   - a dedicated DontDestroyOnLoad GameObject hosts the IMGUI menu and the
    ///     per-frame feature runner, because the mod object itself is not a
    ///     MonoBehaviour and does not receive OnGUI/Update from Unity.
    ///
    /// Scope: private friends-only lobbies, PvE co-op, no anticheat. See README.
    /// </summary>
    public class PrototypeMod : MelonMod
    {
        public const string Guid = "local.prototype.menu";

        public static PrototypeMod Instance { get; private set; }

        private static GameObject _host;

        public override void OnInitializeMelon()
        {
            Instance = this;

            // MelonLoader bundles Harmony 2.x (0Harmony.dll). HarmonyInstance is
            // pre-created and keyed to this mod's ID, so patching is one call.
            HarmonyInstance.PatchAll(typeof(PrototypeMod).Assembly);

            SpawnHost();

            LoggerInstance.Msg($"{Info.Name} {Info.Version} loaded. F4 = toggle menu.");
            LoggerInstance.Msg("Scope: friends-only, PvE co-op, no anticheat. See README.");
        }

        /// <summary>
        /// (Re)creates the persistent host object. HideAndDontSave keeps it out of
        /// scene unload and out of the hierarchy, matching the BepInEx behaviour.
        /// </summary>
        private static void SpawnHost()
        {
            if (_host != null) return;

            _host = new GameObject("Prototype_Host");
            Object.DontDestroyOnLoad(_host);
            _host.hideFlags = HideFlags.HideAndDontSave;

            _host.AddComponent<MenuController>();   // IMGUI menu: OnGUI drawing + input
            _host.AddComponent<FeatureRunner>();    // per-frame overrides (stamina, fly, strobe)
        }

        // Some MelonLoader/game combinations clear DontDestroyOnLoad objects on a full
        // reload (returning to the main menu). Re-arm if the host went away.
        public override void OnSceneWasInitialized(int buildIndex, string sceneName)
        {
            SpawnHost();
        }

        public override void OnDeinitializeMelon()
        {
            HarmonyInstance.UnpatchSelf();

            if (_host != null)
            {
                Object.Destroy(_host);
                _host = null;
            }

            // Clear statics so a hot-reload starts from a known state.
            MenuController.ResetInstance();
            Features.ResetAll();
            Features.RestoreGravity();
            Visuals.Shutdown();
            ItemSpawner.ResetCatalogue();
            EnemySpawner.ResetCatalogue();
        }
    }

    /// <summary>
    /// Thin veneer over MelonLogger so the feature/menu/action files can log the same
    /// way they did under BepInEx (Plugin.Log.LogInfo -> Log.Msg).
    /// </summary>
    public static class Log
    {
        public static void Msg(string message) => MelonLogger.Msg(message);

        public static void Warn(string message) => MelonLogger.Warning(message);

        public static void Error(string message) => MelonLogger.Error(message);
    }
}
