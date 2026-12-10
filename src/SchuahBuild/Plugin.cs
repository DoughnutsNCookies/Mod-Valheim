// SchuahBuild: console commands for building round houses in Valheim.
//
//   pos1 / pos2 / pos3     save where you stand (run again to replace one)
//   getmid                 centre of the circle through pos1-3, plus its diameter
//   tp x y z               teleport (y = height); "tp" alone goes to the last getmid centre
//   dome [size]            preview a dome centred on you (green torches)
//   dome [size] true [y]   clear, flatten (to height y if given) and build it
//   undome                 remove the last dome built (from up to 400 m away)
//
//   fort [size] [stake|pole|stone]          preview a round fort wall (green torches)
//   fort [size] [stake|pole|stone] true [y] clear, flatten (to height y if given) and build it
//   unfort                                   remove the last fort built
//   getpos                                   print where you stand as x y z
//
// size = inside diameter like fort (default 30, close to where fort 30's wall sits).
// The dome is a 16-sided polygon (one side per hammer rotation step), so every piece is at an
// angle the hammer can also use: wood walls two panels high, a pair of wood gates on the side you
// look at with half walls above them, a closed thatch roof at the roof piece's own pitch
// (wood_roof, ~26 degrees), wood poles under the roof for support, and wall sconces outside.
// Piece sizes and the roof slope are read from the pieces' snap points in the game, not guessed.
using System;
using System.Collections;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using BepInEx;
using HarmonyLib;
using UnityEngine;

namespace SchuahBuild
{
    [BepInPlugin("schuah.build", "SchuahBuild", "1.0.0")]
    [BepInDependency("com.jotunn.jotunn")]
    [Jotunn.Utils.NetworkCompatibility(Jotunn.Utils.CompatibilityLevel.NotEnforced, Jotunn.Utils.VersionStrictness.None)]
    public partial class Plugin : BaseUnityPlugin
    {
        const string Wall = "woodwall", Roof = "wood_roof", Pole = "wood_pole2", HalfWall = "wood_wall_half", Sconce = "piece_walltorch", Marker = "piece_groundtorch_green";
        const string Tag = "schuah_dome";  // custom value on every dome piece: 2 = latest dome, 1 = older ones
        const string Natural = "TreeBase,TreeLog,MineRock,MineRock5,Destructible,Pickable,StaticPhysics";
        const int WallRows = 2, DefaultSize = 30, Reach = 400;
        const float SconceHeight = 1.8f, PoleRingGap = 7f;

        static Plugin inst;
        static readonly Vector3?[] saved = new Vector3?[3];
        static Vector3? lastMid;
        static bool registered;
        static readonly CultureInfo Inv = CultureInfo.InvariantCulture;
        static string SavePath => Path.Combine(Paths.ConfigPath, "schuah_build_positions.txt");

        void Awake()
        {
            inst = this;
            BindAutoRepair();
            BindRadiusTorch();
            BindBaseBlock();
            Load();
            new Harmony("schuah.build").PatchAll();
        }

