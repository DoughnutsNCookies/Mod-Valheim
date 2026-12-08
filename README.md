# Mod-Valheim

Sean's personal Valheim mods (BepInEx 5, Mono). Not client work.

## SchuahBuild

Console commands (F5) for building round houses. Needs `devcommands` (admin) for `dome`, `undome` and `tp`; uses Server devcommands / World Edit Commands for clearing, flattening and removing.

| Command | What it does |
|---|---|
| `pos1`, `pos2`, `pos3` | Save where you stand as a point on a circle. Run one again to replace it. Saved to `BepInEx\config\schuah_build_positions.txt`. |
| `getmid` | Centre of the circle through the 3 points (circumcentre), its ground height and the circle's diameter. |
| `tp x y z` | Teleport (y = height). `tp` alone goes to the last `getmid` centre. |
| `dome [size]` | Preview with green torches, centred on you. Size = inside diameter, default 30 (same wall line as `fort 30`). |
| `dome [size] true [y]` | Clear trees/rocks, flatten (to height y if given), build. The doorway faces the way you look. |
| `undome` | Remove the last dome built (within 400 m). |

The dome: `woodwall` two rows high, a 2.2 m doorway in the bottom row, a cone of `wood_roof` thatch at that piece's own pitch with a smoke hole at the top, and rings of `wood_pole2` columns every 7 m under the roof for support. Piece sizes and the roof slope come from the pieces' snap points at runtime (logged to `BepInEx\LogOutput.log` as `[SchuahBuild]`). Dome pieces carry the custom value `schuah_dome` (2 = latest, 1 = older).

Build (compiles against the server's game DLLs and the Gale profile's BepInEx):

```
%LOCALAPPDATA%\Microsoft\dotnet\dotnet.exe build -c Release src\SchuahBuild
```

Install: copy `bin\Release\net48\SchuahBuild.dll` to the Gale profile's `BepInEx\plugins\Schuah-SchuahBuild\`. Restart the game to load it. Only the player running the commands needs it.
