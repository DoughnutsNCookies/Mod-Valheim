// canal [length] [width]   preview a straight canal starting at your feet and running the way you look
//                          (green torches on both banks); default 100 m long, 8 m wide
// canal dig [y]            dig the canal you last previewed: clear trees/rocks in it, then level it to
//                          height y (default 27 = 3 m under the sea at 30) with dirt and gently sloped banks
//
// The direction snaps to the hammer's rotation steps (22.5 degrees), so walls and floors you build
// along the canal line up with it. World Edit's terrain and object rectangles take half sizes and a
// compass angle (0 = north, 90 = east), the same bearing LookBearing gives. Digging more than 8 m below
// the original ground needs the terrain limit (TerrainLimit.cs) in every player's game.
using System.Collections.Generic;
using System.Linq;
using UnityEngine;

namespace SchuahBuild
{
    public partial class Plugin
    {
        static Vector3 canalStart;
        static float canalBearing, canalLength, canalWidth;
        static bool canalPlanned;

        static void Canal(Terminal.ConsoleEventArgs a)
        {
            var p = Player.m_localPlayer;
            if (!p) return;
            if (a.Length >= 2 && a[1] == "dig") { CanalDig(a); return; }
            if (a.Length >= 2 && a[1] == "stop") { CanalStop(a); return; }
            canalDigging = false;  // a new preview replaces the plan being dug

            float length = 100f, width = 8f;
            if (a.Length >= 2 && (!F(a[1], out length) || length < 2 || length > 300)) { a.Context.AddString("Usage: canal [length 2-300, default 100] [width 2-40, default 8], then: canal dig [y]"); return; }
            if (a.Length >= 3 && (!F(a[2], out width) || width < 2 || width > 40)) { a.Context.AddString("Usage: canal [length 2-300, default 100] [width 2-40, default 8], then: canal dig [y]"); return; }

            float step = PlaceStep(p);
            canalBearing = Mathf.Repeat(Mathf.Round(LookBearing(p) / step) * step, 360f);
            canalStart = p.transform.position;
            canalLength = length;
            canalWidth = width;
            canalPlanned = true;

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
            DigCanalHere(a.Context);
            a.Context.AddString($"canal dug to height {y:0.#} ({30 - y:0.#} m of water where the sea reaches), as far as the ground loaded around you. " +
                (canalDigging ? "Walk along the canal and the rest digs itself as you go (canal stop to stop). " : "") + "If you don't like it: undo");
            if (TerrainMax <= 8f) a.Context.AddString("Note: the terrain limit is 8 m ([Terrain] MaxChange), so high ground only goes 8 m down.");
        }

        // World Edit only changes ground in the zones loaded around you (the 3x3 zones of 64 m around yours), so a
        // long canal is dug in passes: one now, then again each time you've walked 40 m along it, until you reach the end.
        static bool canalDigging;
        static float canalDigY = 27f, canalNextCheck;
        static Vector3 canalLastDig;

        static Vector3 CanalFwd => new Vector3(Mathf.Sin(canalBearing * Mathf.Deg2Rad), 0, Mathf.Cos(canalBearing * Mathf.Deg2Rad));

        static void DigCanalHere(Terminal t)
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
                $"terrain level={canalDigY.ToString("0.##", Inv)} {from} rect={halfW},{halfL} {ang} smooth=0.15 paint=dirt"));
            var me = Player.m_localPlayer.transform.position;
            canalLastDig = me;
            float along = Vector3.Dot(me - canalStart, fwd);
            canalDigging = along < canalLength - 60f;  // still more canal ahead than the loaded ground reaches
        }

        static void CanalStop(Terminal.ConsoleEventArgs a)
        {
            a.Context.AddString(canalDigging ? "canal: stopped digging as you walk." : "canal: nothing is digging.");
            canalDigging = false;
        }

        // called from Update: dig the next stretch once you've walked 40 m along the canal
        static void CanalTick()
        {
            if (!canalDigging || Time.time < canalNextCheck) return;
            canalNextCheck = Time.time + 1f;
            var p = Player.m_localPlayer;
            if (!p || !Console.instance) return;
            var me = p.transform.position;
            var fwd = CanalFwd;
            float along = Vector3.Dot(me - canalStart, fwd);
            float side = Mathf.Abs(Vector3.Dot(me - canalStart, new Vector3(fwd.z, 0, -fwd.x)));
            if (along < -60f || along > canalLength + 60f || side > canalWidth / 2f + 60f) return;  // not by the canal
            if (Vector3.Distance(new Vector3(me.x, 0, me.z), new Vector3(canalLastDig.x, 0, canalLastDig.z)) < 40f) return;
            DigCanalHere(Console.instance);
            MessageHud.instance?.ShowMessage(MessageHud.MessageType.TopLeft,
                canalDigging ? $"Canal: dug up to about {Mathf.Min(canalLength, along + 64f):0} of {canalLength:0} m" : "Canal: dug to the end");
        }
    }
}
