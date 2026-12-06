# Prototype — Lethal Company client-side menu (MelonLoader)

This is the MelonLoader port of Prototype. If you’ve used the BepInEx build, the menu should look familiar. It’s the same vertical list, with a header, a translucent background, a highlight on the selected row, and a footer.

F4 opens and closes the menu. Up and Down move through the list. Enter or Right selects an item or toggles it. Backspace or Left takes you back one level.

## Scope / ground rules (read this)

I built this for private Lethal Company lobbies where everyone knows the mod is running and is okay with it.

- God mode, stamina, full-bright, ESP, and the crosshair run on your client.
- The **Troll** menu affects the shared lobby. Check with the people you’re playing with before using it.
- Keep it out of public lobbies, and keep the networking code specific to Lethal Company.

If someone else is hosting, you might see a player move and then snap back. The host still controls positions and shared state, so what you see locally won’t always stick.

## What changed from the BepInEx build

| | BepInEx | MelonLoader |
|---|---|---|
| Entry point | `[BepInPlugin]` on `BaseUnityPlugin` | `[MelonInfo]` and `[MelonGame]` on a `MelonMod` |
| Logging | `Plugin.Log` (`ManualLogSource`) | `Log` wrapper around `MelonLogger` |
| Patch setup | `new Harmony(guid)` then `PatchAll()` | `HarmonyInstance.PatchAll(assembly)` |
| Harmony reference | NuGet package | `0Harmony.dll` from the MelonLoader install |
| Target framework | `netstandard2.1` | `net472` |
| Build output | `BepInEx/plugins/Prototype` | `Mods/Prototype.dll` |

`MenuController`, `Esp`, `Features`, and `Actions` are unchanged. MelonLoader already ships Harmony, so don’t include another copy of `0Harmony.dll` in the mod package.

I kept `Prototype_Host` from the old build. It’s a `DontDestroyOnLoad` GameObject that gives the menu a `MonoBehaviour` for `Update` and `OnGUI`. `PrototypeMod` handles loading and unloading.

## Build

1. Install the [.NET SDK](https://dotnet.microsoft.com/download).
2. Install **MelonLoader 0.7.x (x64)** in your Lethal Company folder.
3. Open `Prototype.csproj` and set `<GameDir>` to that folder.
4. Run `dotnet build -c Release` from the repo root.
5. Launch the game and press **F4**.

The build copies the DLL straight to `Mods\Prototype.dll`. `manifest.json` is for the Thunderstore package, so it stays in the repo.

If you keep your MelonLoader references somewhere else, pass the path on the command line:

```powershell
dotnet build -c Release -p:MelonLoaderDir="C:\path\to\MelonLoader\net472"
```

## File map

| File | What’s in it |
|---|---|
| `src/PrototypeMod.cs` | Loader callbacks, Harmony setup, `Prototype_Host`, and the `Log` wrapper |
| `src/MenuController.cs` | Menu drawing, keyboard input, and switching between categories |
| `src/Features.cs` | Feature flags, per-frame updates, and patches for god mode, fall damage, movement, and one-hit kills |
| `src/Actions.cs` | Teleports, player actions, item and enemy spawning, and the Troll menu actions |
| `src/Visuals.cs` | The HDRP volume override used for full-bright |

## dnSpy workflow (verifying members)

If a game update breaks a reference, start with the DLL from your own install:

```text
<GameDir>\Lethal Company_Data\Managed\Assembly-CSharp.dll
```

1. Open it in dnSpy or ILSpy.
2. Find the class used by the broken feature. For stamina, for example, look in `PlayerControllerB` for `sprintMeter`. For damage patches, check the signature of `DamagePlayer`.
3. Update the matching reference in `src` and rebuild.

The project also takes its `UnityEngine*.dll` references from the game’s `Managed` folder. If you have more than one copy of the game installed, make sure `<GameDir>` points to the one you’re launching.

## Not implemented (stubs on purpose)

A few entries are visible in the menu even though the code behind them is unfinished.

- **Infinite Battery:** The toggle sets a flag. Nothing writes the battery charge back yet.
- **No reload / cooldown reset:** I still need to confirm which member controls the weapon cooldown.
- **Hazard ESP:** The component types for turrets, landmines, and spike traps still need checking.
- **Door, mine, and terminal gags:** The menu rows are there. The actions aren’t wired up.

## Hot-reload / teardown

`OnDeinitializeMelon` removes Prototype’s Harmony patches and destroys the host object and the menu textures. It also calls `Features.ResetAll` and `MenuController.ResetInstance` so a reload starts with fresh state.

If a full scene reload takes `Prototype_Host` with it, `OnSceneWasInitialized` creates it again.
