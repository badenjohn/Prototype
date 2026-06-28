using System;
using UnityEngine;

namespace Prototype
{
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
    }

    /// <summary>
    /// Shared-lobby gags. Every one of these uses the game's OWN networked interactions
    /// (all are [ServerRpc(RequireOwnership=false)], so any client may call them and the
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
            catch (Exception ex) { Plugin.Log.LogWarning($"[Troll] ShipDoor: {ex.Message}"); }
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
            catch (Exception ex) { Plugin.Log.LogWarning($"[Troll] ShipLights: {ex.Message}"); }
        }

        // ---- TV ----
        public static void ToggleTv()
        {
            var tv = UnityEngine.Object.FindObjectOfType<TVScript>();
            if (tv == null) return;
            try { tv.SwitchTVLocalClient(); }
            catch (Exception ex) { Plugin.Log.LogWarning($"[Troll] TV: {ex.Message}"); }
        }
    }
}