        [HarmonyPatch(typeof(Terminal), "InitTerminal")]
        static class RegisterCommands
        {
            static void Postfix()
            {
                if (registered) return;
                registered = true;
                for (int i = 0; i < 3; i++)
                {
                    int n = i;
                    new Terminal.ConsoleCommand($"pos{n + 1}", $"Save where you stand as point {n + 1} of a circle", a => SavePos(a, n));
                }
                new Terminal.ConsoleCommand("getmid", "Centre of the circle through pos1, pos2 and pos3", GetMid);
                new Terminal.ConsoleCommand("tp", "[x y z] Teleport (y = height). No numbers = the last getmid centre", Tp, isCheat: true);
                new Terminal.ConsoleCommand("dome", "[size] [true] [y] Preview, or with true build, a round wood house with a thatch cone roof", Dome, isCheat: true);
                new Terminal.ConsoleCommand("undome", "Remove the last dome built", a => Run(a.Context, $"object remove circle={Reach} filter=int,{Tag},2"), isCheat: true);
                new Terminal.ConsoleCommand("fort", "[size] [stake|pole|stone] [true] [y] Preview, or with true build, a round fort wall", Fort, isCheat: true);
                new Terminal.ConsoleCommand("unfort", "Remove the last fort built", Unfort, isCheat: true);
                new Terminal.ConsoleCommand("isfixable", "Point at a building piece: is it covered by auto-repair (true/false) and why", IsFixable);
                new Terminal.ConsoleCommand("torchradius", "[metres] Radius shown by radius torches: the one you point at, or the default for new ones", TorchRadius);
                new Terminal.ConsoleCommand("setbase", "[metres] Point at a workbench: no mobs spawn within this radius of it (default 100)", SetBase);
                new Terminal.ConsoleCommand("unsetbase", "Point at a base workbench: make it a normal workbench again", UnsetBase);
                new Terminal.ConsoleCommand("bases", "List base workbenches and whether you are inside one", ListBases);
                new Terminal.ConsoleCommand("canal", "[length] [width] Preview a straight canal from your feet the way you look; then: canal dig [y]", Canal, isCheat: true);
                new Terminal.ConsoleCommand("untorch", "[radius] Remove the green preview torches left by dome and fort (default 300 m)", Untorch);
                new Terminal.ConsoleCommand("lineup", "[count] [spacing] [left|right] Then place one piece on a wall: copies go along the wall (default 60, 5 m, left). lineup stop / lineup undo", Lineup, isCheat: true);
                new Terminal.ConsoleCommand("getpos", "Print where you stand as x y z (the order tp uses)", GetPos);
            }
        }

        // ---------- positions ----------

        static void SavePos(Terminal.ConsoleEventArgs a, int i)
        {
            var p = Player.m_localPlayer;
            if (!p) { a.Context.AddString("No player."); return; }
            saved[i] = p.transform.position;
            Save();
            a.Context.AddString($"pos{i + 1} saved: {Fmt(saved[i].Value)}");
            var missing = Enumerable.Range(0, 3).Where(k => saved[k] == null).Select(k => $"pos{k + 1}").ToList();
            a.Context.AddString(missing.Count == 0 ? "All 3 saved. Run getmid for the centre." : "Still needed: " + string.Join(", ", missing));
        }

        static void GetMid(Terminal.ConsoleEventArgs a)
        {
            if (saved.Any(s => s == null)) { a.Context.AddString("Save pos1, pos2 and pos3 first (stand on 3 points of the circle)."); return; }
            Vector3 A = saved[0].Value, B = saved[1].Value, C = saved[2].Value;
            // circumcentre in the ground plane (x, z)
            double ax = A.x, az = A.z, bx = B.x, bz = B.z, cx = C.x, cz = C.z;
            double d = 2 * (ax * (bz - cz) + bx * (cz - az) + cx * (az - bz));
            if (Math.Abs(d) < 0.01) { a.Context.AddString("The 3 points are (almost) in a straight line. Spread them around the circle."); return; }
            double a2 = ax * ax + az * az, b2 = bx * bx + bz * bz, c2 = cx * cx + cz * cz;
            float ux = (float)((a2 * (bz - cz) + b2 * (cz - az) + c2 * (az - bz)) / d);
            float uz = (float)((a2 * (cx - bx) + b2 * (ax - cx) + c2 * (bx - ax)) / d);
            float y = (A.y + B.y + C.y) / 3;
            if (ZoneSystem.instance && ZoneSystem.instance.GetGroundHeight(new Vector3(ux, 0, uz), out float g)) y = g;
            var mid = new Vector3(ux, y, uz);
            lastMid = mid;
            Save();
            float r = Vector2.Distance(new Vector2(ux, uz), new Vector2(A.x, A.z));
            a.Context.AddString($"Centre: {Fmt(mid)}   (circle diameter {2 * r:0.0} m)");
            a.Context.AddString($"Go there: tp {Fmt(mid)}   (or just: tp)");
        }

