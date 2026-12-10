// canal [length] [width]   preview a straight canal starting at your feet and running the way you look
//                          (green torches on both banks); default 100 m long (up to 300), 8 m wide
// canal dig [y]            dig the canal you last previewed: clear trees/rocks in it, then level it to
//                          height y (default 27 = 3 m under the sea at 30) with dirt and steep banks. It uses
//                          World Edit's max= (only lowers ground above y), never level= (which also raises lower
//                          ground, and stacked up into a 40 m fin on the seabed over repeated passes)
// canal stop               stop digging the rest as you walk
//
// World Edit only changes ground in the zones loaded around you (any point within 64 m of you is
// loaded), so a long canal is dug in passes. The canal is split into 10 m sections; each pass marks the
// sections it reached as done, and while any are left, walking along the canal (either way) digs the
// ones near you. The plan and the done sections are saved to BepInEx\config\schuah_canal.txt, so
// canal dig still works after a restart.
//
// The direction snaps to the hammer's rotation steps (22.5 degrees), so walls and floors you build
// along the canal line up with it. World Edit's terrain and object rectangles take half sizes and a
// compass angle (0 = north, 90 = east), the same bearing LookBearing gives. Digging more than 8 m below
// the original ground needs SchuahDeepTerrain (src/SchuahDeepTerrain) in every player's game.
using System.Collections.Generic;
using System.IO;
using System.Linq;
using BepInEx;
using UnityEngine;

namespace SchuahBuild
{
    public partial class Plugin
    {
        const float CanalSection = 10f, CanalReach = 62f;  // (loaded ground reaches at least 64 m from you)
        static Vector3 canalStart;
        static float canalBearing, canalLength, canalWidth, canalDigY = 27f, canalNextCheck, canalLastPass;
        static bool canalPlanned, canalDigging, canalLoaded;
        static bool[] canalDone = new bool[0];
        static string CanalPath => Path.Combine(Paths.ConfigPath, "schuah_canal.txt");

        static Vector3 CanalFwd => new Vector3(Mathf.Sin(canalBearing * Mathf.Deg2Rad), 0, Mathf.Cos(canalBearing * Mathf.Deg2Rad));
        static Vector3 CanalRight => new Vector3(CanalFwd.z, 0, -CanalFwd.x);
        static int CanalLeft => canalDone.Count(d => !d);

        static void Canal(Terminal.ConsoleEventArgs a)
        {
            var p = Player.m_localPlayer;
            if (!p) return;
            LoadCanal();
            if (a.Length >= 2 && a[1] == "dig") { CanalDig(a); return; }
            if (a.Length >= 2 && a[1] == "stop") { CanalStop(a); return; }

            float length = 100f, width = 8f;
            if (a.Length >= 2 && (!F(a[1], out length) || length < 2 || length > 300)) { a.Context.AddString("Usage: canal [length 2-300, default 100] [width 2-40, default 8], then: canal dig [y]"); return; }
            if (a.Length >= 3 && (!F(a[2], out width) || width < 2 || width > 40)) { a.Context.AddString("Usage: canal [length 2-300, default 100] [width 2-40, default 8], then: canal dig [y]"); return; }

            float step = PlaceStep(p);
            canalBearing = Mathf.Repeat(Mathf.Round(LookBearing(p) / step) * step, 360f);
            canalStart = p.transform.position;
            canalLength = length;
            canalWidth = width;
            canalPlanned = true;
            canalDigging = false;  // a new preview replaces the plan being dug
            canalDone = new bool[Mathf.CeilToInt(length / CanalSection)];
            SaveCanal();

            // green torches on both banks every 10 m, and at all four corners
            var fwd = new Vector2(Mathf.Sin(canalBearing * Mathf.Deg2Rad), Mathf.Cos(canalBearing * Mathf.Deg2Rad));  // (x, z)
            var right = new Vector2(fwd.y, -fwd.x);
            var marks = new List<Vector2>();
            int n = Mathf.Max(1, Mathf.CeilToInt(length / 10f));
            for (int i = 0; i <= n; i++)
            {
                float d = length * i / n;
                foreach (float s in new[] { -0.5f, 0.5f }) marks.Add(fwd * d + right * (s * width));
            }
            // relative to you in world axes (refRot=0): pos = north (z), east (x)
            Run(a.Context, string.Join(";", marks.Select(m => $"spawn_object {Marker} pos={m.y.ToString("0.00", Inv)},{m.x.ToString("0.00", Inv)} refRot=0,0,0 persist=false")));
            a.Context.AddString($"canal: {length:0} m long, {width:0} m wide, heading {canalBearing:0.#} degrees, from {canalStart.x:0} {canalStart.y:0.#} {canalStart.z:0}. " +
                "Dig it with: canal dig (to height 27; or canal dig <y>). untorch clears the torches.");
        }

        static void CanalDig(Terminal.ConsoleEventArgs a)
        {
            if (!canalPlanned) { a.Context.AddString("Preview one first: canal [length] [width] (it starts at your feet and runs the way you look)."); return; }
            float y = 27f;
            if (a.Length >= 3 && (!F(a[2], out y) || y < -50 || y > 300)) { a.Context.AddString("Usage: canal dig [y] (default 27, 3 m under sea level)"); return; }
            canalDigY = y;
            canalDone = new bool[Mathf.CeilToInt(canalLength / CanalSection)];  // (re)dig every section, e.g. at a new depth
            canalDigging = true;
            DigCanalPass(a.Context);
            a.Context.AddString($"canal: digging to height {y:0.#} ({30 - y:0.#} m of water where the sea reaches). " +
                (canalDigging ? $"Done {canalDone.Length - CanalLeft} of {canalDone.Length} sections (10 m each); walk along the canal, either way, and the rest digs itself (canal stop to stop). " : "All of it is dug. ") +
                "If you don't like a pass: undo");
            if (!BepInEx.Bootstrap.Chainloader.PluginInfos.ContainsKey("schuah.deepterrain")) a.Context.AddString("Note: SchuahDeepTerrain is not installed, so ground only goes 8 m below its natural height.");
        }

