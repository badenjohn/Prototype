using System;
using System.Collections.Generic;
using GameNetcodeStuff;
using Unity.Netcode;
using UnityEngine;

namespace Prototype
{
    /// <summary>
    /// Spawns scrap/items in front of the local player.
    ///
    /// Item prefabs are networked objects, so Spawn() is host-only — a client calling
    /// NetworkObject.Spawn is refused by netcode. Everything here is guarded on
    /// NetworkManager.IsServer and logs instead of throwing when we're not host.
    /// </summary>
    public static class ItemSpawner
    {
        private static System.Collections.Generic.List<Item> _catalogue;

        /// <summary>All spawnable items, alphabetised by itemName. Built once, then cached.</summary>
        public static System.Collections.Generic.List<Item> Catalogue()
        {
            if (_catalogue != null) return _catalogue;

            _catalogue = new System.Collections.Generic.List<Item>();

            var sor = StartOfRound.Instance;
            if (sor == null || sor.allItemsList == null || sor.allItemsList.itemsList == null)
                return _catalogue;

            foreach (var item in sor.allItemsList.itemsList)
            {
                if (item == null || item.spawnPrefab == null) continue;
                _catalogue.Add(item);
            }

            _catalogue.Sort((a, b) => string.CompareOrdinal(a.itemName, b.itemName));
            return _catalogue;
        }

        /// <summary>Called on mod unload so a hot-reload rebuilds against the live item table.</summary>
        public static void ResetCatalogue() => _catalogue = null;

        public static void Spawn(Item item, int count)
        {
            if (!Features.InGame || item == null || item.spawnPrefab == null) return;

            if (NetworkManager.Singleton == null || !NetworkManager.Singleton.IsServer)
            {
                Log.Warn($"[spawn] {item.itemName}: host only (networked prefabs cannot be spawned by a client)");
                return;
            }

            var p = Features.LocalPlayer;
            int placed = 0;

            for (int i = 0; i < count; i++)
            {
                Vector3 pos = p.transform.position
                            + p.transform.forward * (1.4f + 0.45f * i)
                            + Vector3.up * 0.35f;

                var go = UnityEngine.Object.Instantiate(item.spawnPrefab, pos, Quaternion.identity);
                if (go == null) continue;

                var grab = go.GetComponent<GrabbableObject>();
                if (grab != null)
                {
                    grab.itemProperties = item;
                    grab.scrapValue = UnityEngine.Random.Range(20, 80);
                    grab.fallTime = 0f;
                    grab.reachedFloorTarget = false;
                }

                var net = go.GetComponent<NetworkObject>();
                if (net == null)
                {
                    Log.Warn($"[spawn] {item.itemName}: prefab has no NetworkObject, discarding");
                    UnityEngine.Object.Destroy(go);
                    continue;
                }

                net.Spawn(true);
                placed++;
            }

            Log.Msg($"[spawn] {item.itemName} x{placed}");
        }
    }

    /// <summary>
    /// Local + relayed combat helpers. KillAll leans on EnemyAI.KillEnemyServerRpc, which
    /// carries RequireOwnership = false — the server relays it and every client removes the
    /// enemy, so this works from a client as well as the host.
    /// </summary>
    public static class Combat
    {
        public static void KillAllEnemies()
        {
            var rm = RoundManager.Instance;
            if (rm == null || rm.SpawnedEnemies == null) return;

            var snapshot = new List<EnemyAI>(rm.SpawnedEnemies);
            int killed = 0;

            foreach (var enemy in snapshot)
            {
                if (enemy == null || enemy.isEnemyDead) continue;

                try
                {
                    enemy.KillEnemyServerRpc(true);
                    killed++;
                }
                catch (Exception ex)
                {
                    Log.Warn($"[combat] kill failed on {enemy.GetType().Name}: {ex.GetType().Name}");
                }
            }

            Log.Msg($"[combat] killed {killed} enemies");
        }