        static void Tp(Terminal.ConsoleEventArgs a)
        {
            var p = Player.m_localPlayer;
            if (!p) return;
            Vector3 to;
            if (a.Length == 1)
            {
                if (lastMid == null) { a.Context.AddString("Usage: tp x y z (y = height). Or run getmid first, then tp."); return; }
                to = lastMid.Value;
            }
            else if (a.Length >= 4 && F(a[1], out float x) && F(a[2], out float y) && F(a[3], out float z)) to = new Vector3(x, y, z);
            else { a.Context.AddString("Usage: tp x y z (y = height)"); return; }
            if (ZoneSystem.instance && ZoneSystem.instance.GetGroundHeight(to, out float g) && to.y < g) to.y = g;
            to.y += 0.3f;
            bool far = Vector3.Distance(p.transform.position, to) > 100;
            p.TeleportTo(to, p.transform.rotation, far);
            a.Context.AddString($"Teleporting to {Fmt(to)}");
        }

        // ---------- dome ----------

        static void Dome(Terminal.ConsoleEventArgs a)
        {
            var p = Player.m_localPlayer;
            if (!p) return;
            int size = DefaultSize; bool build = false; float? level = null;
            for (int i = 1; i < a.Length; i++)
            {
                if (a[i].Equals("true", StringComparison.OrdinalIgnoreCase)) build = true;
                else if (F(a[i], out float v))
                {
                    if (build) level = v;
                    else size = Mathf.RoundToInt(v);
                }
            }
            if (size < 8 || size > 100) { a.Context.AddString("Size must be 8 to 100 (inside diameter in metres)."); return; }

            var plan = Plan.Make(size, PlaceStep(p), out string err);
            if (plan == null) { a.Context.AddString(err); return; }
            Vector3 c = p.transform.position;
            int doorSide = plan.SideFacing(LookBearing(p));

            if (!build)
            {
                // green torches: every corner of the wall, both ends of the gateway, the centre
                var marks = plan.PreviewMarks(doorSide).ToList();
                marks.Add(Vector2.zero);
                Run(a.Context, string.Join(";", marks.Select(m => $"spawn_object {Marker} pos={m.y.ToString("0.00", Inv)},{m.x.ToString("0.00", Inv)} refRot=0,0,0 persist=false")));
                a.Context.AddString($"dome {size}: {plan.Describe()}.");
                a.Context.AddString($"The gates go on the side you are looking at (the 2 torches mark them). Build: dome {size} true   (or dome {size} true <height> to flatten to a height)");
                return;
            }
            inst.StartCoroutine(Build(a.Context, plan, c, doorSide, level));
        }

        static IEnumerator Build(Terminal t, Plan plan, Vector3 c, int doorSide, float? level)
        {
            int clearR = Mathf.CeilToInt(plan.OuterR + 4), levelR = Mathf.CeilToInt(plan.OuterR + 7);
            string smooth = (8f / levelR).ToString("0.000", Inv);
            string lv = level.HasValue ? "level=" + level.Value.ToString("0.##", Inv) : "level";
            Run(t, string.Join(";",
                $"object remove circle={clearR + 4} id={Marker}",
                $"object remove circle={clearR} type={Natural}",
                $"terrain {lv} circle={levelR} smooth={smooth} paint=grass",
                $"data set=int,{Tag},1 circle={Reach} filter=int,{Tag},2"));
            yield return new WaitForSeconds(1.5f);

            float ground = level ?? c.y;
            if (!level.HasValue && ZoneSystem.instance && ZoneSystem.instance.GetGroundHeight(c, out float g)) ground = g;
            var centre = new Vector3(c.x, ground, c.z);
            long creator = Game.instance.GetPlayerProfile().GetPlayerID();
            int count = 0;
            foreach (var (prefab, pos, rot) in plan.Pieces(centre, doorSide))
            {
                Spawn(prefab, pos, rot, creator, Tag);
                count++;
                if (count % 40 == 0) yield return null;
            }
            t.AddString($"Dome built: {count} pieces ({plan.Describe()}). Remove it with: undome");
        }

