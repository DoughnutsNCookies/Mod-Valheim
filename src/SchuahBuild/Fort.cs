// fort / unfort / getpos, ported from the earlier Server devcommands aliases (make_fort.py) with the
// same geometry: wall line at size/2 + 0.5 m, pieces every 1.7 m along it, each piece turned along
// the circle (yaw = bearing), each set on the ground under it. Stake walls get double wood gates at
// N/E/S/W; roundpole fence and stone wall are a closed ring. A wood torch marks the centre.
using System;
using System.Collections;
using System.Collections.Generic;
using System.Linq;
using UnityEngine;

namespace SchuahBuild
{
    public partial class Plugin
    {
        const string FortTag = "schuah_fort";  // 2 = latest fort, 1 = older ones
        const string Gate = "wood_gate", FortCentre = "piece_groundtorch_wood";
        const float FortStep = 1.7f, GateW = 2f, FortWallW = 2f;
        // forts built by the old aliases were marked with these creator ids instead
        const long LegacyLast = 7771, LegacyOld = 7770;
        static readonly Dictionary<string, (string prefab, bool gates)> FortTypes = new Dictionary<string, (string, bool)>
        {
            ["stake"] = ("stake_wall", true),
            ["pole"] = ("wood_fence", false),
            ["stone"] = ("stone_wall_2x1", false),
        };
        static string FortPieceIds => string.Join(",", FortTypes.Values.Select(v => v.prefab).Concat(new[] { Gate, FortCentre }).OrderBy(x => x));

        static void Fort(Terminal.ConsoleEventArgs a)
        {
            var p = Player.m_localPlayer;
            if (!p) return;
            int size = DefaultSize; string kind = "stake"; bool build = false; float? level = null;
            for (int i = 1; i < a.Length; i++)
            {
                string s = a[i].ToLowerInvariant();
                if (s == "true") build = true;
                else if (FortTypes.ContainsKey(s)) kind = s;
                else if (F(s, out float v)) { if (build) level = v; else size = Mathf.RoundToInt(v); }
                else { a.Context.AddString($"Unknown option '{a[i]}'. Usage: fort [size] [stake|pole|stone] [true] [y]"); return; }
            }
            if (size < 10 || size > 200) { a.Context.AddString("Size must be 10 to 200 (inside diameter in metres)."); return; }

            float wallR = size / 2f + 0.5f;
            int clearR = Mathf.CeilToInt(wallR + 10), levelR = Mathf.CeilToInt(wallR + 15);
            if (!build)
            {
                var marks = new List<Vector2>();  // (east, north)
                for (int i = 0; i < 24; i++) marks.Add(Polar(clearR, i * 15));
                foreach (int b in new[] { 0, 90, 180, 270 }) marks.Add(Polar(wallR, b));
                marks.Add(Vector2.zero);
                Run(a.Context, string.Join(";", marks.Select(m => $"spawn_object {Marker} pos={m.y.ToString("0.0", Inv)},{m.x.ToString("0.0", Inv)} refRot=0,0,0 persist=false")));
                a.Context.AddString($"fort {size} {kind}: wall {wallR:0.0} m from you, cleared to {clearR} m (outer torches), flattened to {levelR} m.");
                a.Context.AddString($"Build: fort {size} {kind} true   (or fort {size} {kind} true <height>)");
                return;
            }
            var zs = ZNetScene.instance;
            var (prefabName, gates) = FortTypes[kind];
            GameObject wall = zs ? zs.GetPrefab(prefabName) : null, gate = zs ? zs.GetPrefab(Gate) : null, centre = zs ? zs.GetPrefab(FortCentre) : null;
            if (!wall || !gate || !centre) { a.Context.AddString($"Missing piece prefab ({prefabName} / {Gate} / {FortCentre})."); return; }
            inst.StartCoroutine(BuildFort(a.Context, p.transform.position, size, kind, wallR, clearR, levelR, level,
                FortRing(wall, gate, gates, wallR).Append((centre, 0f, 0f, 0f)).ToList()));
        }

        // (prefab, east, north, yaw) relative to the centre
        static IEnumerable<(GameObject, float, float, float)> FortRing(GameObject wall, GameObject gate, bool gates, float r)
        {
            (float, float) At(float bearing, float off = 0)
            {
                float p = bearing * Mathf.Deg2Rad;
                return (r * Mathf.Sin(p) + off * Mathf.Cos(p), r * Mathf.Cos(p) - off * Mathf.Sin(p));
            }
            var arcs = new List<(float start, float end, bool inclusive)>();
            if (gates)
            {
                foreach (int g in new[] { 0, 90, 180, 270 })
                {
                    // wood_gate hinges on its +X side, so the -X gate of each pair is turned round
                    var (e1, n1) = At(g, -GateW / 2); yield return (gate, e1, n1, g + 180);
                    var (e2, n2) = At(g, GateW / 2); yield return (gate, e2, n2, g);
                }
                float edge = Mathf.Rad2Deg * (GateW + FortWallW / 2) / r;
                foreach (int g in new[] { 0, 90, 180, 270 }) arcs.Add((g + edge, g + 90 - edge, true));
            }
            else arcs.Add((0, 360, false));
            foreach (var (start, end, inclusive) in arcs)
            {
                int n = Mathf.CeilToInt((end - start) * Mathf.Deg2Rad * r / FortStep) + (inclusive ? 1 : 0);
                for (int i = 0; i < n; i++)
                {
                    float b = start + (end - start) * i / (inclusive ? n - 1 : n);
                    var (e, no) = At(b);
                    yield return (wall, e, no, b);
                }
            }
        }

        static IEnumerator BuildFort(Terminal t, Vector3 c, int size, string kind, float wallR, int clearR, int levelR, float? level,
            List<(GameObject prefab, float east, float north, float yaw)> pieces)
        {
            string smooth = (10f / levelR).ToString("0.000", Inv);
            string lv = level.HasValue ? "level=" + level.Value.ToString("0.##", Inv) : "level";
            Run(t, string.Join(";",
                $"object remove circle={clearR + 4} id={Marker}",
                $"object remove circle={clearR} type={Natural}",
                $"terrain {lv} circle={levelR} smooth={smooth} paint=grass",
                $"data set=int,{FortTag},1 circle={Reach} filter=int,{FortTag},2",
                $"object circle={Reach} id={FortPieceIds} filter=long,creator,{LegacyLast} creator={LegacyOld}"));
            yield return new WaitForSeconds(1.5f);

            float fallback = level ?? c.y;
            long creator = Game.instance.GetPlayerProfile().GetPlayerID();
            int count = 0;
            foreach (var (prefab, east, north, yaw) in pieces)
            {
                var pos = new Vector3(c.x + east, fallback, c.z + north);
                if (ZoneSystem.instance && ZoneSystem.instance.GetGroundHeight(pos, out float g)) pos.y = g;
                Spawn(prefab, pos, Quaternion.Euler(0, yaw, 0), creator, FortTag);
                if (++count % 40 == 0) yield return null;
            }
            t.AddString($"Fort built: fort {size} {kind}, {count} pieces. Remove it with: unfort");
        }

        static void Unfort(Terminal.ConsoleEventArgs a) =>
            Run(a.Context, $"object remove circle={Reach} filter=int,{FortTag},2;object remove circle={Reach} id={FortPieceIds} filter=long,creator,{LegacyLast}");

        static void GetPos(Terminal.ConsoleEventArgs a)
        {
            var p = Player.m_localPlayer;
            if (p) a.Context.AddString($"You are at {Fmt(p.transform.position)}   (tp uses this order: x y z, y = height)");
        }
    }
}
