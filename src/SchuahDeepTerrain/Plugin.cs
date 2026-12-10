// SchuahDeepTerrain: lets ground be raised or lowered up to 40 m from its original height
// instead of the game's 8 m, e.g. for a canal dug below sea level (30) from high ground.
//
// The 8 is written into TerrainComp three times: LevelTerrain and RaiseTerrain clamp each change
// to +-8, and ApplyToHeightmap clamps the final height to original +-8 every time a player's game
// draws the ground. This swaps those 8s for [Terrain] MaxChange.
//
// The ground is saved the same for everyone, but each player's own game draws it with its own
// limit: a player without this mod sees deep ground as only 8 m deep, and if they dig or level it
// their game cuts it back to 8 m there. Everyone who plays in deep-dug areas needs it.
// Only this DLL is needed: no Jotunn, no commands.
using System.Collections.Generic;
using System.Reflection;
using System.Reflection.Emit;
using BepInEx;
using BepInEx.Configuration;
using HarmonyLib;
using UnityEngine;

namespace SchuahDeepTerrain
{
    [BepInPlugin("schuah.deepterrain", "SchuahDeepTerrain", "1.0.0")]
    public class Plugin : BaseUnityPlugin
    {
        static ConfigEntry<float> maxChange;

        public static float TerrainMax => maxChange?.Value ?? 8f;
        public static float TerrainMin => -TerrainMax;

        void Awake()
        {
            maxChange = Config.Bind("Terrain", "MaxChange", 40f, new ConfigDescription(
                "How far ground can be raised or lowered from its original height, in metres (the game's own limit is 8). Use the same value as your friends.",
                new AcceptableValueRange<float>(8f, 200f)));
            new Harmony("schuah.deepterrain").PatchAll();
        }

        [HarmonyPatch]
        static class TerrainLimitPatch
        {
            static IEnumerable<MethodBase> TargetMethods()
            {
                yield return AccessTools.Method(typeof(TerrainComp), "ApplyToHeightmap");
                yield return AccessTools.Method(typeof(TerrainComp), "LevelTerrain");
                yield return AccessTools.Method(typeof(TerrainComp), "RaiseTerrain");
            }

            static IEnumerable<CodeInstruction> Transpiler(IEnumerable<CodeInstruction> code, MethodBase original)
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
                Debug.Log($"[SchuahDeepTerrain] replaced {swapped} x 8 m in TerrainComp.{original.Name}");
            }
        }
    }
}