        static void CanalStop(Terminal.ConsoleEventArgs a)
        {
            a.Context.AddString(canalDigging ? $"canal: stopped, {CanalLeft} section(s) of 10 m left undug. canal dig starts again." : "canal: nothing is digging.");
            canalDigging = false;
            SaveCanal();
        }

        // One pass over the whole plan (World Edit only changes the loaded part), then mark the sections it reached.
        static void DigCanalPass(Terminal t)
        {
            var fwd = CanalFwd;
            var c = canalStart + fwd * (canalLength / 2f);
            string from = $"from={c.x.ToString("0.00", Inv)},{c.z.ToString("0.00", Inv)},{canalStart.y.ToString("0.00", Inv)}";
            string ang = $"angle={canalBearing.ToString("0.##", Inv)}";
            string halfW = (canalWidth / 2f).ToString("0.##", Inv), halfL = (canalLength / 2f).ToString("0.##", Inv);
            string clearW = (canalWidth / 2f + 1f).ToString("0.##", Inv);
            Run(t, string.Join(";",
                $"object remove {from} rect={clearW},{halfL} {ang} id={Marker}",
                $"object remove {from} rect={clearW},{halfL} {ang} type={Natural}",
                $"terrain max={canalDigY.ToString("0.##", Inv)} {from} rect={halfW},{halfL} {ang} smooth=0.15 paint=dirt"));

            var me = Player.m_localPlayer.transform.position - canalStart;
            float along = Vector3.Dot(me, fwd), side = Mathf.Abs(Vector3.Dot(me, CanalRight)) + canalWidth / 2f;
            float reach = Mathf.Sqrt(Mathf.Max(0f, CanalReach * CanalReach - side * side));
            for (int i = 0; i < canalDone.Length; i++)
                if (i * CanalSection >= along - reach && Mathf.Min((i + 1) * CanalSection, canalLength) <= along + reach) canalDone[i] = true;
            canalLastPass = Time.time;
            canalDigging = CanalLeft > 0;
            SaveCanal();
        }

        // called from Update: dig again when you're by an undug section
        static void CanalTick()
        {
            if (!canalLoaded && Player.m_localPlayer) LoadCanal();
            if (!canalDigging || Time.time < canalNextCheck) return;
            canalNextCheck = Time.time + 1f;
            var p = Player.m_localPlayer;
            if (!p || !Console.instance || Time.time - canalLastPass < 3f) return;
            var me = p.transform.position - canalStart;
            float along = Vector3.Dot(me, CanalFwd), side = Mathf.Abs(Vector3.Dot(me, CanalRight)) + canalWidth / 2f;
            if (side > CanalReach - 10f) return;  // too far to the side to reach the canal
            float reach = Mathf.Sqrt(CanalReach * CanalReach - side * side);
            bool undugNear = false;
            for (int i = 0; i < canalDone.Length && !undugNear; i++)
                if (!canalDone[i] && i * CanalSection >= along - reach && Mathf.Min((i + 1) * CanalSection, canalLength) <= along + reach) undugNear = true;
            if (!undugNear) return;
            DigCanalPass(Console.instance);
            MessageHud.instance?.ShowMessage(MessageHud.MessageType.TopLeft,
                canalDigging ? $"Canal: {canalDone.Length - CanalLeft} of {canalDone.Length} sections dug" : "Canal: all of it is dug");
        }

        static void SaveCanal()
        {
            if (!canalPlanned) return;
            File.WriteAllText(CanalPath, string.Join(" ",
                F(canalStart.x), F(canalStart.y), F(canalStart.z), F(canalBearing), F(canalLength), F(canalWidth), F(canalDigY),
                canalDigging ? "1" : "0", new string(canalDone.Select(d => d ? '1' : '0').ToArray())));
        }

        static string F(float v) => v.ToString("R", Inv);

        static void LoadCanal()
        {
            if (canalLoaded) return;
            canalLoaded = true;
            try
            {
                if (!File.Exists(CanalPath)) return;
                var s = File.ReadAllText(CanalPath).Trim().Split(' ');
                if (s.Length < 9) return;
                var v = s.Take(7).Select(x => float.Parse(x, Inv)).ToArray();
                canalStart = new Vector3(v[0], v[1], v[2]);
                canalBearing = v[3]; canalLength = v[4]; canalWidth = v[5]; canalDigY = v[6];
                canalDigging = s[7] == "1";
                canalDone = s[8].Select(ch => ch == '1').ToArray();
                if (canalDone.Length != Mathf.CeilToInt(canalLength / CanalSection)) canalDone = new bool[Mathf.CeilToInt(canalLength / CanalSection)];
                canalPlanned = true;
            }
            catch (System.Exception e) { Debug.LogWarning($"[SchuahBuild] couldn't read {CanalPath}: {e.Message}"); }
        }
    }
}
