Dawn of War IV VR

Unofficial, free fan mod. Not made or endorsed by KING Art, PLAION, Deep Silver or
Games Workshop. The official game: https://store.steampowered.com/app/2272360/
Play solo Skirmish. Multiplayer is untested; don't use the mod online.

PERFORMANCE IS THE MAIN LIMIT
Expect about 45 fps on most maps, even on a fast PC. That is well below a headset's
refresh rate, so the view is less smooth than in a native VR game. Big battles drop
lower, to 26-28 fps in the largest late-game fights. These numbers are from a Ryzen
7700X and RTX 4090; a slower PC will run lower.

WHAT YOU NEED
- Warhammer 40,000: Dawn of War IV on Steam, Steam build 27447005.
  The installer checks the game files before updating your VR copy. If Steam
  updates the game, the mod stays off until it supports the new build.
- A PC VR headset with SteamVR set as the OpenXR runtime. Tested on a Valve Index.
- Index or Quest Touch controllers, or keyboard and mouse with
  Camera only. Quest: stream through Steam Link, Virtual Desktop in SteamVR mode, or Quest
  Link with SteamVR as the OpenXR runtime. Quest is untested so far.
- A strong PC. See PERFORMANCE above.
- About 1 GB free on your system drive, and internet for the first install.

UPDATING FROM AN EARLIER VERSION
Quit the game. Extract the new ZIP to a fresh folder and run its DawnOfWar4VR.cmd.
Click Update, then Play in VR. Your dashboard layout and mod settings carry over.

INSTALL
1. Extract the ZIP anywhere and double-click DawnOfWar4VR.cmd. Windows may warn you
   because the mod isn't signed: click More info, then Run anyway. A PowerShell
   window stays open behind the installer while it is open; it closes with it.
2. Work down the five steps in the window. Each one says what's wrong and how to fix it.
   Install downloads BepInEx and makes a VR copy of the game's program files in
   %LOCALAPPDATA%\DawnOfWar4VR\player\game. It links to your Steam game data. Your Steam
   folder isn't changed, so a normal Steam launch stays unmodded.
3. Click Play in VR. The first start takes several minutes while BepInEx prepares the
   game. Later starts are faster. Windows Firewall asks about the VR copy of
   DawnOfWar4.exe the first time, because it's a new program path. Solo Skirmish worked
   with the question left open; your normal Steam game keeps its own setting.

CONTROLS
Motion controls (default): trigger selects, A or X gives orders, sticks move and turn,
grip both hands to scale and move the battlefield. Hold B or Y to recenter.
Drag the trigger to draw a box facing you. Include a squad centre or a
soldier's feet to select the squad. Hold the opposite A/X to add squads.
Recentering keeps your panel layout. To restore the default panels, point at RESET UI
beside VR CONTROLS and hold the trigger for two seconds. Aim away to cancel.
If you lose the panels, recenter to bring RESET UI within reach.
Camera only: the headset shows the game camera. Play with keyboard and mouse. F8 recenters.

KNOWN ISSUES
- Aim at open ground for waypoints. A hit on a building can send a unit to a
  different point on that building.
- Moving squads and uneven ground can affect selection near a box edge.
  For a single squad, aim between its soldiers and tap the trigger.
- The pointer can't scroll lists, such as the painter's style lists.
- Performance: about 45 fps on most maps and 26-28 fps in large battles. Big battles
  are slow in the flat game too.

SAVES
Before the first VR launch the installer copies your save folder to
%LOCALAPPDATA%\DawnOfWar4VR\player\backups. VR and normal play share the same saves.

UNINSTALL
Click Uninstall. It removes the VR copy. Settings, logs and save backups stay in
%LOCALAPPDATA%\DawnOfWar4VR\player. Delete that folder to remove everything.

PROBLEMS
Open logs, then report the issue on the GitHub page with the newest log. Logs can hold
your Windows user name.
