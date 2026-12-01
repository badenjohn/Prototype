using GameNetcodeStuff;
using HarmonyLib;
using UnityEngine;
using UnityEngine.InputSystem;

namespace Prototype
{
    /// <summary>What Enter does on a name in the Players menu.</summary>
    public enum PlayerMode { GoTo, Bring, Kill }

    /// <summary>
    /// Central feature flags. The menu flips these; patches and the runner read them.
    /// Keeping all state in one place makes the menu wiring trivial and avoids scattered statics.
    /// </summary>
    public static class Features
    {
        // Self utilities
        public static bool GodMode;
        public static bool InfiniteStamina;
        public static bool NoFallDamage;
        public static bool AntiWeight;
        public static bool InfiniteBattery;
        public static bool FlyMode;                 // fly + no-clip (WASD/Space/Ctrl, Shift = faster)
        public static float FlySpeed = 8f;
        public static float SpeedMultiplier = 1f;   // 1 = vanilla
        public static float JumpMultiplier = 1f;

        // Vision
        public static bool FullBright;
        public static bool Crosshair;

        // Troll
        public static bool LightStrobe;   // pulses ship lights on a timer
        public static bool FreezeTime;    // pins TimeOfDay.globalTimeSpeedMultiplier to 0

        // Combat
        public static bool OneHitKill;    // scales EnemyAI.HitEnemy force

        // Player interaction (Players menu)
        public static PlayerMode PlayerAction = PlayerMode.GoTo;

        // Spawn menu
        public static int SpawnCount = 1;

        // Physics
        public static float GravityScale = 1f;   // 1 = vanilla

        // Convenience accessor with null-safety baked in.
        public static PlayerControllerB LocalPlayer =>
            StartOfRound.Instance != null ? StartOfRound.Instance.localPlayerController : null;

        public static bool InGame =>
            StartOfRound.Instance != null && LocalPlayer != null && !LocalPlayer.isPlayerDead;

        // ---- Gravity ----
        // Physics.gravity is a global engine setting, not a per-object field, so the
        // vanilla value has to be re-applied on unload or the game keeps our scale.
        public const float BaseGravityY = -9.81f;
        private static float _appliedGravity = 1f;

        public static void ApplyGravity()
        {
            if (Mathf.Approximately(GravityScale, _appliedGravity)) return;
            _appliedGravity = GravityScale;
            Physics.gravity = new Vector3(0f, BaseGravityY * _appliedGravity, 0f);
        }

        public static void RestoreGravity()
        {
            _appliedGravity = 1f;
            GravityScale = 1f;
            Physics.gravity = new Vector3(0f, BaseGravityY, 0f);
        }

        /// <summary>Called on mod unload so a hot-reload boots clean.</summary>
        public static void ResetAll()
        {
            GodMode = InfiniteStamina = NoFallDamage = AntiWeight = InfiniteBattery = false;
            FlyMode = FullBright = Crosshair = LightStrobe = false;
            OneHitKill = FreezeTime = false;
            PlayerAction = PlayerMode.GoTo;
            SpawnCount = 1;
            GravityScale = 1f;
            FlySpeed = 8f;
            SpeedMultiplier = 1f;
            JumpMultiplier = 1f;
        }
    }

    /// <summary>
    /// MonoBehaviour that applies per-frame "soft" overrides (values that just need to be
    /// re-stamped each frame rather than patched). Cheap and null-guarded.
    /// </summary>
    public class FeatureRunner : MonoBehaviour
    {
        private float _nextStrobe;

        private void Update()
        {
            if (!Features.InGame) return;
            var p = Features.LocalPlayer;

            if (Features.InfiniteStamina)
                p.sprintMeter = 1f;                       // 0..1, 1 = full

            if (Features.AntiWeight)
                p.carryWeight = 1f;                       // 1 = empty-handed baseline

            if (Features.InfiniteBattery)
                RechargeSlots(p);

            if (Features.FreezeTime)
                FreezeClock();

            Features.ApplyGravity();
            Visuals.Tick();

            // Light strobe: pulse the ship lights ~3x/sec (throttled to keep the
            // ServerRpc traffic sane). Everyone in the lobby sees the flicker.
            if (Features.LightStrobe && Time.time >= _nextStrobe)
            {
                _nextStrobe = Time.time + 0.3f;
                Troll.ToggleShipLights();
            }

            // Drives any active "bring player to me" hold.
            PlayerActions.Tick();
        }