        // the way the camera looks, flattened (what you see in front of you), else the body's facing
        static float LookBearing(Player p)
        {
            var cam = GameCamera.instance ? GameCamera.instance.transform.forward : p.transform.forward;
            if (new Vector2(cam.x, cam.z).sqrMagnitude < 0.01f) cam = p.transform.forward;
            return Mathf.Atan2(cam.x, cam.z) * Mathf.Rad2Deg;
        }

        // The hammer turns pieces to world yaw = m_placeRotationDegrees * n (22.5 in vanilla).
        static readonly System.Reflection.FieldInfo placeStep = AccessTools.Field(typeof(Player), "m_placeRotationDegrees");
        static float PlaceStep(Player p)
        {
            float s = placeStep != null ? (float)placeStep.GetValue(p) : 22.5f;
            return s > 1f && s <= 90f && Mathf.Abs(360f / s - Mathf.Round(360f / s)) < 0.01f ? s : 22.5f;
        }

        static readonly System.Reflection.FieldInfo pieceCreator = AccessTools.Field(typeof(Piece), "m_creator");

        static void Spawn(GameObject prefab, Vector3 pos, Quaternion rot, long creator, string tag)
        {
            var go = Instantiate(prefab, pos, rot);
            var piece = go.GetComponent<Piece>();
            var zdo = go.GetComponent<ZNetView>()?.GetZDO();
            if (zdo == null) return;
            zdo.Set(tag, 2);
            zdo.Set(ZDOVars.s_creator, creator);
            if (piece && pieceCreator != null) pieceCreator.SetValue(piece, creator);
        }

        // ---------- geometry ----------

        // The dome is a regular polygon with one side per hammer rotation step (16 sides at 22.5
        // degrees), so every wall, gate, roof piece and sconce sits at an angle the hammer can also
        // use, and the sides are a whole number of wall panels long so the snap points line up.
        class Plan
        {
            public float OuterR;
            int sides, perSide;
            float step, tanHalf, apothem, wallTop, eaveA, eaveY;
            GameObject wall, roof, pole, gate, half, sconce;
            Vector3 sconceMount; float sconceOutYaw, wallOuter;
            Shape ws, ps, gs, hs; RoofShape rs;
            readonly List<float> poleRings = new List<float>();

            public static Plan Make(int size, float step, out string err)
            {
                err = null;
                var zs = ZNetScene.instance;
                if (!zs) { err = "Not in a world."; return null; }
                var p = new Plan { wall = zs.GetPrefab(Wall), roof = zs.GetPrefab(Roof), pole = zs.GetPrefab(Pole), gate = zs.GetPrefab(Gate), half = zs.GetPrefab(HalfWall), sconce = zs.GetPrefab(Sconce) };
                if (!p.wall || !p.roof || !p.pole || !p.gate || !p.half || !p.sconce) { err = $"Missing piece prefab ({Wall} / {Roof} / {Pole} / {Gate} / {HalfWall} / {Sconce})."; return null; }
                p.ws = Shape.Of(p.wall); p.ps = Shape.Of(p.pole); p.gs = Shape.Of(p.gate); p.hs = Shape.Of(p.half); p.rs = RoofShape.Of(p.roof);
                if (p.ws == null || p.ps == null || p.gs == null || p.hs == null || p.rs == null) { err = "Could not read the pieces' snap points; see BepInEx\\LogOutput.log."; return null; }
                p.step = step;
                p.sides = Mathf.RoundToInt(360f / step);
                p.tanHalf = Mathf.Tan(step / 2 * Mathf.Deg2Rad);
                // whole panels per side, sized so the wall stays close to where fort <size> puts it
                p.perSide = Mathf.Max(1, Mathf.RoundToInt(2 * (size / 2f + 0.5f) * p.tanHalf / p.ws.Width));
                p.apothem = p.perSide * p.ws.Width / (2 * p.tanHalf);
                p.wallTop = WallRows * p.ws.Height;
                p.wallOuter = OuterOffset(p.wall, p.ws);
                (p.sconceMount, p.sconceOutYaw) = MountOf(p.sconce);
                // roof rows are a whole roof piece apart and the top row's upper edge meets at the centre
                p.eaveA = p.rs.Run * Mathf.Ceil((p.apothem + 0.3f) / p.rs.Run);
                p.eaveY = p.wallTop - (p.eaveA - p.apothem) * p.rs.Slope;
                p.OuterR = p.eaveA / Mathf.Cos(step / 2 * Mathf.Deg2Rad) + 0.5f;
                for (float r = p.apothem - PoleRingGap; r > 3f; r -= PoleRingGap) p.poleRings.Add(r);
                p.poleRings.Add(0);  // a centre post under the peak
                if (Mathf.Abs(p.gs.Width - p.ws.Width) > 0.1f) Debug.LogWarning($"[SchuahBuild] {Gate} is {p.gs.Width} m wide, wall panels {p.ws.Width} m");
                return p;
            }