        /// <summary>Restores local health. Damage and health are ints on PlayerControllerB.</summary>
        public static void HealSelf()
        {
            if (!Features.InGame) return;

            var p = Features.LocalPlayer;
            int before = p.health;
            p.health = 100;
            Log.Msg($"[combat] heal {before} -> {p.health}");
        }

        /// <summary>
        /// Adds credits through the terminal's sync RPC. ServerRpc with the default
        /// RequireOwnership = true, so host only — the client call is dropped by netcode.
        /// </summary>
        public static void AddCredits(int amount)
        {
            var terminal = UnityEngine.Object.FindObjectOfType<Terminal>();
            if (terminal == null) { Log.Warn("[combat] no terminal in scene"); return; }

            var nm = NetworkManager.Singleton;
            if (nm == null || !nm.IsServer) { Log.Warn("[combat] credits: host only"); return; }

            int before = terminal.groupCredits;
            terminal.SyncGroupCreditsServerRpc(before + amount, 0);
            Log.Msg($"[combat] credits {before} -> {before + amount}");
        }
    }

    /// <summary>
    /// Spawns inside enemies from the current level's enemy table.
    ///
    /// RoundManager.SpawnEnemyServerRpc carries the default RequireOwnership = true, so
    /// this is host-only — a client's call is dropped, hence the explicit guard.
    /// </summary>
    public static class EnemySpawner
    {
        private static List<SpawnableEnemyWithRarity> _catalogue;

        public static List<SpawnableEnemyWithRarity> Catalogue()
        {
            if (_catalogue != null) return _catalogue;

            _catalogue = new List<SpawnableEnemyWithRarity>();

            var rm = RoundManager.Instance;
            if (rm == null || rm.currentLevel == null || rm.currentLevel.Enemies == null)
                return _catalogue;

            foreach (var entry in rm.currentLevel.Enemies)
            {
                if (entry == null || entry.enemyType == null) continue;
                _catalogue.Add(entry);
            }

            _catalogue.Sort((a, b) => string.CompareOrdinal(a.enemyType.enemyName, b.enemyType.enemyName));
            return _catalogue;
        }

        public static void ResetCatalogue() => _catalogue = null;

        /// <summary>index is the position in RoundManager.currentLevel.Enemies.</summary>
        public static void Spawn(int index, int count)
        {
            var rm = RoundManager.Instance;
            if (rm == null || rm.currentLevel == null || rm.currentLevel.Enemies == null) return;

            var nm = NetworkManager.Singleton;
            if (nm == null || !nm.IsServer) { Log.Warn("[spawn] enemies: host only"); return; }

            if (index < 0 || index >= rm.currentLevel.Enemies.Count) return;

            var p = Features.LocalPlayer;
            string name = rm.currentLevel.Enemies[index].enemyType.enemyName;

            for (int i = 0; i < count; i++)
            {
                Vector3 pos = p.transform.position + p.transform.forward * (3.5f + 1.2f * i);
                try
                {
                    rm.SpawnEnemyServerRpc(pos, 0f, index);
                }
                catch (Exception ex)
                {
                    Log.Warn($"[spawn] {name} failed: {ex.GetType().Name}: {ex.Message}");
                    return;
                }
            }

            Log.Msg($"[spawn] {name} x{count} (index {index})");
        }
    }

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

        // Bring is held, not one-shot: the target's owning client re-stamps its own position
        // every tick, so a single move is erased within a frame or two. We re-apply for a
        // short window to keep the proxy pinned where we want it.
        private static readonly List<PlayerControllerB> _holdTargets = new List<PlayerControllerB>();
        private static float _holdUntil;
        private static float _nextRpc;
        private const float HoldSeconds = 4f;
        private const float RpcInterval = 0.2f;      // 5 Hz; ClientRpc fan-out isn't free

