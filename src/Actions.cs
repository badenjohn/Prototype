using System;
using GameNetcodeStuff;
using UnityEngine;

namespace Prototype
{
    /// <summary>
    /// Per-player actions driven by the Players menu, keyed off <c>playerUsername</c>.
    ///
    /// Both directions are client-side transform writes. The host owns player position,
    /// so "go to player" lands you next to them immediately on your screen and the host
    /// re-syncs shortly after; "bring to me" moves their transform locally only, and the
    /// host will snap them back on its next position update. Expect the usual jank.
    /// </summary>
    public static class PlayerActions
    {
        /// <summary>Local player warps to just in front of <paramref name="target"/>.</summary>
        public static void TeleportTo(PlayerControllerB target)
        {
            if (!Features.InGame || target == null) return;

            var p = Features.LocalPlayer;
            if (target == p) return;

            Vector3 here = target.transform.position;

            Vector3 away = p.transform.position - here;
            away.y = 0f;
            if (away.sqrMagnitude < 0.0001f) away = target.transform.forward;
            away.Normalize();

            Vector3 landing = here - away * 0.9f + Vector3.up * 0.15f;

            // Game-side teleport: cancels special trigger animations, exits quicksand,
            // toggles colliders around the move and flag-teleports the controller.
            // Raw transform writes miss all of that and get undone on the next frame.
            Move(p, landing, keepFacing: true);

            Log.Msg($"[player] -> {Describe(target)}");
        }

        /// <summary>Moves <paramref name="target"/> in front of the local player.</summary>
        public static void Bring(PlayerControllerB target)
        {
            if (!Features.InGame || target == null) return;

            var p = Features.LocalPlayer;
            if (target == p) return;

            Vector3 landing = p.transform.position + p.transform.forward * 1.4f + Vector3.up * 0.1f;

            // 1) Immediate local move, so the proxy is visibly in front of us this frame.
            Move(target, landing, keepFacing: false);

            // 2) Network path. Player positions are client-authoritative in Lethal Company —
            //    the owning client stamps its own position, so no client can drag another
            //    player around for real. The one sanctioned cross-player move is the ship
            //    teleporter's ServerRpc (RequireOwnership = false), which the host rebroadcasts
            //    to every other client. Use it when the teleporter object exists.
            var teleporter = FindShipTeleporter();
            if (teleporter == null)
            {
                Log.Msg($"[player] bring {Describe(target)}: local only (no ShipTeleporter in scene)");
                return;
            }

            try
            {
                teleporter.TeleportPlayerOutServerRpc((int)target.playerClientId, landing);
                Log.Msg($"[player] bring {Describe(target)}: server rpc sent (teleporterId={teleporter.teleporterId})");
            }
            catch (Exception ex)
            {
                Log.Warn($"[player] TeleportPlayerOutServerRpc failed: {ex.GetType().Name}: {ex.Message}");
            }
        }

        /// <summary>
        /// Finds a ShipTeleporter in the loaded scene. Resources.FindObjectsOfTypeAll sees
        /// inactive objects too, which matters because the inverse teleporter only becomes
        /// active once it has been bought.
        /// </summary>
        private static ShipTeleporter FindShipTeleporter()
        {
            var all = Resources.FindObjectsOfTypeAll<ShipTeleporter>();
            if (all == null) return null;

            ShipTeleporter fallback = null;
            foreach (var t in all)
            {
                if (t == null) continue;
                if (t.isInverseTeleporter) return t;
                if (fallback == null) fallback = t;
            }
            return fallback;
        }

        /// <summary>
        /// Routes through PlayerControllerB.TeleportPlayer so the engine's own bookkeeping
        /// (special animations, quicksand, colliders, teleport flags) runs. Falls back to a
        /// bare transform write if the call throws.
        /// </summary>
        private static void Move(PlayerControllerB p, Vector3 pos, bool keepFacing)
        {
            try
            {
                float rot = keepFacing ? p.transform.eulerAngles.y : 0f;
                p.TeleportPlayer(pos, keepFacing, rot, allowInteractTrigger: true, enableController: true);
            }
            catch (Exception ex)
            {
                Log.Warn($"[player] TeleportPlayer failed ({ex.GetType().Name}); falling back to transform write");
                var cc = p.GetComponent<CharacterController>();
                if (cc != null) cc.enabled = false;
                p.transform.position = pos;
                if (cc != null) cc.enabled = true;
            }

            // Teleporting mid-fall otherwise re-applies the accumulated fall on landing.
            p.fallValue = 0f;
            p.fallValueUncapped = 0f;
            p.isFallingNoJump = false;
            p.isFallingFromJump = false;
        }

