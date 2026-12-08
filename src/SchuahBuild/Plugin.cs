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
// size = inside diameter like fort (default 30, so the wall sits where fort 30's wall does).
// The dome: a ring of wood walls two panels high, a double wood door in the bottom row where
// you look, a thatch roof cone at the roof piece's own pitch (wood_roof, ~26 degrees), closed at the top, and rings of wood poles under the roof so the thatch stays supported,
// and wall sconces round the outside.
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
    public partial class Plugin : BaseUnityPlugin
    {
        const string Wall = "woodwall", Roof = "wood_roof", Pole = "wood_pole2", Door = "wood_door", Sconce = "piece_walltorch", Marker = "piece_groundtorch_green";
        const string Tag = "schuah_dome";  // custom value on every dome piece: 2 = latest dome, 1 = older ones
        const string Natural = "TreeBase,TreeLog,MineRock,MineRock5,Destructible,Pickable,StaticPhysics";
        const int WallRows = 2, DefaultSize = 30, Reach = 400;
        const float SconceHeight = 1.8f, SconceSpacing = 6f, Overhang = 0.8f, PoleRingGap = 7f, PoleSpacing = 4f;

        static Plugin inst;
        static readonly Vector3?[] saved = new Vector3?[3];
        static Vector3? lastMid;
        static bool registered;
        static readonly CultureInfo Inv = CultureInfo.InvariantCulture;
        static string SavePath => Path.Combine(Paths.ConfigPath, "schuah_build_positions.txt");

        void Awake()
        {
            inst = this;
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

            var plan = Plan.Make(size, out string err);
            if (plan == null) { a.Context.AddString(err); return; }
            Vector3 c = p.transform.position;
            float door = LookBearing(p);

            if (!build)
            {
                // green torches: the wall line every 30 degrees, both sides of the doorway, the centre
                var marks = new List<Vector2>();
                for (int b = 0; b < 360; b += 30) marks.Add(Polar(plan.WallR, b));
                float half = Mathf.Rad2Deg * plan.DoorHalfWidth / plan.WallR;
                marks.Add(Polar(plan.WallR, door - half)); marks.Add(Polar(plan.WallR, door + half));
                marks.Add(Vector2.zero);
                var cmd = string.Join(";", marks.Select(m => $"spawn_object {Marker} pos={m.y.ToString("0.00", Inv)},{m.x.ToString("0.00", Inv)} refRot=0,0,0 persist=false"));
                Run(a.Context, cmd);
                a.Context.AddString($"dome {size}: wall at {plan.WallR:0.0} m from you, {plan.Describe()}.");
                a.Context.AddString($"The double door goes where you are looking when you build (the two torches mark its edges). Build: dome {size} true   (or dome {size} true <height> to flatten to a height)");
                return;
            }
            inst.StartCoroutine(Build(a.Context, plan, c, door, level));
        }

        static IEnumerator Build(Terminal t, Plan plan, Vector3 c, float doorBearing, float? level)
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
            foreach (var (prefab, pos, rot) in plan.Pieces(centre, doorBearing))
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

        class Plan
        {
            public float WallR, OuterR;
            GameObject wall, roof, pole, door, sconce;
            Vector3 sconceMount; float sconceOutYaw, wallOuter;
            Shape ws, ps, ds; RoofShape rs;
            float eaveR, eaveY;
            public float DoorHalfWidth => ds.Width;  // two doors side by side
            List<float> poleRings = new List<float>();

            public static Plan Make(int size, out string err)
            {
                err = null;
                var zs = ZNetScene.instance;
                if (!zs) { err = "Not in a world."; return null; }
                var p = new Plan { wall = zs.GetPrefab(Wall), roof = zs.GetPrefab(Roof), pole = zs.GetPrefab(Pole), door = zs.GetPrefab(Door), sconce = zs.GetPrefab(Sconce) };
                if (!p.sconce) { err = $"Missing piece prefab {Sconce}."; return null; }
                if (!p.wall || !p.roof || !p.pole || !p.door) { err = $"Missing piece prefab ({Wall} / {Roof} / {Pole} / {Door})."; return null; }
                p.ws = Shape.Of(p.wall); p.ps = Shape.Of(p.pole); p.ds = Shape.Of(p.door); p.rs = RoofShape.Of(p.roof);
                if (p.ws == null || p.ps == null || p.ds == null || p.rs == null) { err = "Could not read the pieces' snap points; see BepInEx\\LogOutput.log."; return null; }
                p.WallR = size / 2f + 0.5f;
                p.wallOuter = OuterOffset(p.wall, p.ws);
                (p.sconceMount, p.sconceOutYaw) = MountOf(p.sconce);
                p.eaveR = p.WallR + Overhang;
                p.eaveY = WallRows * p.ws.Height - Overhang * p.rs.Slope;  // height above ground of the roof's lower edge
                p.OuterR = p.eaveR + 0.5f;
                for (float r = p.WallR - PoleRingGap; r > 3f; r -= PoleRingGap) p.poleRings.Add(r);
                p.poleRings.Add(0);  // a centre post under the peak
                return p;
            }

            public string Describe() =>
                $"{WallRows} rows of {Wall} ({ws.Width:0.0}x{ws.Height:0.0} m), roof pitch {Mathf.Atan(rs.Slope) * Mathf.Rad2Deg:0.#} deg, " +
                $"peak {RoofY(0):0.0} m, closed top, double {Door} ({ds.Width:0.0}x{ds.Height:0.0} m each), {poleRings.Count - 1} ring(s) of support poles + centre post, {SconceBearings(0).Count()} {Sconce} on the outside";

            IEnumerable<float> SconceBearings(float doorBearing)
            {
                // from just outside one door edge, round the back, to just outside the other door edge
                float edge = Mathf.Rad2Deg * (DoorHalfWidth + 0.7f) / WallR, span = 360f - 2 * edge;
                int n = Mathf.Max(2, Mathf.RoundToInt(span * Mathf.Deg2Rad * WallR / SconceSpacing) + 1);
                for (int i = 0; i < n; i++) yield return doorBearing + edge + span * i / (n - 1);
            }

            float RoofY(float r) => eaveY + (eaveR - r) * rs.Slope;

            public IEnumerable<(GameObject, Vector3, Quaternion)> Pieces(Vector3 c, float doorBearing)
            {
                // walls: local width axis along the circle, local forward pointing out from the centre
                // bottom row: from one side of the double door round to the other; upper rows: a full ring
                float edge = Mathf.Rad2Deg * (DoorHalfWidth + ws.Width / 2) / WallR;
                for (int row = 0; row < WallRows; row++)
                {
                    float start = row == 0 ? doorBearing + edge : doorBearing, span = row == 0 ? 360f - 2 * edge : 360f;
                    int n = Mathf.CeilToInt(span * Mathf.Deg2Rad * WallR / (ws.Width * 0.92f));
                    if (row == 0) n += 1;  // inclusive: a panel right against each door
                    for (int i = 0; i < n; i++)
                    {
                        float b = start + span * i / (row == 0 ? n - 1 : n);
                        var rot = Quaternion.Euler(0, b + ws.YawFix, 0);
                        var target = c + Dir(b) * WallR + Vector3.up * (row * ws.Height - ws.MinY);
                        yield return (wall, target - rot * ws.CentreXZ, rot);
                    }
                }

                // double door centred on the way you looked; the left one is turned round so both hinge on the outside
                var tangent = Quaternion.Euler(0, doorBearing, 0) * Vector3.right;
                for (int side = -1; side <= 1; side += 2)
                {
                    var rot = Quaternion.Euler(0, doorBearing + ds.YawFix + (side < 0 ? 180f : 0f), 0);
                    var target = c + Dir(doorBearing) * WallR + tangent * (side * ds.Width / 2) + Vector3.up * -ds.MinY;
                    yield return (door, target - rot * ds.CentreXZ, rot);
                }

                // sconces on the outer face of the bottom row, one each side of the door, the rest spread round
                foreach (float b in SconceBearings(doorBearing))
                {
                    var rot = Quaternion.Euler(0, b - sconceOutYaw, 0);
                    var target = c + Dir(b) * (WallR + wallOuter) + Vector3.up * SconceHeight;
                    yield return (sconce, target - rot * sconceMount, rot);
                }

                // support poles: a column under the roof on each ring, its top just under the thatch
                foreach (float r in poleRings)
                {
                    int m = r < 0.1f ? 1 : Mathf.Max(4, Mathf.CeilToInt(2 * Mathf.PI * r / PoleSpacing));
                    float top = RoofY(r) - 0.15f;
                    for (int i = 0; i < m; i++)
                    {
                        float b = doorBearing + 180f / m + 360f * i / m;
                        var basePos = c + Dir(b) * r;
                        int k = Mathf.Max(1, Mathf.FloorToInt(top / ps.Height));
                        for (int j = 0; j < k; j++)
                            yield return (pole, basePos + Vector3.up * (j * ps.Height - ps.MinY) - ps.CentreXZ, Quaternion.identity);
                        if (top - k * ps.Height > 0.05f)  // last piece overlaps the one below so the column ends at the roof
                            yield return (pole, basePos + Vector3.up * (top - ps.Height - ps.MinY) - ps.CentreXZ, Quaternion.identity);
                    }
                }

                // roof: rings of roof pieces from the eave inwards, each piece's up-slope pointing at the centre;
                // the last ring's upper edges meet at the centre, so the top is closed
                int rings = Mathf.Max(1, Mathf.CeilToInt((eaveR - rs.Run) / (rs.Run * 0.9f)));
                float step = (eaveR - rs.Run) / rings;
                for (int k = 0; k <= rings; k++)
                {
                    float r = eaveR - k * step;
                    int m = Mathf.Max(4, Mathf.CeilToInt(2 * Mathf.PI * r / (rs.Width * 0.95f)));
                    float y = RoofY(r);
                    float offset = (k % 2) * 180f / m;  // stagger the joints
                    for (int i = 0; i < m; i++)
                    {
                        float b = doorBearing + offset + 360f * i / m;
                        var rot = Quaternion.Euler(0, b + 180f - rs.UpYaw, 0);
                        var target = c + Dir(b) * r + Vector3.up * y;
                        yield return (roof, target - rot * rs.LowMid, rot);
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