        /// <summary>Starts a short hold that drags <paramref name="target"/> to the local player.</summary>
        public static void Bring(PlayerControllerB target)
        {
            if (!Features.InGame || target == null) return;

            var p = Features.LocalPlayer;
            if (target == p) return;

            _holdTargets.Clear();
            _holdTargets.Add(target);
            _holdUntil = Time.time + HoldSeconds;
            _nextRpc = 0f;

            Apply(target);
            Log.Msg($"[player] bringing {Describe(target)} (hold {HoldSeconds:0}s)");
        }

        /// <summary>Same hold, applied to every other player at once.</summary>
        public static void BringAll()
        {
            var sor = StartOfRound.Instance;
            var p = Features.LocalPlayer;
            if (sor == null || p == null) return;

            _holdTargets.Clear();
            foreach (var other in sor.allPlayerScripts)
            {
                if (other == null || other == p) continue;
                if (!other.isPlayerControlled) continue;
                _holdTargets.Add(other);
            }

            if (_holdTargets.Count == 0) return;

            _holdUntil = Time.time + HoldSeconds;
            _nextRpc = 0f;

            foreach (var t in _holdTargets) Apply(t);
            Log.Msg($"[player] bringing {_holdTargets.Count} players");
        }

        /// <summary>Driven from FeatureRunner.Update while a hold is active.</summary>
        public static void Tick()
        {
            if (_holdTargets.Count == 0) return;

            if (Time.time > _holdUntil || !Features.InGame || Features.LocalPlayer == null)
            {
                _holdTargets.Clear();
                return;
            }

            for (int i = _holdTargets.Count - 1; i >= 0; i--)
            {
                var t = _holdTargets[i];
                if (t == null) { _holdTargets.RemoveAt(i); continue; }
                Apply(t);
            }
        }

        private static void Apply(PlayerControllerB target)
        {
            var p = Features.LocalPlayer;
            if (p == null || target == null) return;

            Vector3 landing = p.transform.position + p.transform.forward * 1.4f + Vector3.up * 0.1f;

            // Local proxy move every frame keeps it pinned on our own screen.
            Move(target, landing, keepFacing: false);

            // Network push at a sane rate so the host and other clients follow along.
            if (Time.time < _nextRpc) return;
            _nextRpc = Time.time + RpcInterval;

            var teleporter = FindShipTeleporter();
            if (teleporter == null) return;

            // playerObj is an INDEX into StartOfRound.allPlayerScripts, not playerClientId.
            int index = System.Array.IndexOf(StartOfRound.Instance.allPlayerScripts, target);
            if (index < 0) return;

            try
            {
                teleporter.TeleportPlayerOutServerRpc(index, landing);
            }
            catch (Exception ex)
            {
                Log.Warn($"[player] TeleportPlayerOutServerRpc failed: {ex.GetType().Name}: {ex.Message}");
                _holdTargets.Remove(target);
            }
        }

        /// <summary>
        /// Kills <paramref name="target"/> through the damage RPC.
        ///
        /// KillPlayerServerRpc is private and ownership-guarded, so it is unreachable from a
        /// client. DamagePlayerFromOtherClientServerRpc is public with RequireOwnership=false:
        /// the server relays it, the target's own client applies it, and death is real and
        /// permanent. Radioactive until they're revived.
        /// </summary>
        public static void Kill(PlayerControllerB target)
        {
            if (!Features.InGame || target == null) return;

            var p = Features.LocalPlayer;
            if (target == p) return;

            if (target.isPlayerDead)
            {
                Log.Msg($"[player] {Describe(target)} is already dead");
                return;
            }

            const int hits = 5;
            const int damagePerHit = 40;          // health is 100; 5x40 clears any regen

            int who = (int)p.playerClientId;

            for (int i = 0; i < hits; i++)
                target.DamagePlayerFromOtherClientServerRpc(damagePerHit, Vector3.zero, who);

            Log.Msg($"[player] killed {Describe(target)} ({hits}x{damagePerHit} damage rpc, from {who})");
        }

