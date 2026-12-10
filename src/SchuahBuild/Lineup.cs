// lineup [count] [spacing] [left|right] [both]
//                                        arm it, then place one piece (e.g. a wall sconce on the canal
//                                        wall) with the hammer: copies of it go every [spacing] m along
//                                        the wall to your left (or right), [count] of them (default 60, 5 m)
//                                        both: also one facing each, on the wall across (the other canal bank)
// lineup stop                            stop placing the rest
// lineup undo                            remove the last line (the piece you placed and its copies, if loaded)
//
// Each copy is fitted to the wall where it lands: a ray sideways from the line finds the wall (the canal
// bank, or a building piece), the copy keeps the same gap from it and turns with it, and if the wall isn't
// at that height it searches up to 6 m up and down. Only ground near you is loaded, so copies more than
// ~40 m away wait until you walk along the line, like canal dig. Copies are free (no materials) and are
// recorded as built by you, so auto-repair covers them.
using System.Collections.Generic;
using System.Linq;
using HarmonyLib;
using UnityEngine;

namespace SchuahBuild
{
    public partial class Plugin
    {
        const string LineupTag = "schuah_lineup";
        const float LineupReach = 40f;
        static int lineupArmCount, lineupBatch;
        static float lineupArmSpacing, lineupNext;
        static bool lineupArmLeft = true, lineupArmed, lineupArmBoth;
        static GameObject lineupPrefab;
        static Vector3 lineupOrigin, lineupNormal, lineupAlong, lineupGap;
        static Quaternion lineupRot;
        static long lineupCreator;
        static readonly List<(Vector3 at, bool across)> lineupTodo = new List<(Vector3, bool)>();
        static int lineupTotal, lineupPlaced, lineupSkipped;

        static void Lineup(Terminal.ConsoleEventArgs a)
        {
            string first = a.Length >= 2 ? a[1].ToLowerInvariant() : "";
            if (first == "stop")
            {
                a.Context.AddString(lineupArmed ? "lineup: disarmed." : lineupTodo.Count > 0 ? $"lineup: stopped, {lineupTodo.Count} copies not placed." : "lineup: nothing to stop.");
                lineupArmed = false; lineupTodo.Clear();
                return;
            }
            if (first == "undo")
            {
                if (lineupBatch == 0) { a.Context.AddString("lineup: no line to undo."); return; }
                lineupTodo.Clear();
                Run(a.Context, $"object remove circle={Reach} filter=int,{LineupTag},{lineupBatch}");
                a.Context.AddString("lineup: removed the last line where it's loaded (walk along it and run lineup undo again for the rest).");
                return;
            }
            int count = 60; float spacing = 5f; bool left = true, both = false;
            int i = 1;
            if (a.Length > i && int.TryParse(a[i], out int c)) { count = c; i++; }
            if (a.Length > i && F(a[i], out float s)) { spacing = s; i++; }
            for (; i < a.Length; i++)
            {
                var d = a[i].ToLowerInvariant();
                if (d == "right") left = false; else if (d == "both") both = true; else if (d != "left") { Usage(); return; }
            }
            if (count < 1 || count > 1000 || spacing < 0.5f || spacing > 100f) { Usage(); return; }
            lineupArmCount = count; lineupArmSpacing = spacing; lineupArmLeft = left; lineupArmBoth = both; lineupArmed = true;
            a.Context.AddString($"lineup armed: place one piece with the hammer (look at the wall), and {count} copies go every {spacing:0.#} m to your {(left ? "left" : "right")} " +
                $"({count * spacing:0} m){(both ? ", plus one facing each on the wall across" : "")}. Copies near you go in at once, the rest as you walk along. lineup stop to cancel.");

            void Usage() => a.Context.AddString("Usage: lineup [count 1-1000, default 60] [spacing 0.5-100, default 5] [left|right] [both], or lineup stop / lineup undo");
        }

        // Runs when the local player places a piece with the hammer.
        [HarmonyPatch(typeof(Piece), nameof(Piece.SetCreator))]
        static class LineupPlaced
        {
            static void Postfix(Piece __instance, long uid)
            {
                var p = Player.m_localPlayer;
                if (!lineupArmed || !p || uid != p.GetPlayerID() || !GameCamera.instance) return;
                lineupArmed = false;
                var prefab = ZNetScene.instance ? ZNetScene.instance.GetPrefab(Utils.GetPrefabName(__instance.gameObject)) : null;
                if (!prefab) { Msg("lineup: couldn't find that piece's prefab."); return; }

                var t = __instance.transform;
                var cam = GameCamera.instance.transform;
                // the wall's normal: from the camera ray that placed it, else facing back to you
                Vector3 n = -cam.forward;
                foreach (var h in Physics.RaycastAll(cam.position, (t.position - cam.position).normalized, 60f).OrderBy(h => h.distance))
                {
                    if (h.collider.isTrigger || h.collider.GetComponentInParent<Character>() || h.collider.transform.IsChildOf(t)) continue;
                    n = h.normal; break;
                }
                n.y = 0;
                if (n.sqrMagnitude < 0.01f) { Msg("lineup: that isn't on a wall, nothing copied."); return; }
                n.Normalize();
                var camRight = cam.right; camRight.y = 0; camRight.Normalize();
                var along = (lineupArmLeft ? -camRight : camRight);
                along -= n * Vector3.Dot(along, n);
                if (along.sqrMagnitude < 0.01f) along = lineupArmLeft ? Vector3.Cross(Vector3.up, n) : Vector3.Cross(n, Vector3.up);
                along.Normalize();

                if (!WallHit(t.position, n, t, out var hit0)) { Msg("lineup: couldn't find the wall behind that piece, nothing copied."); return; }

                lineupBatch = Random.Range(1, int.MaxValue);
                __instance.GetComponent<ZNetView>()?.GetZDO()?.Set(LineupTag, lineupBatch);
                lineupPrefab = prefab; lineupOrigin = t.position; lineupRot = t.rotation;
                lineupNormal = n; lineupAlong = along; lineupGap = t.position - hit0; lineupCreator = uid;
                lineupTodo.Clear();
                for (int i = 1; i <= lineupArmCount; i++) lineupTodo.Add((t.position + along * lineupArmSpacing * i, false));
                if (lineupArmBoth) for (int i = 0; i <= lineupArmCount; i++) lineupTodo.Add((t.position + along * lineupArmSpacing * i, true));
                lineupTotal = lineupTodo.Count; lineupPlaced = 0; lineupSkipped = 0;
                lineupNext = 0;
            }
        }