            public int SideFacing(float bearing) => ((Mathf.RoundToInt(bearing / step) % sides) + sides) % sides;

            float RoofY(float a) => eaveY + (eaveA - a) * rs.Slope;
            float Bearing(int side) => side * step;
            Vector3 Normal(int side) => Dir(Bearing(side));
            Vector3 Tangent(int side) => Quaternion.Euler(0, Bearing(side), 0) * Vector3.right;
            float SlotOffset(int j) => (j - (perSide - 1) / 2f) * ws.Width;
            float SideLength => perSide * ws.Width;

            // the two gates take the middle slots of the door side (one gate if a side is one panel)
            int GateFirst => perSide >= 2 ? (perSide - 2) / 2 : 0;
            int GateCount => perSide >= 2 ? 2 : 1;
            bool IsGateSlot(int side, int j, int doorSide) => side == doorSide && j >= GateFirst && j < GateFirst + GateCount;

            public string Describe() =>
                $"{sides} sides of {perSide} {Wall} ({ws.Width:0.#} m) at {step:0.##} deg steps, inside {2 * apothem - 2 * wallOuter:0.0} m across, {WallRows} rows high, " +
                $"roof pitch {Mathf.Atan(rs.Slope) * Mathf.Rad2Deg:0.#} deg, peak {RoofY(0):0.0} m, {GateCount} {Gate} ({gs.Width:0.#}x{gs.Height:0.#} m) with {HalfWall} above, " +
                $"{poleRings.Count - 1} ring(s) of support poles + centre post, {Sconces(0).Count()} {Sconce} outside";

            public IEnumerable<Vector2> PreviewMarks(int doorSide)  // (east, north) from the centre
            {
                float cornerR = apothem / Mathf.Cos(step / 2 * Mathf.Deg2Rad);
                for (int k = 0; k < sides; k++) { var v = Dir(Bearing(k) + step / 2) * cornerR; yield return new Vector2(v.x, v.z); }
                foreach (float off in new[] { SlotOffset(GateFirst) - ws.Width / 2, SlotOffset(GateFirst + GateCount - 1) + ws.Width / 2 })
                {
                    var v = Normal(doorSide) * apothem + Tangent(doorSide) * off;
                    yield return new Vector2(v.x, v.z);
                }
            }

            // (side, offset along the side) of each sconce: mid-side, and either side of the gates
            IEnumerable<(int, float)> Sconces(int doorSide)
            {
                float halfLen = SideLength / 2 - 0.4f;
                for (int k = 0; k < sides; k++)
                {
                    if (k != doorSide) { yield return (k, perSide % 2 == 1 ? 0 : ws.Width / 2); continue; }
                    float lo = SlotOffset(GateFirst) - ws.Width / 2 - 0.5f, hi = SlotOffset(GateFirst + GateCount - 1) + ws.Width / 2 + 0.5f;
                    yield return lo >= -halfLen ? (k, lo) : ((k + sides - 1) % sides, halfLen);   // round the corner if no room
                    yield return hi <= halfLen ? (k, hi) : ((k + 1) % sides, -halfLen);
                }
            }