        /// <summary>Kills every other player in the lobby.</summary>
        public static void KillAll()
        {
            var sor = StartOfRound.Instance;
            if (sor == null) return;

            int n = 0;
            foreach (var other in sor.allPlayerScripts)
            {
                if (other == null || other == Features.LocalPlayer) continue;
                if (other.isPlayerDead) continue;
                Kill(other);
                n++;
            }

            Log.Msg($"[player] kill all -> {n} targets");
        }

        /// <summary>
        /// Heals through PlayerControllerB.HealServerRpc. Blob is 1,0,0,0 — default
        /// RequireOwnership = true, so this only lands when you're the host.
        /// </summary>
        public static void Heal(PlayerControllerB target)
        {
            if (target == null) return;

            var nm = NetworkManager.Singleton;
            if (nm == null || !nm.IsServer) { Log.Warn("[player] heal: host only"); return; }

            try
            {
                target.HealServerRpc();
                Log.Msg($"[player] healed {Describe(target)}");
            }
            catch (Exception ex)
            {
                Log.Warn($"[player] heal failed: {ex.GetType().Name}: {ex.Message}");
            }
        }

        public static void HealAll()
        {
            var sor = StartOfRound.Instance;
            if (sor == null) return;
            foreach (var other in sor.allPlayerScripts)
                if (other != null) Heal(other);
        }

        /// <summary>Sends one player to the ship using the teleporter's server RPC.</summary>
        public static void SendToShip(PlayerControllerB target)
        {
            var sor = StartOfRound.Instance;
            if (sor == null || target == null) return;

            var teleporter = FindShipTeleporter();
            if (teleporter == null) { Log.Warn("[player] no teleporter in scene"); return; }

            int index = System.Array.IndexOf(sor.allPlayerScripts, target);
            if (index < 0) return;

            Vector3 landing = sor.elevatorTransform != null
                ? sor.elevatorTransform.position + Vector3.up * 0.2f
                : target.transform.position;

            try { teleporter.TeleportPlayerOutServerRpc(index, landing); Log.Msg($"[player] sent {Describe(target)} to ship"); }
            catch (Exception ex) { Log.Warn($"[player] send to ship failed: {ex.GetType().Name}"); }
        }

        public static void SendAllToShip()
        {
            var sor = StartOfRound.Instance;
            if (sor == null) return;

            foreach (var other in sor.allPlayerScripts)
            {
                if (other == null || other == Features.LocalPlayer) continue;
                SendToShip(other);
            }
        }

        /// <summary>
        /// Finds a ShipTeleporter in the loaded scene. Resources.FindObjectsOfTypeAll sees
        /// inactive objects too, which matters because the inverse teleporter only becomes
        /// active once it has been bought.
        /// </summary>
        public static ShipTeleporter FindShipTeleporter()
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

