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
| `dome [size] true [y]` | Clear trees/rocks, flatten (to height y if given), build. The double door goes where you look. |
| `undome` | Remove the last dome built (within 400 m). |
| `fort [size] [stake\|pole\|stone]` | Preview a round fort wall with green torches, centred on you. Size = inside diameter, default 30. |
| `fort [size] [type] true [y]` | Clear, flatten (to height y if given) and build. Stake walls get double gates at N/E/S/W; pole fence and stone wall are a closed ring. |
| `unfort` | Remove the last fort built (also removes the last fort made by the old aliases). |
| `getpos` | Print where you stand as `x y z`, the order `tp` uses. |

The dome: `woodwall` two rows high, a double `wood_door` in the bottom row centred on where you look (camera direction), a closed cone of `wood_roof` thatch at that piece's own pitch, and rings of `wood_pole2` columns every 7 m plus a centre post under the peak for support, and `piece_walltorch` sconces on the outer face of the bottom row (one each side of the door, then about every 6 m, 1.8 m up). The sconce's facing and the wall's thickness come from the prefabs' snap points and mesh bounds. Piece sizes and the roof slope come from the pieces' snap points at runtime (logged to `BepInEx\LogOutput.log` as `[SchuahBuild]`). Dome pieces carry the custom value `schuah_dome` (2 = latest, 1 = older); fort pieces `schuah_fort`.

The fort commands replace the old Server devcommands aliases (`alias_fort.yaml`, renamed to `alias_fort.yaml.retired-by-SchuahBuild` in the Gale profile's config so the alias doesn't shadow the command). Same geometry as before: wall line at size/2 + 0.5 m, a piece every 1.7 m, each set on the ground under it.

Build (compiles against the server's game DLLs and the Gale profile's BepInEx):

```
%LOCALAPPDATA%\Microsoft\dotnet\dotnet.exe build -c Release src\SchuahBuild
```

Install: copy `bin\Release\net48\SchuahBuild.dll` to the Gale profile's `BepInEx\plugins\Schuah-SchuahBuild\`. Restart the game to load it. Only the player running the commands needs it.