            static (GameObject, Vector3, Quaternion) At(GameObject prefab, Shape sh, Vector3 c, Vector3 n, Vector3 t, float apo, float off, float bottom, float yaw)
            {
                var rot = Quaternion.Euler(0, yaw + sh.YawFix, 0);
                return (prefab, c + n * apo + t * off + Vector3.up * (bottom - sh.MinY) - rot * sh.CentreXZ, rot);
            }

            public IEnumerable<(GameObject, Vector3, Quaternion)> Pieces(Vector3 c, int doorSide)
            {
                float gateTop = gs.Height;
                for (int k = 0; k < sides; k++)
                {
                    var n = Normal(k); var t = Tangent(k); float yaw = Bearing(k);
                    for (int j = 0; j < perSide; j++)
                    {
                        float off = SlotOffset(j);
                        bool gateSlot = IsGateSlot(k, j, doorSide);
                        // walls: skip the rows the gate stands in
                        for (int row = 0; row < WallRows; row++)
                            if (!gateSlot || row * ws.Height >= gateTop - 0.05f)
                                yield return At(wall, ws, c, n, t, apothem, off, row * ws.Height, yaw);
                        if (!gateSlot) continue;
                        // gate: the first of a pair is turned round so both hinge on the outside
                        bool flip = GateCount == 2 && j == GateFirst;
                        yield return At(gate, gs, c, n, t, apothem, off, 0, yaw + (flip ? 180f : 0f));
                        // half walls from the top of the gate up to the next whole wall row (or the wall top)
                        float fillTop = Mathf.Min(wallTop, Mathf.Ceil((gateTop - 0.05f) / ws.Height) * ws.Height);
                        for (float y = gateTop; fillTop - y > 0.05f; y += hs.Height)
                            yield return At(half, hs, c, n, t, apothem, off, Mathf.Min(y, fillTop - hs.Height), yaw);
                    }
                }

                // sconces on the outer face, 1.8 m up, back plate on the wall
                foreach (var (k, off) in Sconces(doorSide))
                {
                    var rot = Quaternion.Euler(0, Bearing(k) - sconceOutYaw, 0);
                    var target = c + Normal(k) * (apothem + wallOuter) + Tangent(k) * off + Vector3.up * SconceHeight;
                    yield return (sconce, target - rot * sconceMount, rot);
                }

                // support poles: one per side on each ring, plus the centre post, topped just under the thatch
                foreach (float r in poleRings)
                {
                    float top = RoofY(r) - 0.15f;
                    for (int k = 0; k < (r < 0.1f ? 1 : sides); k++)
                    {
                        var basePos = c + Normal(k) * r;
                        int count = Mathf.Max(1, Mathf.FloorToInt(top / ps.Height));
                        for (int j = 0; j < count; j++)
                            yield return (pole, basePos + Vector3.up * (j * ps.Height - ps.MinY) - ps.CentreXZ, Quaternion.identity);
                        if (top - count * ps.Height > 0.05f)  // last piece overlaps the one below so the column ends at the roof
                            yield return (pole, basePos + Vector3.up * (top - ps.Height - ps.MinY) - ps.CentreXZ, Quaternion.identity);
                    }
                }

                // roof: one facet per side, rows a roof piece apart from the eave to the peak; pieces in a row are
                // centred on the side and cover its width at the row's lower edge, so the hips overlap instead of gapping
                int rows = Mathf.RoundToInt(eaveA / rs.Run);
                for (int k = 0; k < sides; k++)
                {
                    var n = Normal(k); var t = Tangent(k);
                    var rot = Quaternion.Euler(0, Bearing(k) + 180f - rs.UpYaw, 0);
                    for (int i = 0; i < rows; i++)
                    {
                        float a = eaveA - i * rs.Run;
                        int m = Mathf.Max(1, Mathf.CeilToInt(2 * a * tanHalf / rs.Width - 0.05f));
                        for (int j = 0; j < m; j++)
                        {
                            var target = c + n * a + t * ((j - (m - 1) / 2f) * rs.Width) + Vector3.up * RoofY(a);
                            yield return (roof, target - rot * rs.LowMid, rot);
                        }
                    }
                }
            }
        }