        /// <summary>
        /// Stamps full charge on every item in the player's slots. Battery is a struct
        /// field on GrabbableObject, so the charge has to be re-applied every frame —
        /// the game drains it back down as the item is used.
        /// </summary>
        private static void RechargeSlots(PlayerControllerB p)
        {
            var slots = p.ItemSlots;
            if (slots == null) return;

            for (int i = 0; i < slots.Length; i++)
            {
                var item = slots[i];
                if (item == null) continue;

                var battery = item.insertedBattery;
                if (battery != null && battery.charge < 1f)
                    battery.charge = 1f;
            }
        }

        /// <summary>
        /// Pins the day clock by zeroing the global time speed multiplier. Restoring is
        /// handled by the toggle writing 1f back when it flips off.
        /// </summary>
        private static void FreezeClock()
        {
            var tod = TimeOfDay.Instance;
            if (tod == null) return;
            tod.globalTimeSpeedMultiplier = 0f;
        }
    }

    /// <summary>
    /// Movement overrides applied in a PlayerControllerB.Update POSTFIX so they run after
    /// the game sets movementSpeed/fall values and therefore win (ordering matters here —
    /// a plain MonoBehaviour Update could be overwritten by the controller the same frame).
    /// </summary>
    [HarmonyPatch(typeof(PlayerControllerB), "Update")]
    internal static class Patch_Movement
    {
        private static bool _flyWas;
        private static bool _loggedRun;

        private static void Postfix(PlayerControllerB __instance)
        {
            if (__instance != Features.LocalPlayer) return;
            if (!_loggedRun) { _loggedRun = true; Log.Msg("[fly] movement postfix is running for local player."); }

            // Speed multiplier (4.6 is the vanilla base). Only override when boosted so
            // vanilla slowdowns (weight, water) still behave at 1x.
            if (Features.SpeedMultiplier > 1.001f)
                __instance.movementSpeed = 4.6f * Features.SpeedMultiplier;

            // Fly toggle: disabling the CharacterController lets us drive the transform
            // straight through geometry. Re-enable it when fly turns off.
            // thisController is LC's own field for the player's CharacterController.
            if (Features.FlyMode != _flyWas)
            {
                var cc = __instance.thisController != null
                    ? __instance.thisController
                    : __instance.GetComponent<CharacterController>();
                if (cc != null) cc.enabled = !Features.FlyMode;
                _flyWas = Features.FlyMode;
                Log.Msg($"[fly] toggled {Features.FlyMode}; controller {(cc != null ? "disabled/enabled" : "NOT FOUND")}");
            }

            if (!Features.FlyMode) return;

            var kb = Keyboard.current;
            var camT = __instance.gameplayCamera != null ? __instance.gameplayCamera.transform : null;
            if (kb != null && camT != null)
            {
                float speed = Features.FlySpeed * (kb.leftShiftKey.isPressed ? 3f : 1f);
                Vector3 move = Vector3.zero;
                if (kb.wKey.isPressed)        move += camT.forward;
                if (kb.sKey.isPressed)        move -= camT.forward;
                if (kb.aKey.isPressed)        move -= camT.right;
                if (kb.dKey.isPressed)        move += camT.right;
                if (kb.spaceKey.isPressed)    move += Vector3.up;
                if (kb.leftCtrlKey.isPressed) move -= Vector3.up;
                if (move != Vector3.zero)
                    __instance.transform.position += move.normalized * speed * Time.deltaTime;
            }

            // Cancel fall accumulation so you don't splat when you toggle fly back off.
            __instance.fallValue = 0f; __instance.fallValueUncapped = 0f;
            __instance.isFallingNoJump = false; __instance.isFallingFromJump = false;
        }
    }

    // ---- Hard patches: things that must intercept a method call ----

    [HarmonyPatch(typeof(PlayerControllerB), nameof(PlayerControllerB.DamagePlayer))]
    internal static class Patch_GodMode
    {
        // Skip damage entirely while God Mode is on. Local-only: your client just ignores the hit.
        private static bool Prefix() => !Features.GodMode;
    }

    [HarmonyPatch(typeof(PlayerControllerB), "PlayerHitGroundEffects")]
    internal static class Patch_FallDamage
    {
        // PlayerHitGroundEffects is where fall damage is evaluated. Suppress when enabled.
        private static bool Prefix() => !Features.NoFallDamage;
    }

    /// <summary>
    /// One-hit kills. Scales the incoming hit force on every EnemyAI.HitEnemy call —
    /// including the ones routed through HitEnemyServerRpc, since the prefix runs on the
    /// local entry point before the RPC is serialised.
    /// </summary>
    [HarmonyPatch(typeof(EnemyAI), nameof(EnemyAI.HitEnemy))]
    internal static class Patch_OneHitKill
    {
        private const int LethalForce = 999;

        private static void Prefix(ref int force)
        {
            if (!Features.OneHitKill) return;
            if (force < LethalForce) force = LethalForce;
        }
    }
}
