// Terrain limit: the game only lets ground be raised or lowered 8 m from its original height. That 8 is
// written into TerrainComp three times: LevelTerrain and RaiseTerrain clamp each change to +-8, and
// ApplyToHeightmap clamps the final height to original +-8 every time a player's game draws the ground.
// This swaps those 8s for [Terrain] MaxChange (default 40), e.g. to dig a canal below sea level (30)
// from high ground.
//
// The third clamp runs in each player's own game, so a player without this mod sees deeper ground
// as only 8 m deep (a dry ditch with a jet ski "floating" in it). Everyone should have it.
using System.Collections.Generic;
using System.Reflection.Emit;
using BepInEx.Configuration;
using HarmonyLib;
using UnityEngine;

namespace SchuahBuild
{
    public partial class Plugin
    {
        static ConfigEntry<float> terrainMax;

        void BindTerrainLimit()
        {
            terrainMax = Config.Bind("Terrain", "MaxChange", 40f, new ConfigDescription(
                "How far ground can be raised or lowered from its original height, in metres (the game's own limit is 8).",
                new AcceptableValueRange<float>(8f, 200f)));
        }

        public static float TerrainMax => terrainMax?.Value ?? 8f;
        public static float TerrainMin => -TerrainMax;

        [HarmonyPatch]
        static class TerrainLimitPatch
        {
            static IEnumerable<System.Reflection.MethodBase> TargetMethods()
            {
                yield return AccessTools.Method(typeof(TerrainComp), "ApplyToHeightmap");
                yield return AccessTools.Method(typeof(TerrainComp), "LevelTerrain");
                yield return AccessTools.Method(typeof(TerrainComp), "RaiseTerrain");
            }

            static IEnumerable<CodeInstruction> Transpiler(IEnumerable<CodeInstruction> code, System.Reflection.MethodBase original)
            {
                var max = AccessTools.PropertyGetter(typeof(Plugin), nameof(TerrainMax));
                var min = AccessTools.PropertyGetter(typeof(Plugin), nameof(TerrainMin));
                int swapped = 0;
                foreach (var ins in code)
                {
                    if (ins.opcode == OpCodes.Ldc_R4 && ins.operand is float f && (f == 8f || f == -8f))
                    {
                        swapped++;
                        yield return new CodeInstruction(OpCodes.Call, f > 0 ? max : min).MoveLabelsFrom(ins);
                    }
                    else yield return ins;
                }
                Debug.Log($"[SchuahBuild] terrain limit: replaced {swapped} x 8 m in TerrainComp.{original.Name}");
            }
        }
    }
}
