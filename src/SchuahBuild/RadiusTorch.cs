// Radius torch: a standing wood torch in the hammer (Misc tab) that draws a circle on the ground
// showing a radius, to see how far something reaches before you build it.
//
//   torchradius            show the default radius (and the pointed-at radius torch's, if any)
//   torchradius <metres>   pointing at a radius torch: change that torch; otherwise: the default
//                          for new ones (the circle on the build ghost updates straight away)
//
// Each placed torch keeps its own radius (stored on the piece as "schuah_radius"). It is a new
// piece, so players without this mod don't see these torches at all.
using System.Linq;
using BepInEx.Configuration;
using Jotunn.Configs;
using Jotunn.Entities;
using Jotunn.Managers;
using UnityEngine;

namespace SchuahBuild
{
    public partial class Plugin
    {
        const string RadiusTorchPrefab = "piece_schuah_radiustorch", RadiusKey = "schuah_radius";
        static ConfigEntry<float> defaultRadius;
        public static float DefaultRadius => defaultRadius?.Value ?? 20f;

        void BindRadiusTorch()
        {
            defaultRadius = Config.Bind("RadiusTorch", "DefaultRadius", 20f, "Radius in metres for newly placed radius torches (change in game with: torchradius <metres>).");
            PrefabManager.OnVanillaPrefabsAvailable += AddRadiusTorch;
        }

        static void AddRadiusTorch()
        {
            PrefabManager.OnVanillaPrefabsAvailable -= AddRadiusTorch;
            var cfg = new PieceConfig
            {
                Name = "Radius torch",
                Description = "A torch that draws a circle on the ground. Set the radius with the console command: torchradius <metres>",
                PieceTable = "Hammer",
                Category = "Misc",
                Requirements = new[] { new RequirementConfig("Wood", 1, 0, true) },
            };
            var cp = new CustomPiece(RadiusTorchPrefab, "piece_groundtorch_wood", cfg);
            cp.PiecePrefab.AddComponent<RadiusRing>();
            PieceManager.Instance.AddPiece(cp);
        }

        // What you are pointing at: the hammer's target (blue highlight), the hover object, or a ray from the camera.
        static GameObject PointedAt()
        {
            var p = Player.m_localPlayer;
            if (!p) return null;
            var hp = p.GetHoveringPiece();
            if (hp) return hp.gameObject;
            var hover = p.GetHoverObject();
            if (hover) return hover;
            if (!GameCamera.instance) return null;
            var cam = GameCamera.instance.transform;
            foreach (var hit in Physics.RaycastAll(cam.position, cam.forward, 50f).OrderBy(h => h.distance))
            {
                if (hit.collider.GetComponentInParent<Player>()) continue;
                return hit.collider.gameObject;
            }
            return null;
        }

        static void TorchRadius(Terminal.ConsoleEventArgs a)
        {
            var go = PointedAt();
            var ring = go ? go.GetComponentInParent<RadiusRing>() : null;
            var nview = ring ? ring.GetComponent<ZNetView>() : null;
            bool onTorch = nview && nview.IsValid();
            if (a.Length < 2)
            {
                a.Context.AddString($"Default radius for new radius torches: {defaultRadius.Value:0.#} m." +
                    (onTorch ? $" This torch: {nview.GetZDO().GetFloat(RadiusKey, defaultRadius.Value):0.#} m." : "") +
                    " Change: torchradius <metres>");
                return;
            }
            if (!F(a[1], out float r) || r < 0.5f || r > 500f) { a.Context.AddString("Usage: torchradius <metres> (0.5 to 500)"); return; }
            if (onTorch)
            {
                nview.ClaimOwnership();
                nview.GetZDO().Set(RadiusKey, r);
                a.Context.AddString($"This radius torch now shows {r:0.#} m.");
            }
            else
            {
                defaultRadius.Value = r;
                a.Context.AddString($"New radius torches will show {r:0.#} m. (Point at a placed one to change just that torch.)");
            }
        }
    }

    // Draws the circle: on the build ghost it follows the ghost with the default radius; on a placed
    // torch it uses that torch's own radius and hugs the ground.
    public class RadiusRing : MonoBehaviour
    {
        const int Segments = 128;
        static Material mat;
        ZNetView nview;
        LineRenderer line;
        float drawnRadius = -1, nextCheck;
        Vector3 drawnAt;

        void Awake() => nview = GetComponent<ZNetView>();

        bool Placed => nview && nview.IsValid();

        float Radius()
        {
            if (!Placed) return Plugin.DefaultRadius;
            var zdo = nview.GetZDO();
            float r = zdo.GetFloat("schuah_radius", 0);
            if (r <= 0)
            {
                r = Plugin.DefaultRadius;
                if (nview.IsOwner()) zdo.Set("schuah_radius", r);  // newly placed: keep today's default
            }
            return r;
        }

        void Update()
        {
            if (Placed && Time.time < nextCheck) return;
            nextCheck = Time.time + 0.5f;
            if (!line) MakeLine();  // made here, not in Awake, so the build ghost's material swap doesn't touch it
            float r = Radius();
            var pos = transform.position;
            if (Mathf.Abs(r - drawnRadius) < 0.01f && (pos - drawnAt).sqrMagnitude < 0.0025f) return;
            drawnRadius = r; drawnAt = pos;
            for (int i = 0; i < Segments; i++)
            {
                float a = i * Mathf.PI * 2 / Segments;
                var p = new Vector3(pos.x + Mathf.Sin(a) * r, pos.y, pos.z + Mathf.Cos(a) * r);
                if (ZoneSystem.instance && ZoneSystem.instance.GetGroundHeight(p, out float h)) p.y = h;
                p.y += 0.25f;
                line.SetPosition(i, p);
            }
        }

        void MakeLine()
        {
            var child = new GameObject("schuah_radius_ring");
            child.transform.SetParent(transform, false);
            line = child.AddComponent<LineRenderer>();
            line.useWorldSpace = true;
            line.loop = true;
            line.positionCount = Segments;
            line.widthMultiplier = 0.15f;
            line.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
            line.receiveShadows = false;
            if (!mat)
            {
                var shader = new[] { "Sprites/Default", "Legacy Shaders/Particles/Alpha Blended", "Unlit/Color", "Hidden/Internal-Colored" }
                    .Select(Shader.Find).FirstOrDefault(s => s);
                mat = new Material(shader) { color = new Color(1f, 0.85f, 0.2f, 0.9f) };
            }
            line.sharedMaterial = mat;
            line.startColor = line.endColor = new Color(1f, 0.85f, 0.2f, 0.9f);
        }
    }
}
