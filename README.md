# Prototype — Lethal Company client-side menu (MelonLoader)

A mod-menu **framework** in the classic vertical text-list style (header banner /
translucent body / highlighted selection bar / footer). F4 toggles it; arrows navigate;
Enter/Right toggles or activates; Backspace/Left goes back.

This is the **MelonLoader port** of the original BepInEx build. Same features, same menu
layout, same Harmony patches — different loader.

## Scope / ground rules (read this)

Built for **private, friends-only lobbies** in Lethal Company, a **PvE co-op game with
no anticheat**, where everyone in the lobby has agreed to the mess.

- Self/local features (god mode, stamina, full-bright, ESP, crosshair) only change *your* client.
- The "Troll" gags affect the shared lobby — use them **only with friends who consented**.
- Not for random/public lobbies.
- **Do not** carry the off-host RPC technique into VAC/EAC/BattlEye games — that's an instant ban.
  This is a Lethal-Company-specific allowance *because* it has no anticheat.

Expect occasional **desync jank** from off-host actions (positions/state are host-authoritative).
That's inherent to client-side-while-someone-else-hosts, not a bug to fix.

## What changed from the BepInEx build

| BepInEx | MelonLoader |
|---|---|
| `[BepInPlugin]` + `BaseUnityPlugin` | `[MelonInfo]` + `[MelonGame]` + `MelonMod` |
| `Plugin.Log` (`ManualLogSource`) | `Log` shim over `MelonLogger` |
| `new Harmony(guid)` + `PatchAll()` | `HarmonyInstance.PatchAll(assembly)` (bundled 0Harmony) |
| Harmony NuGet package | `0Harmony.dll` shipped by MelonLoader — do not redistribute |
| `netstandard2.1` | `net472` (matches LC's Mono runtime + ML's assemblies) |
| Output → `BepInEx/plugins/Prototype` | Output → `Mods` (flat) |

Everything else — `MenuController`, `Esp`, `Features`, `Actions` — is unchanged.
The `Prototype_Host` DontDestroyOnLoad GameObject pattern is kept deliberately: `MelonMod`
is not a `MonoBehaviour` and does not receive `OnGUI`/`Update`, exactly like `BaseUnityPlugin`
didn't in LC.

## Build

1. Install the [.NET SDK](https://dotnet.microsoft.com/download) and a decompiler (**dnSpy**/ILSpy).
2. Install **MelonLoader 0.7.x (x64)** into your Lethal Company install.
3. Edit `<GameDir>` in `Prototype.csproj` to your Lethal Company install path.
4. `dotnet build -c Release` — the DLL auto-copies to `Mods`.
5. Launch. Press **F4**.

> Deployed flat (`Mods\Prototype.dll`), not into a subfolder. MelonLoader only loads a
> subfolder mod if that folder also contains a `manifest.json`; top-level DLLs load
> unconditionally, so flat is the fewer-moving-parts option. `manifest.json` stays in the
> repo for Thunderstore packaging and is no longer copied to the game.

Override the MelonLoader reference folder without touching the game install:

```
dotnet build -c Release -p:MelonLoaderDir="C:\path\to\MelonLoader\net472"
```

## File map

| File | Role |
|------|------|
| `src/PrototypeMod.cs` | MelonLoader entry point, Harmony bootstrap, host object, `Log` shim |
| `src/MenuController.cs` | Drawn IMGUI menu + keyboard nav + enum category state machine |
| `src/Features.cs` | Feature flags, per-frame runner, God Mode / fall-damage / movement / one-hit patches |
| `src/Actions.cs` | Teleports, player actions, item + enemy spawn, troll RPCs |
| `src/Visuals.cs` | Full-bright via an HDRP volume override |

## dnSpy workflow (verifying members)

Names of fields/methods change between game updates. Confirm against your version:

1. Open `<GameDir>/Lethal Company_Data/Managed/Assembly-CSharp.dll` in dnSpy.
2. Find the target — e.g. `PlayerControllerB.sprintMeter`, `PlayerControllerB.DamagePlayer`,
   `GrabbableObject.scrapValue`, the ship light switch interactable.
3. Drop the verified member name into the matching method here, rebuild.

Unity references resolve from `<GameDir>/Lethal Company_Data/Managed/UnityEngine*.dll`,
so the compile surface always matches the shipped Unity version.

## Not implemented (stubs on purpose)

- **Infinite Battery** — the flag and menu row exist; no write-back hook is wired.
- No-reload / weapon cooldown reset — needs the verified weapon cooldown member.
- Hazard ESP (turrets, landmines, spike traps) — needs the trap component types.
- Door/mine/terminal gags — the menu rows and structure are in place; wire the verified calls.

## Hot-reload / teardown

`OnDeinitializeMelon` unpatches Harmony, destroys the host GameObject, destroys the menu's
runtime textures and clears statics (`Features.ResetAll`, `MenuController.ResetInstance`).
`OnSceneWasInitialized` re-arms the host if a full scene reload ate it.
