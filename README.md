# Dawn of War IV VR

VR for Warhammer 40,000: Dawn of War IV with full motion controls. The battlefield sits on a
table in front of you: select and order units with hand lasers, grab the world to move, scale
and turn it, and recall control groups from buttons above the battle HUD. Prefer keyboard
and mouse? Camera only mode puts the game camera in the headset instead.

**Unofficial, free fan mod.** Not made or endorsed by KING Art, PLAION, Deep Silver or Games
Workshop. The official game: <https://store.steampowered.com/app/2272360/>. Tested in solo
Skirmish only. Multiplayer is untested; don't use the mod online.

**Performance is the main limit.** Expect about 45 fps on most maps, even on a fast PC. That is
well below a headset's refresh rate, so the view is less smooth than in a native VR game. Big
battles drop lower, to 26-28 fps in the largest late-game fights. These numbers are from a
Ryzen 7700X and RTX 4090; a slower PC will run lower.

## For players

### What you need

- Dawn of War IV on Steam, Steam build 27447005 (December 2026). The installer checks the
  build. After a game update the mod stays off until a mod release supports the new build.
- A PC VR headset with SteamVR as the OpenXR runtime. Tested on a Valve Index.
- Index or Quest Touch controllers, or keyboard and mouse with
  Camera only. Quest: stream through Steam Link, Virtual Desktop in SteamVR mode, or Quest
  Link with SteamVR as the OpenXR runtime. Quest is untested so far.
- A strong PC. Expect about 45 fps on most maps and 26-28 fps in the biggest late-game
  battles, measured on a Ryzen 7700X and RTX 4090.
- About 1 GB free on your system drive, and internet for the first install.

### Install and play

**Updating from an earlier version?** Quit the game, extract the new ZIP to a fresh folder
and run its `DawnOfWar4VR.cmd`. Click **Update**, then **Play in VR**.
The installer keeps your dashboard layout and mod settings.

1. Download the ZIP from [the latest release](https://github.com/Joe975/dawn-of-war-4-vr/releases/latest), extract it anywhere and double-click
   `DawnOfWar4VR.cmd`. Windows may warn you because the mod isn't signed: click More info,
   then Run anyway. A PowerShell window stays open behind the installer while it is open and
   closes with it.
2. Work down the five steps in the window. Install downloads BepInEx from its official build
   server (checked by hash) and makes a VR copy of the game's program files in
   `%LOCALAPPDATA%\DawnOfWar4VR\player\game`, linked to your Steam game data. Your Steam folder
   isn't changed, so a normal Steam launch stays unmodded.
3. Click Play in VR. The first start takes several minutes while BepInEx prepares the game.
   Windows Firewall asks about the VR copy of `DawnOfWar4.exe` the first time; solo Skirmish
   works with the question left open.

The installer backs up your saves before the first VR launch. VR and normal play share saves.
Uninstall removes the VR copy; settings, logs and backups stay in
`%LOCALAPPDATA%\DawnOfWar4VR\player`.

### Controls

Motion controls (default): trigger selects, A or X gives orders, sticks move and turn, grip
both hands to scale and move the battlefield, hold B or Y to recenter. An in-game panel lists
the rest. Your hands show the game's own power fist (left) and bolt pistol (right).

- Tap between soldiers to select their squad. Drag to draw a box facing you. Include a
  squad centre or a soldier's feet to select the squad.
- Recentering keeps your layout. To restore the default panels, point at **RESET UI**
  beside **VR CONTROLS** and hold the trigger for two seconds. Aim away to cancel.

Camera only: the headset shows the game camera and you play with keyboard and mouse. F8
recenters.

### Known issues

- Aim at open ground for waypoints. A hit on a building can send a unit to a different point on that building.
- Moving squads and uneven ground can affect selection near the edge of the box.
- The pointer can't scroll lists, such as the painter's style lists.
- Performance: about 45 fps on most maps and 26-28 fps in large battles. Big battles are slow
  in the flat game too.

### Reporting a problem

Open an issue with the newest log (Open logs in the installer window). Logs can hold your
Windows user name; remove it before posting if you like.

## For developers

The mod is a BepInEx 6 (IL2CPP) plugin in `src/XrStereo`. It renders each eye from the game's
camera and submits it through SteamVR's OpenXR loader. Nothing from the game is in this
repository: hooks are pinned to the supported build by file hashes, and the plugin builds
against interop assemblies that BepInEx generates on your own machine.

- Build: run the player package once so the VR copy has BepInEx and its interop folder, then
  `dotnet build src/XrStereo/XrStereo.csproj -c Release "-p:BepInExDir=%LOCALAPPDATA%/DawnOfWar4VR/player/game/BepInEx"`.
- Offline tests: `dotnet run --project tests/MotionTests` and
  `dotnet run --project tests/HudPartsTests`.
- Player package: `scripts/package-public.ps1 -Plugin <XrStereo.dll> -Destination <new folder>`,
  then `tests/PublicPlayerTests.ps1 -Package <extracted package> -Scratch <new folder>`.
  `tests/PackagePublicTests.ps1 -Scratch <new folder>` checks the ZIP itself.
- `CONTROLS.md` describes the controls design and its settings. Every tunable value is a
  setting in `BepInEx/config/local.dow4vr.xr-stereo.cfg`.

## Licence

MIT, see `LICENSE`. BepInEx and other third-party parts: `player/THIRD_PARTY_NOTICES.txt`.
Warhammer 40,000 and Dawn of War are trademarks of their owners; this project claims no
rights in them.
