// untorch [radius]: remove the green preview torches left by dome and fort (default within 300 m).
// Preview torches are spawned with persist=false, so they are the only green standing torches that
// the world doesn't save; green torches built with the hammer are saved, so they are never touched.
using UnityEngine;

namespace SchuahBuild
{
    public partial class Plugin
    {
        static readonly int GreenTorchHash = "piece_groundtorch_green".GetStableHashCode();

        static void Untorch(Terminal.ConsoleEventArgs a)
        {
            var p = Player.m_localPlayer;
            if (!p || !ZNetScene.instance) return;
            float r = 300f;
            if (a.Length >= 2 && (!F(a[1], out r) || r <= 0)) { a.Context.AddString("Usage: untorch [radius in metres, default 300]"); return; }
            var me = p.transform.position;
            int removed = 0;
            foreach (var nview in Object.FindObjectsOfType<ZNetView>())
            {
                var zdo = nview ? nview.GetZDO() : null;
                if (zdo == null || zdo.Persistent || zdo.GetPrefab() != GreenTorchHash) continue;
                var pos = nview.transform.position;
                float dx = pos.x - me.x, dz = pos.z - me.z;
                if (dx * dx + dz * dz > r * r) continue;
                nview.ClaimOwnership();
                ZNetScene.instance.Destroy(nview.gameObject);
                removed++;
            }
            a.Context.AddString(removed == 0
                ? $"No preview torches within {r:0} m (green torches you built yourself are never removed)."
                : $"Removed {removed} green preview torch(es) within {r:0} m.");
        }
    }
}