        // Local bounds of a prefab's meshes (the prefab isn't placed, so use its mesh data).
        static Bounds? MeshBounds(GameObject prefab)
        {
            Bounds? b = null;
            foreach (var mf in prefab.GetComponentsInChildren<MeshFilter>(true))
            {
                if (!mf.sharedMesh) continue;
                var mb = mf.sharedMesh.bounds;
                for (int i = 0; i < 8; i++)
                {
                    var corner = mb.center + Vector3.Scale(mb.extents, new Vector3((i & 1) == 0 ? -1 : 1, (i & 2) == 0 ? -1 : 1, (i & 4) == 0 ? -1 : 1));
                    var v = prefab.transform.InverseTransformPoint(mf.transform.TransformPoint(corner));
                    if (b == null) b = new Bounds(v, Vector3.zero); else { var bb = b.Value; bb.Encapsulate(v); b = bb; }
                }
            }
            return b;
        }

        // How far the wall's outer face sits beyond its centre line (the side that ends up facing out).
        static float OuterOffset(GameObject wall, Shape ws)
        {
            var b = MeshBounds(wall);
            float off = 0.15f;
            if (b != null) off = ws.YawFix == 0 ? b.Value.max.z - ws.CentreXZ.z : ws.CentreXZ.x - b.Value.min.x;
            off = Mathf.Clamp(off, 0.05f, 0.5f);
            Debug.Log($"[SchuahBuild] {wall.name}: outer face {off} m from centre (mesh bounds {b})");
            return off;
        }

        // A wall-mounted piece: its snap point is the back plate; the mesh sticks out the other way.
        static (Vector3 mount, float outYaw) MountOf(GameObject prefab)
        {
            var pts = Snaps(prefab);
            var b = MeshBounds(prefab);
            // No snap points (piece_walltorch has none): its back plate is on the -X side and the torch
            // sticks out along +X (seen in game 2026-12-08: assuming -Z left the plate sideways).
            var mount = pts.Count > 0 ? Avg(pts) : (b != null ? new Vector3(b.Value.min.x, b.Value.center.y, b.Value.center.z) : Vector3.zero);
            var outDir = pts.Count > 0 && b != null ? b.Value.center - mount : Vector3.right;
            outDir.y = 0;
            if (outDir.sqrMagnitude < 0.0025f) outDir = Vector3.right;
            float yaw = Mathf.Atan2(outDir.x, outDir.z) * Mathf.Rad2Deg;
            Debug.Log($"[SchuahBuild] {prefab.name}: mount {mount}, faces yaw {yaw}, snaps {string.Join(" ", pts)}, mesh bounds {b}");
            return (mount, yaw);
        }

        // A wall or pole: its snap points give width (x or z) and height (y).
        class Shape
        {
            public float Width, Height, MinY, YawFix;
            public Vector3 CentreXZ;

            public static Shape Of(GameObject prefab)
            {
                var pts = Snaps(prefab);
                if (pts.Count < 2) { Debug.LogError($"[SchuahBuild] {prefab.name}: {pts.Count} snap points"); return null; }
                float minX = pts.Min(v => v.x), maxX = pts.Max(v => v.x), minZ = pts.Min(v => v.z), maxZ = pts.Max(v => v.z);
                var s = new Shape { MinY = pts.Min(v => v.y), Height = pts.Max(v => v.y) - pts.Min(v => v.y) };
                bool alongX = maxX - minX >= maxZ - minZ;
                s.Width = alongX ? maxX - minX : maxZ - minZ;
                s.YawFix = alongX ? 0 : 90;  // turn so the wide side runs along the circle
                s.CentreXZ = new Vector3((minX + maxX) / 2, 0, (minZ + maxZ) / 2);
                Debug.Log($"[SchuahBuild] {prefab.name}: width {s.Width}, height {s.Height}, minY {s.MinY}, alongX {alongX}, snaps {string.Join(" ", pts)}");
                return s;
            }
        }

        // A sloped roof piece: the low edge and high edge of its snap points give run, rise and direction.
        class RoofShape
        {
            public float Run, Slope, Width, UpYaw;
            public Vector3 LowMid;