        /// <summary>Username for logs, with a fallback when the field is blank.</summary>
        public static string Describe(PlayerControllerB p)
        {
            if (p == null) return "<null>";
            return string.IsNullOrEmpty(p.playerUsername) ? $"player#{p.playerClientId}" : p.playerUsername;
        }
    }

    /// <summary>
    /// One-shot teleport/utility actions. All operate on YOUR local controller.
    /// Moving your own client around is well-tolerated; teleporting through the
    /// host's authority is where desync jank shows up (see README).
    /// </summary>
    public static class Teleports
    {
        public static void ToShip()
        {
            if (!Features.InGame) return;
            var ship = StartOfRound.Instance.elevatorTransform;        // ship/elevator root
            if (ship != null) Warp(ship.position + Vector3.up * 0.5f);
        }

        public static void PullNearbyScrap()
        {
            if (!Features.InGame) return;
            var p = Features.LocalPlayer;
            const float radius = 15f;
            foreach (var item in UnityEngine.Object.FindObjectsOfType<GrabbableObject>())
            {
                if (item == null || item.isHeld) continue;
                if (Vector3.Distance(item.transform.position, p.transform.position) <= radius)
                    item.transform.position = p.transform.position + p.transform.forward * 1.5f;
            }
            // Note: position is host-authoritative; visual pull is local until you actually grab it.
        }

        private static void Warp(Vector3 pos)
        {
            var p = Features.LocalPlayer;
            var cc = p.GetComponent<CharacterController>();
            if (cc != null) cc.enabled = false;     // avoid the controller fighting the teleport
            p.transform.position = pos;
            if (cc != null) cc.enabled = true;
        }

        /// <summary>
        /// Public warp used by the Players menu. Same controller-toggle dance as the
        /// ship teleport, but callable with an arbitrary target position.
        /// </summary>
        public static void WarpTo(Vector3 pos) => Warp(pos);
    }

    /// <summary>
    /// Shared-lobby gags. Every one of these uses the game's OWN networked interactions
    /// (all are ServerRpc(RequireOwnership=false), so any client may call them and the
    /// host relays the result to everyone). No exploits, no anonymization — your friends
    /// see exactly what a player standing at the switch would do. Use with consent.
    /// </summary>
    public static class Troll
    {
        // ---- Ship hangar door ----
        // SetDoorsClosedServerRpc syncs the door state to all clients; we also play the
        // local animation immediately so it looks instant on our screen.
        public static void SetShipDoor(bool closed)
        {
            var sor = StartOfRound.Instance; if (sor == null) return;
            try { sor.SetDoorsClosedServerRpc(closed); }
            catch (Exception ex) { Log.Warn($"[Troll] ShipDoor: {ex.Message}"); }
            var door = UnityEngine.Object.FindObjectOfType<HangarShipDoor>();
            if (door != null) { try { door.PlayDoorAnimation(closed); } catch { } }
        }

        public static void ToggleShipDoor()
        {
            var sor = StartOfRound.Instance; if (sor == null) return;
            SetShipDoor(!sor.hangarDoorsClosed);
        }

        // ---- Ship lights ----
        public static void ToggleShipLights()
        {
            var lights = StartOfRound.Instance != null ? StartOfRound.Instance.shipRoomLights : null;
            if (lights == null) return;
            try { lights.ToggleShipLights(); }
            catch (Exception ex) { Log.Warn($"[Troll] ShipLights: {ex.Message}"); }
        }

        // ---- TV ----
        public static void ToggleTv()
        {
            var tv = UnityEngine.Object.FindObjectOfType<TVScript>();
            if (tv == null) return;
            try { tv.SwitchTVLocalClient(); }
            catch (Exception ex) { Log.Warn($"[Troll] TV: {ex.Message}"); }
        }
    }
}
