// Auto-repair: player-built pieces within 100 m of a workbench go back to full health once they
// have gone 5 minutes without losing any (so a base heals itself after a raid).
//
// Every few seconds this looks at the pieces loaded around you, remembers each damaged piece's
// health, and when it hasn't changed for the delay calls the game's own WearNTear.Repair(). That
// sends the repair to whichever game owns the piece, so it works on a dedicated server and only
// the player running this mod needs it. Pieces only heal while someone with the mod is nearby
// (pieces far away aren't loaded, and can't be damaged then either).
using System.Collections.Generic;
using System.Linq;
using BepInEx.Configuration;
using HarmonyLib;
using UnityEngine;

namespace SchuahBuild
{
    public partial class Plugin
    {
        static ConfigEntry<bool> repairOn;
        static ConfigEntry<float> repairRadius, repairDelay, repairInterval;
        static readonly Dictionary<ZDOID, (float health, float since)> damaged = new Dictionary<ZDOID, (float, float)>();
        static readonly System.Reflection.FieldInfo allStations = AccessTools.Field(typeof(CraftingStation), "m_allStations");
        static float nextScan;

        void BindAutoRepair()
        {
            repairOn = Config.Bind("AutoRepair", "Enabled", true, "Repair player-built pieces near a workbench after they go undamaged for a while.");
            repairRadius = Config.Bind("AutoRepair", "WorkbenchRadius", 100f, "Pieces within this many metres of any workbench are repaired.");
            repairDelay = Config.Bind("AutoRepair", "DelaySeconds", 300f, "How long a piece must go without losing health before it is repaired.");
            repairInterval = Config.Bind("AutoRepair", "ScanSeconds", 5f, "How often to check pieces.");
        }

        void Update()
        {
            if (!repairOn.Value || Time.time < nextScan) return;
            nextScan = Time.time + Mathf.Max(1f, repairInterval.Value);
            if (!Player.m_localPlayer || !ZNet.instance) return;
            ScanAndRepair();
        }

        static List<Vector3> Workbenches()
        {
            var benches = new List<Vector3>();
            if (allStations?.GetValue(null) is List<CraftingStation> stations)
                foreach (var s in stations)
                    if (s && s.m_name == "$piece_workbench") benches.Add(s.transform.position);
            return benches;
        }

        // isfixable: is the piece you're pointing at covered by auto-repair, and why (not)
        static void IsFixable(Terminal.ConsoleEventArgs a)
        {
            var p = Player.m_localPlayer;
            WearNTear w = null;
            if (p)
            {
                // with the hammer out the target is the "hovering piece" (blue highlight), not the hover object
                var hp0 = p.GetHoveringPiece();
                if (hp0) w = hp0.GetComponentInParent<WearNTear>();
                var hover = p.GetHoverObject();
                if (!w && hover) w = hover.GetComponentInParent<WearNTear>();
                // otherwise whatever piece the camera looks at, up to 50 m
                if (!w && GameCamera.instance)
                {
                    var cam = GameCamera.instance.transform;
                    foreach (var hit in Physics.RaycastAll(cam.position, cam.forward, 50f).OrderBy(h => h.distance))
                    {
                        if (hit.collider.GetComponentInParent<Player>()) continue;
                        w = hit.collider.GetComponentInParent<WearNTear>();
                        break;
                    }
                }
            }
            if (!w) { a.Context.AddString("false - you're not pointing at a building piece (point at it, then press F5)."); return; }
            var piece = w.GetComponent<Piece>();
            var zdo = w.GetComponent<ZNetView>()?.GetZDO();
            string name = piece ? Localization.instance.Localize(piece.m_name) : w.name;
            float health = zdo != null ? zdo.GetFloat(ZDOVars.s_health, w.m_health) : w.m_health;
            float nearest = float.MaxValue;
            foreach (var b in Workbenches()) nearest = Mathf.Min(nearest, Vector3.Distance(b, w.transform.position));
            string bench = nearest == float.MaxValue ? "no workbench loaded nearby" : $"nearest workbench {nearest:0} m";
            string hp = $"health {health:0}/{w.m_health:0}";

            if (!repairOn.Value) { a.Context.AddString($"false - auto-repair is turned off in the config ({name})."); return; }
            if (!piece || !piece.IsPlacedByPlayer()) { a.Context.AddString($"false - {name} wasn't built by a player ({hp})."); return; }
            if (nearest > repairRadius.Value) { a.Context.AddString($"false - {name} is too far from a workbench: {bench}, limit {repairRadius.Value:0} m ({hp})."); return; }
            if (health >= w.m_health - 0.01f) { a.Context.AddString($"true - {name} is covered ({bench}); it's at full health now ({hp})."); return; }
            string wait = zdo != null && damaged.TryGetValue(zdo.m_uid, out var d) && Mathf.Abs(d.health - health) <= 0.01f
                ? $"repairs in about {Mathf.Max(0, repairDelay.Value - (Time.time - d.since)):0} s if it isn't hit again"
                : $"repairs {repairDelay.Value:0} s after it's next checked, if it isn't hit again";
            a.Context.AddString($"true - {name} is damaged ({hp}), {bench}; {wait}.");
        }

        static void ScanAndRepair()
        {
            var benches = Workbenches();
            if (benches.Count == 0) { damaged.Clear(); return; }

            float r2 = repairRadius.Value * repairRadius.Value, now = Time.time;
            var seen = new HashSet<ZDOID>();
            int repaired = 0;
            foreach (var w in WearNTear.GetAllInstances())
            {
                if (!w) continue;
                var nview = w.GetComponent<ZNetView>();
                var zdo = nview ? nview.GetZDO() : null;
                if (zdo == null) continue;
                float health = zdo.GetFloat(ZDOVars.s_health, w.m_health);
                if (health >= w.m_health - 0.01f) continue;  // not damaged
                var piece = w.GetComponent<Piece>();
                if (!piece || !piece.IsPlacedByPlayer()) continue;
                var pos = w.transform.position;
                bool near = false;
                foreach (var b in benches) if ((b - pos).sqrMagnitude <= r2) { near = true; break; }
                if (!near) continue;

                var id = zdo.m_uid;
                seen.Add(id);
                if (!damaged.TryGetValue(id, out var d) || Mathf.Abs(d.health - health) > 0.01f)
                    damaged[id] = (health, now);  // newly damaged, or hit again: restart the wait
                else if (now - d.since >= repairDelay.Value && w.Repair())
                {
                    damaged.Remove(id);
                    seen.Remove(id);
                    repaired++;
                }
            }
            // forget pieces that were repaired, destroyed or unloaded
            var gone = new List<ZDOID>();
            foreach (var id in damaged.Keys) if (!seen.Contains(id)) gone.Add(id);
            foreach (var id in gone) damaged.Remove(id);

            if (repaired > 0)
            {
                Debug.Log($"[SchuahBuild] auto-repaired {repaired} piece(s)");
                MessageHud.instance?.ShowMessage(MessageHud.MessageType.TopLeft, $"Auto-repaired {repaired} piece(s)");
            }
        }
    }
}
