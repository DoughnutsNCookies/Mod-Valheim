# Mod-Valheim

Sean's personal Valheim mods (BepInEx 5, Mono). Not client work.

## SchuahBuild

Console commands (F5) for building round houses. Needs `devcommands` (admin) for `dome`, `undome`, `fort`, `unfort` and `tp`; uses Server devcommands / World Edit Commands for clearing, flattening and removing.

| Command | What it does |
|---|---|
| `pos1`, `pos2`, `pos3` | Save where you stand as a point on a circle. Run one again to replace it. Saved to `BepInEx\config\schuah_build_positions.txt`. |
| `getmid` | Centre of the circle through the 3 points (circumcentre), its ground height and the circle's diameter. |
| `tp x y z` | Teleport (y = height). `tp` alone goes to the last `getmid` centre. |
| `dome [size]` | Preview with green torches, centred on you. Size = inside diameter, default 30 (same wall line as `fort 30`). |
| `dome [size] true [y]` | Clear trees/rocks, flatten (to height y if given), build. The gates go on the side you look at. |
| `undome` | Remove the last dome built (within 400 m). |
| `fort [size] [stake\|pole\|stone]` | Preview a round fort wall with green torches, centred on you. Size = inside diameter, default 30. |
| `fort [size] [type] true [y]` | Clear, flatten (to height y if given) and build. Stake walls get double gates at N/E/S/W; pole fence and stone wall are a closed ring. |
| `unfort` | Remove the last fort built (also removes the last fort made by the old aliases). |
| `canal [length] [width]` | Preview a straight canal with green torches on both banks. It starts at your feet and runs the way you look, snapped to the hammer's 22.5 degree steps. Default 100 m long (up to 300) and 8 m wide. |
| `canal dig [y]` | Dig the last previewed canal: clear trees and rocks in it, then lower everything above height y (default 27, 3 m under the sea) to y with dirt, never raising lower ground such as the seabed and gentle banks. World Edit only changes ground loaded around you (at least 64 m each way), so the canal is tracked in 10 m sections. While any are undug, walking along the canal in either direction digs the ones near you. The plan and progress are saved in `BepInEx\config\schuah_canal.txt`, so this carries on after a restart. `canal stop` stops it. `undo` reverts one pass. |
| `untorch [radius]` | Remove the green preview torches left by `dome` and `fort` within 300 m (or the radius given). Only unsaved preview torches; green torches you built are kept. |
| `lineup [count] [spacing] [left\|right] [both]` | Arm it, then place one piece on a wall with the hammer (e.g. a sconce on the canal bank). Copies go every `spacing` m along the wall to your left (or right): 60 at 5 m by default, up to 1000. Each copy is fitted to the wall where it lands, searching up to 6 m up or down. With `both`, every sconce also gets one facing it on the wall across (the other canal bank, up to 60 m away). Copies more than 40 m away go in as you walk along the line. `lineup stop` cancels; `lineup undo` removes the last line where it's loaded. |
| `getpos` | Print where you stand as `x y z`, the order `tp` uses. |

The dome is a regular polygon with one side per hammer rotation step (16 sides at the vanilla 22.5 degrees, read from `Player.m_placeRotationDegrees`), so every piece sits at an angle the hammer can also use and pieces you add snap to it properly. Each side is a whole number of `woodwall` panels (3 at size 30, about 30 m across inside), two rows high. A pair of `wood_gate` takes the middle slots of the side you look at, with `wood_wall_half` filling the gap above the gates. The thatch roof (`wood_roof`, ~26.6 degrees) is one facet per side, rows a roof piece apart, closed at the peak. `wood_pole2` columns (one per side every 7 m inwards, plus a centre post) hold it up, and `piece_walltorch` sconces sit on the outer face, one per side and one each side of the gates. Piece sizes, the roof slope, the sconce's facing and the wall's thickness come from the prefabs' snap points and mesh bounds at runtime (logged to `BepInEx\LogOutput.log` as `[SchuahBuild]`). Dome pieces carry the custom value `schuah_dome` (2 = latest, 1 = older); fort pieces `schuah_fort`.

The fort commands replace the old Server devcommands aliases (`alias_fort.yaml`, renamed to `alias_fort.yaml.retired-by-SchuahBuild` in the Gale profile's config so the alias doesn't shadow the command). Same geometry as before: wall line at size/2 + 0.5 m, a piece every 1.7 m, each set on the ground under it.