        /// <summary>
        /// Warps to the building's main entrance. Picks the EntranceTeleport flagged
        /// isEntranceToBuilding (the fire-exit ones are not flagged) and aims at its
        /// entrancePoint, which is the outside face.
        /// </summary>
        public static void ToMainEntrance()
        {
            if (!Features.InGame) return;

            foreach (var entrance in UnityEngine.Object.FindObjectsOfType<EntranceTeleport>())
            {
                if (entrance == null || !entrance.isEntranceToBuilding) continue;

                Transform point = entrance.entrancePoint != null ? entrance.entrancePoint : entrance.transform;
                Warp(point.position + Vector3.up * 0.2f);
                Log.Msg($"[tp] main entrance (id={entrance.entranceId})");
                return;
            }

            Log.Warn("[tp] no main entrance in this scene");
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

        /// <summary>Teleports every loose scrap item to the local player, ringing them out.</summary>
        public static void PullAllScrap()
        {
            if (!Features.InGame) return;
            var p = Features.LocalPlayer;

            int moved = 0;
            foreach (var item in UnityEngine.Object.FindObjectsOfType<GrabbableObject>())
            {
                if (item == null || item.isHeld) continue;

                // Ring placement so a dozen items don't stack inside one another.
                float angle = moved * 0.7f;
                Vector3 offset = new Vector3(Mathf.Cos(angle), 0f, Mathf.Sin(angle)) * (1.2f + 0.12f * moved);
                item.transform.position = p.transform.position + offset + Vector3.up * 0.3f;

                if (++moved >= 60) break;      // ceiling: park the rest where they are
            }

            Log.Msg($"[tp] pulled {moved} scrap");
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

        // ---- Host-only lobby controls ----
        // Both are ServerRpc with the default RequireOwnership = true, so only the host
        // can fire them. Calling from a client is silently dropped by netcode.
        public static void EjectPlayers()
        {
            var sor = StartOfRound.Instance; if (sor == null) return;
            if (!IsHost()) { Log.Warn("[Troll] eject: host only"); return; }
            try { sor.ManuallyEjectPlayersServerRpc(); Log.Msg("[Troll] ejected players"); }
            catch (Exception ex) { Log.Warn($"[Troll] Eject: {ex.Message}"); }
        }

        public static void ReviveAll()
        {
            var sor = StartOfRound.Instance; if (sor == null) return;
            if (!IsHost()) { Log.Warn("[Troll] revive all: host only"); return; }
            try { sor.Debug_ReviveAllPlayersServerRpc(); Log.Msg("[Troll] revived all"); }
            catch (Exception ex) { Log.Warn($"[Troll] ReviveAll: {ex.Message}"); }
        }

        // ---- Traps ----
        // Landmine.ExplodeMineServerRpc carries RequireOwnership = false, so any client
        // can detonate any armed mine in the level.
        public static void DetonateAllMines()
        {
            int fired = 0;
            foreach (var mine in UnityEngine.Object.FindObjectsOfType<Landmine>())
            {
                if (mine == null || mine.hasExploded) continue;
                try { mine.ExplodeMineServerRpc(); fired++; }
                catch (Exception ex) { Log.Warn($"[Troll] mine: {ex.GetType().Name}"); }
            }
            Log.Msg($"[Troll] detonated {fired} mines");
        }

        // ---- Turrets ----
        // ToggleTurretServerRpc is also RequireOwnership = false.
        public static void SetTurrets(bool enabled)
        {
            int n = 0;
            foreach (var turret in UnityEngine.Object.FindObjectsOfType<Turret>())
            {
                if (turret == null) continue;
                try { turret.ToggleTurretServerRpc(enabled); n++; }
                catch (Exception ex) { Log.Warn($"[Troll] turret: {ex.GetType().Name}"); }
            }
            Log.Msg($"[Troll] turrets {(enabled ? "on" : "off")} x{n}");
        }

        // ---- Clock / ship ----
        // SetShipLeaveEarlyServerRpc and PressTeleportButtonServerRpc are both
        // RequireOwnership = false — clients can force the vote and the beam.
        public static void LeaveEarly()
        {
            var tod = TimeOfDay.Instance;
            if (tod == null) { Log.Warn("[Troll] no TimeOfDay"); return; }
            try { tod.SetShipLeaveEarlyServerRpc(); Log.Msg("[Troll] leave early vote forced"); }
            catch (Exception ex) { Log.Warn($"[Troll] leave early: {ex.Message}"); }
        }

        public static void BeamUp()
        {
            var teleporter = PlayerActions.FindShipTeleporter();
            if (teleporter == null) { Log.Warn("[Troll] no teleporter in scene"); return; }
            try { teleporter.PressTeleportButtonServerRpc(); Log.Msg("[Troll] teleporter pressed"); }
            catch (Exception ex) { Log.Warn($"[Troll] beam: {ex.Message}"); }
        }

        private static bool IsHost()
            => Unity.Netcode.NetworkManager.Singleton != null
               && Unity.Netcode.NetworkManager.Singleton.IsServer;
    }
}