            public static RoofShape Of(GameObject prefab)
            {
                var pts = Snaps(prefab);
                Debug.Log($"[SchuahBuild] {prefab.name} snaps: {string.Join(" ", pts)}");
                if (pts.Count < 2) return null;
                float minY = pts.Min(v => v.y), maxY = pts.Max(v => v.y);
                if (maxY - minY < 0.1f) { Debug.LogError($"[SchuahBuild] {prefab.name}: snap points are flat"); return null; }
                var low = pts.Where(v => v.y < minY + 0.1f).ToList();
                var high = pts.Where(v => v.y > maxY - 0.1f).ToList();
                var lowMid = Avg(low); var highMid = Avg(high);
                var d = highMid - lowMid; var dh = new Vector3(d.x, 0, d.z);
                if (dh.magnitude < 0.1f) { Debug.LogError($"[SchuahBuild] {prefab.name}: no horizontal run"); return null; }
                var across = Vector3.Cross(Vector3.up, dh.normalized);
                float w = pts.Max(v => Vector3.Dot(v, across)) - pts.Min(v => Vector3.Dot(v, across));
                var s = new RoofShape { Run = dh.magnitude, Slope = d.y / dh.magnitude, Width = w > 0.5f ? w : 2f, LowMid = lowMid, UpYaw = Mathf.Atan2(dh.x, dh.z) * Mathf.Rad2Deg };
                Debug.Log($"[SchuahBuild] {prefab.name}: run {s.Run}, rise {d.y}, pitch {Mathf.Atan(s.Slope) * Mathf.Rad2Deg}, width {s.Width}, upYaw {s.UpYaw}");
                return s;
            }
        }

        static List<Vector3> Snaps(GameObject prefab) =>
            prefab.GetComponentsInChildren<Transform>(true).Where(t => t.CompareTag("snappoint"))
                .Select(t => prefab.transform.InverseTransformPoint(t.position)).ToList();

        static Vector3 Avg(List<Vector3> v) => v.Aggregate(Vector3.zero, (s, x) => s + x) / v.Count;
        static Vector3 Dir(float bearing) => new Vector3(Mathf.Sin(bearing * Mathf.Deg2Rad), 0, Mathf.Cos(bearing * Mathf.Deg2Rad));
        static Vector2 Polar(float r, float bearing) => new Vector2(Mathf.Sin(bearing * Mathf.Deg2Rad), Mathf.Cos(bearing * Mathf.Deg2Rad)) * r; // (east, north)

        // ---------- helpers ----------

        static void Run(Terminal t, string cmds) => t.TryRunCommand(cmds);
        static bool F(string s, out float v) => float.TryParse(s.TrimEnd(','), NumberStyles.Float, Inv, out v);
        static string Fmt(Vector3 v) => $"{v.x.ToString("0.0", Inv)} {v.y.ToString("0.0", Inv)} {v.z.ToString("0.0", Inv)}";

        static void Save()
        {
            var lines = new List<string>();
            for (int i = 0; i < 3; i++) if (saved[i] != null) lines.Add($"pos{i + 1} {Fmt(saved[i].Value)}");
            if (lastMid != null) lines.Add($"mid {Fmt(lastMid.Value)}");
            try { File.WriteAllLines(SavePath, lines); } catch (Exception e) { Debug.LogWarning("[SchuahBuild] " + e.Message); }
        }

        static void Load()
        {
            try
            {
                if (!File.Exists(SavePath)) return;
                foreach (var line in File.ReadAllLines(SavePath))
                {
                    var p = line.Split(' ');
                    if (p.Length != 4 || !F(p[1], out float x) || !F(p[2], out float y) || !F(p[3], out float z)) continue;
                    var v = new Vector3(x, y, z);
                    if (p[0] == "mid") lastMid = v;
                    else if (p[0].StartsWith("pos") && int.TryParse(p[0].Substring(3), out int i) && i >= 1 && i <= 3) saved[i - 1] = v;
                }
            }
            catch (Exception e) { Debug.LogWarning("[SchuahBuild] " + e.Message); }
        }
    }
}
