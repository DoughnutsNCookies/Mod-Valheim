// Base workbench: point at a workbench and run "setbase" to stop mobs spawning within 100 m of it,
// without filling the base with extra workbenches or torches.
//
//   setbase [metres]   make the workbench you point at a base workbench (default 100 m)
//   unsetbase          turn the workbench you point at back into a normal one
//   bases              list the base workbenches this game knows about
//
// The radius is stored on the workbench itself ("schuah_base"), so it stays with the world. Mobs are
// spawned by whichever player's game owns that area, so the block only applies where the area is
// owned by someone running this mod. It stops wild spawns, raid spawns and spawners like greydwarf
// nests inside the radius; mobs that walk in from outside still come in.
using System.Collections.Generic;
using System.Linq;
using BepInEx.Configuration;
using HarmonyLib;
using UnityEngine;

namespace SchuahBuild
{
    public partial class Plugin
    {
        const string BaseKey = "schuah_base";
        static ConfigEntry<bool> baseOn;
        static ConfigEntry<float> baseRadius;
        static readonly Dictionary<ZDOID, (Vector3 pos, float r)> bases = new Dictionary<ZDOID, (Vector3, float)>();
        static float nextBaseRefresh;

        void BindBaseBlock()
        {
            baseOn = Config.Bind("BaseSpawnBlock", "Enabled", true, "Stop mobs spawning near workbenches marked with setbase.");
            baseRadius = Config.Bind("BaseSpawnBlock", "DefaultRadius", 100f, "Radius in metres used by setbase when no number is given.");
        }

        // Learn base workbenches from the loaded ones, and keep checking known ones against their synced data.
        static void RefreshBases()
        {
            if (Time.time < nextBaseRefresh) return;
            nextBaseRefresh = Time.time + 2f;
            if (allStations?.GetValue(null) is List<CraftingStation> stations)
                foreach (var s in stations)
                {
                    if (!s || s.m_name != "$piece_workbench") continue;
                    var zdo = s.GetComponent<ZNetView>()?.GetZDO();
                    if (zdo != null && zdo.GetFloat(BaseKey, 0) > 0) bases[zdo.m_uid] = (zdo.GetPosition(), 0);
                }
            if (ZDOMan.instance == null) return;
            foreach (var id in bases.Keys.ToList())
            {
                var zdo = ZDOMan.instance.GetZDO(id);
                float r = zdo != null ? zdo.GetFloat(BaseKey, 0) : 0;
                if (r > 0) bases[id] = (zdo.GetPosition(), r);
                else bases.Remove(id);  // unmarked or destroyed
            }
        }

        public static bool InBase(Vector3 p)
        {
            if (baseOn == null || !baseOn.Value) return false;
            RefreshBases();
            foreach (var b in bases.Values)
            {
                float dx = p.x - b.pos.x, dz = p.z - b.pos.z;
                if (dx * dx + dz * dz <= b.r * b.r) return true;
            }
            return false;
        }

        static ZNetView PointedWorkbench(Terminal.ConsoleEventArgs a)
        {
            var go = PointedAt();
            var st = go ? go.GetComponentInParent<CraftingStation>() : null;
            var nview = st ? st.GetComponent<ZNetView>() : null;
            if (!st || st.m_name != "$piece_workbench" || !nview || !nview.IsValid())
            {
                a.Context.AddString("Point at a workbench first (the workbench itself, not a forge or a wall), then press F5.");
                return null;
            }
            return nview;
        }

        static void SetBase(Terminal.ConsoleEventArgs a)
        {
            float r = baseRadius.Value;
            if (a.Length >= 2 && (!F(a[1], out r) || r < 5 || r > 1000)) { a.Context.AddString("Usage: setbase [metres] (5 to 1000, default " + baseRadius.Value.ToString("0") + ")"); return; }
            var nview = PointedWorkbench(a);
            if (!nview) return;
            nview.ClaimOwnership();
            nview.GetZDO().Set(BaseKey, r);
            nextBaseRefresh = 0;
            RefreshBases();
            a.Context.AddString($"Base workbench set: no mobs spawn within {r:0} m of it." + (baseOn.Value ? "" : " (Turned off in the config: [BaseSpawnBlock] Enabled.)"));
        }

        static void UnsetBase(Terminal.ConsoleEventArgs a)
        {
            var nview = PointedWorkbench(a);
            if (!nview) return;
            if (nview.GetZDO().GetFloat(BaseKey, 0) <= 0) { a.Context.AddString("That workbench isn't a base workbench."); return; }
            nview.ClaimOwnership();
            nview.GetZDO().Set(BaseKey, 0f);
            nextBaseRefresh = 0;
            RefreshBases();
            a.Context.AddString("That workbench is a normal workbench again; mobs can spawn around it.");
        }

        static void ListBases(Terminal.ConsoleEventArgs a)
        {
            nextBaseRefresh = 0;
            RefreshBases();
            if (bases.Count == 0) { a.Context.AddString("No base workbenches known yet (they are found once you've been near them this session). Point at a workbench and run: setbase"); return; }
            var me = Player.m_localPlayer ? Player.m_localPlayer.transform.position : Vector3.zero;
            foreach (var b in bases.Values)
                a.Context.AddString($"Base workbench at {b.pos.x:0} {b.pos.y:0.#} {b.pos.z:0}: radius {b.r:0} m, {Vector3.Distance(me, b.pos):0} m from you.");
            a.Context.AddString(InBase(me) ? "You are inside a base: no mobs spawn here." : "You are outside every base.");
        }

        // Wild and raid spawns: refuse spawn points in a base (so the game tries another), and catch any that get through.
        [HarmonyPatch(typeof(SpawnSystem), "IsSpawnPointGood")]
        static class SpawnPointPatch
        {
            static void Postfix(ref bool __result, ref Vector3 spawnPoint)
            {
                if (__result && InBase(spawnPoint)) __result = false;
            }
        }

        [HarmonyPatch(typeof(SpawnSystem), "Spawn")]
        static class SpawnPatch
        {
            static bool Prefix(Vector3 spawnPoint) => !InBase(spawnPoint);
        }

        // Spawners such as greydwarf nests and draugr piles inside a base stay quiet.
        [HarmonyPatch(typeof(SpawnArea), "SpawnOne")]
        static class SpawnAreaPatch
        {
            static bool Prefix(SpawnArea __instance, ref bool __result)
            {
                if (!InBase(__instance.transform.position)) return true;
                __result = false;
                return false;
            }
        }
    }
}
