# Prototype — Lethal Company client-side menu

A BepInEx mod-menu **framework** in the classic vertical text-list style (header banner /
translucent body / highlighted selection bar / footer). Insert toggles it; arrows navigate;
Enter/Right toggles or activates; Backspace/Left goes back.

## Scope / ground rules (read this)

This is built for **private, friends-only lobbies** in Lethal Company, a **PvE co-op game with
no anticheat**, where everyone in the lobby has agreed to the mess.

- ✅ Self/local features (god mode, stamina, full-bright, ESP, crosshair) only change *your* client.
- ✅ The "Troll" gags affect the shared lobby — so use them **only with friends who consented**.
- ❌ Not for random/public lobbies. There's no "anonymization" here and that's intentional.
- ❌ **Do not** carry the off-host RPC technique into VAC/EAC/BattlEye games — that's an instant ban.
  This is a Lethal-Company-specific allowance *because* it has no anticheat.

Expect occasional **desync jank** from off-host actions (positions/state are host-authoritative).
That's inherent to client-side-while-someone-else-hosts, not a bug to fix.

## Build

1. Install [.NET SDK](https://dotnet.microsoft.com/download) and a decompiler (**dnSpy**/ILSpy).
2. Edit `<GameDir>` in `Prototype.csproj` to your Lethal Company install path.
3. `dotnet build -c Release` — the DLL auto-copies to `BepInEx/plugins/Prototype`.
4. Launch the game (BepInEx must already be installed). Press **Insert**.

## File map

| File | Role |
|------|------|
| `Plugin.cs` | BepInEx entry point, Harmony bootstrap, attaches components |
| `MenuController.cs` | The drawn IMGUI menu + keyboard nav + enum category state machine |
| `Features.cs` | Feature flags, per-frame runner, God Mode / fall-damage patches |
| `Esp.cs` | World→screen scrap & enemy labels (local view only) |
| `Actions.cs` | Teleports + the consensual shared-lobby gags |

## dnSpy workflow (filling in stubs)

Several spots are marked `stub` or "verify in dnSpy". The names of fields/methods change
between game updates, so confirm against your version:

1. Open `Lethal Company_Data/Managed/Assembly-CSharp.dll` in dnSpy.
2. Find the target — e.g. `PlayerControllerB.sprintMeter`, `PlayerControllerB.DamagePlayer`,
   `GrabbableObject.scrapValue`, the ship light switch interactable.
3. Drop the verified member name into the matching method here, rebuild.

## Not implemented (left as stubs on purpose)

No-reload / weapon cooldown reset, infinite battery write-back, hazard ESP, the door/mine/terminal
gags — the menu rows and structure are in place; wire the verified calls as you confirm them.