### Auto-repair

Building pieces within 100 m of any workbench go back to full health once they have gone 5 minutes without losing health (a base heals itself after a raid). Every 5 s the mod checks the loaded pieces, remembers each damaged one's health, and when it hasn't changed for the delay calls the game's own `WearNTear.Repair()`, which sends the repair to whichever game owns the piece. So it works on a dedicated server with only one player running the mod, but only while that player is near the base. A "Auto-repaired N piece(s)" message shows top left. Point at a piece and run `isfixable` to see `true`/`false` with the reason (distance to the nearest workbench, health, time left before it repairs). Settings in `BepInEx\config\schuah.build.cfg`, section `[AutoRepair]`: `Enabled`, `WorkbenchRadius` (100), `DelaySeconds` (300), `ScanSeconds` (5), `OnlyPlayerBuilt` (false). With `OnlyPlayerBuilt` off, pieces with no builder recorded are repaired too: ones placed from a blueprint (Infinity Hammer's `Remove creator data` strips the builder) and any ruins near the base.

### Radius torch

A **Radius torch** in the hammer's Misc tab (1 wood): a standing wood torch that draws a yellow circle on the ground, to see how far something reaches before you build it. The build ghost shows the circle at the default radius as you aim; each placed torch keeps its own radius (`schuah_radius` on the piece). `torchradius` shows the radius; `torchradius <metres>` changes the torch you point at, or the default for new ones (`[RadiusTorch] DefaultRadius`, 20). Added with Jotunn (a dependency now). It's a new piece (`piece_schuah_radiustorch`), so players without the mod don't see these torches.

### Base workbench (no spawns)

Point at a workbench and run `setbase` (or `setbase 150` for another radius): no mobs spawn within 100 m of it, measured flat (height ignored). `unsetbase` turns it back into a normal workbench; `bases` lists the known base workbenches and says whether you're inside one. The radius is saved on the workbench (`schuah_base`), so it stays with the world. It blocks wild spawns and raid spawns (`SpawnSystem.IsSpawnPointGood`/`Spawn`) and spawners such as nests (`SpawnArea.SpawnOne`) inside the radius. Mobs that spawn outside can still walk in, and dungeon/camp spawners (`CreatureSpawner`) aren't touched. Spawning runs on whichever player's game owns the area, so the block only works where that player has the mod. Settings: `[BaseSpawnBlock] Enabled`, `DefaultRadius` (100).

### Terrain limit (moved to SchuahDeepTerrain)

The 8 m dig limit is now its own small mod, so friends only need that one file. See SchuahDeepTerrain below.

## SchuahDeepTerrain

`deepterrain/SchuahDeepTerrain.dll` (source in `src/SchuahDeepTerrain`) lets ground move up to 40 m from its original height instead of 8 m, for example a canal below sea level (30) from ground at 46. It needs only BepInEx: no Jotunn, no commands.

The game only lets ground move 8 m from its original height: `TerrainComp.LevelTerrain` and `RaiseTerrain` clamp each change to ±8, and `ApplyToHeightmap` clamps the final height to original ±8 whenever a game draws the ground. A Harmony transpiler swaps those 8s for `[Terrain] MaxChange` (40 by default, 8 to 200), so the pickaxe, the hoe and World Edit's `terrain` can go further.

**Every player who visits deep-dug areas needs it.** The ground is saved the same for everyone, but each game draws it with its own limit: without the mod a player sees deep ground as only 8 m deep, and if they dig or level there, their game cuts it back to 8 m in that spot. To install, close Valheim and put the DLL in the Gale profile's `BepInEx\plugins\Schuah-SchuahDeepTerrain\` folder. The server doesn't need it.

## Infinity Hammer tools

`infinity-tools/infinity_tools_canal.yaml` adds a **Canal** tool to the hammer (Misc tab). It needs Infinity Hammer and World Edit Commands, and goes in the Gale profile's `BepInEx\config\`. The tool shows a rectangle outline where you aim. Mouse wheel sets the width, Shift+Alt+wheel the length and Shift+Ctrl+wheel the rotation. Clicking runs `terrain max=27 smooth=0.3 paint=dirt` over it, which digs to 3 m under sea level so the sea fills it. Undo with NumPad7. Going deeper than 8 m below the original ground needs SchuahDeepTerrain.