        // A ray towards the wall (against -n) from 3 m out; the first solid thing that isn't a creature or `skip`.
        static bool WallHit(Vector3 at, Vector3 n, Transform skip, out Vector3 point) => WallHit(at, n, skip, out point, out _);
        static bool WallHit(Vector3 at, Vector3 n, Transform skip, out Vector3 point, out Vector3 normal)
        {
            foreach (var h in Physics.RaycastAll(at + n * 3f, -n, 8f).OrderBy(h => h.distance))
            {
                if (h.collider.isTrigger || h.collider.GetComponentInParent<Character>()) continue;
                if (skip && h.collider.transform.IsChildOf(skip)) continue;
                var nv = h.collider.GetComponentInParent<ZNetView>();
                if (nv && nv.GetZDO() != null && nv.GetZDO().GetInt(LineupTag) == lineupBatch && lineupBatch != 0) continue;
                point = h.point; normal = h.normal;
                return true;
            }
            point = normal = Vector3.zero;
            return false;
        }

        // The wall across: a ray out from this wall (along n) up to 60 m, to the first solid thing facing back.
        static bool AcrossHit(Vector3 at, Vector3 n, out Vector3 point, out Vector3 normal)
        {
            foreach (var h in Physics.RaycastAll(at + n * 0.3f, n, 60f).OrderBy(h => h.distance))
            {
                if (h.collider.isTrigger || h.collider.GetComponentInParent<Character>()) continue;
                var nv = h.collider.GetComponentInParent<ZNetView>();
                if (nv && nv.GetZDO() != null && nv.GetZDO().GetInt(LineupTag) == lineupBatch && lineupBatch != 0) continue;
                point = h.point; normal = h.normal;
                return true;
            }
            point = normal = Vector3.zero;
            return false;
        }

        static void Msg(string s) => MessageHud.instance?.ShowMessage(MessageHud.MessageType.TopLeft, s);

        static void LineupTick()
        {
            if (lineupTodo.Count == 0 || Time.time < lineupNext) return;
            lineupNext = Time.time + 0.5f;
            var p = Player.m_localPlayer;
            if (!p || !ZoneSystem.instance || !lineupPrefab) return;
            int before = lineupPlaced + lineupSkipped;
            for (int i = lineupTodo.Count - 1; i >= 0; i--)
            {
                var (target, across) = lineupTodo[i];
                var flat = target - p.transform.position; flat.y = 0;
                if (flat.magnitude > LineupReach || !ZoneSystem.instance.IsZoneLoaded(target)) continue;
                lineupTodo.RemoveAt(i);
                bool done = false;
                for (int k = 0; k <= 24 && !done; k++)  // same height first, then 0.5 m steps up and down to 6 m
                {
                    float dy = (k + 1) / 2 * 0.5f * (k % 2 == 1 ? 1 : -1);
                    Vector3 hit, wn;
                    if (across) { if (!AcrossHit(target + Vector3.up * dy, lineupNormal, out hit, out wn)) continue; }
                    else if (!WallHit(target + Vector3.up * dy, lineupNormal, null, out hit, out wn)) continue;
                    wn.y = 0;
                    if (wn.sqrMagnitude < 0.01f) continue;
                    float turn = Vector3.SignedAngle(lineupNormal, wn.normalized, Vector3.up);
                    if (Mathf.Abs(Mathf.DeltaAngle(across ? 180f : 0f, turn)) > 60f) continue;  // not a wall facing the right way
                    var q = Quaternion.Euler(0, turn, 0);
                    var go = Instantiate(lineupPrefab, hit + q * lineupGap, q * lineupRot);
                    var zdo = go.GetComponent<ZNetView>()?.GetZDO();
                    if (zdo != null) { zdo.Set(LineupTag, lineupBatch); zdo.Set(ZDOVars.s_creator, lineupCreator); }
                    var piece = go.GetComponent<Piece>();
                    if (piece && pieceCreator != null) pieceCreator.SetValue(piece, lineupCreator);
                    done = true;
                }
                if (done) lineupPlaced++; else lineupSkipped++;
            }
            if (lineupPlaced + lineupSkipped != before)
                Msg($"Lineup: {lineupPlaced} of {lineupTotal} placed" + (lineupSkipped > 0 ? $", {lineupSkipped} skipped (no wall)" : "") +
                    (lineupTodo.Count > 0 ? "; walk along for the rest" : ""));
        }
    }
}
