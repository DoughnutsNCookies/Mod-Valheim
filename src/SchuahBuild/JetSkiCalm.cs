// Jet ski crashes: Quad's Jet Skis is the game's raft underneath, and keeps the raft's ImpactEffect, so at high
// speed every wave it hops counts as a crash: a hit effect, camera shake and a little damage each time. This
// skips that crash handling for jet skis (prefab "dh_jetski") only; every other boat and object is unchanged.
// It applies in the game that owns the jet ski (normally whoever rides it), so the rider needs this mod.
using BepInEx.Configuration;
using HarmonyLib;
using UnityEngine;

namespace SchuahBuild
{
    public partial class Plugin
    {
        static ConfigEntry<bool> jetSkiCalm;
        static readonly int JetSkiHash = "dh_jetski".GetStableHashCode();

        void BindJetSkiCalm()
        {
            jetSkiCalm = Config.Bind("JetSki", "NoCrashDamage", true, "Quad's Jet Skis: no crash damage, hit effect or camera shake when a jet ski hits waves, the ground or rocks.");
        }

        [HarmonyPatch(typeof(ImpactEffect), "OnCollisionEnter")]
        static class JetSkiImpactPatch
        {
            static bool Prefix(ImpactEffect __instance)
            {
                if (jetSkiCalm == null || !jetSkiCalm.Value) return true;
                var zdo = __instance.GetComponent<ZNetView>()?.GetZDO();
                return zdo == null || zdo.GetPrefab() != JetSkiHash;
            }
        }
    }
}
