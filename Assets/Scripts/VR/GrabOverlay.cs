using System.Collections.Generic;
using UnityEngine;

namespace HandsOffMyPlanet.VR
{
    /// <summary>
    /// See-through colour layer over an object's own colours (yellow = a hand can grab it, blue = held):
    /// each mesh is drawn a second time with a transparent unlit material (Assets/Materials/GrabOverlay).
    /// Used by enemies and placeable turrets.
    /// </summary>
    public class GrabOverlay
    {
        public const string ObjectName = "(Grab Highlight)";
        static readonly int BaseColorId = Shader.PropertyToID("_BaseColor");
        static readonly int ColorId = Shader.PropertyToID("_Color");

        readonly List<Renderer> _layers = new List<Renderer>();
        readonly MaterialPropertyBlock _block = new MaterialPropertyBlock();

        public IReadOnlyList<Renderer> Layers => _layers;

        /// <summary>Copies each mesh renderer for the colour layer (hidden until Show).</summary>
        public GrabOverlay(IEnumerable<Renderer> renderers, Material material)
        {
            if (!material) return;
            foreach (var r in renderers)
            {
                if (!r) continue;
                var go = new GameObject(ObjectName);
                Renderer o = null;
                int subs = 1;
                if (r is SkinnedMeshRenderer smr && smr.sharedMesh)
                {
                    // next to it, sharing its bones: follows the animation
                    go.transform.SetParent(r.transform.parent, false);
                    go.transform.localPosition = r.transform.localPosition;
                    go.transform.localRotation = r.transform.localRotation;
                    go.transform.localScale = r.transform.localScale;
                    var copy = go.AddComponent<SkinnedMeshRenderer>();
                    copy.sharedMesh = smr.sharedMesh;
                    copy.bones = smr.bones;
                    copy.rootBone = smr.rootBone;
                    copy.localBounds = smr.localBounds;
                    copy.quality = smr.quality;
                    copy.updateWhenOffscreen = smr.updateWhenOffscreen;
                    subs = smr.sharedMesh.subMeshCount;
                    o = copy;
                }
                else if (r is MeshRenderer && r.TryGetComponent<MeshFilter>(out var mf) && mf.sharedMesh)
                {
                    // under it: moves with it (a turret's turning weapon too)
                    go.transform.SetParent(r.transform, false);
                    go.AddComponent<MeshFilter>().sharedMesh = mf.sharedMesh;
                    o = go.AddComponent<MeshRenderer>();
                    subs = mf.sharedMesh.subMeshCount;
                }
                if (!o) { Object.Destroy(go); continue; }
                var mats = new Material[subs];
                for (int i = 0; i < subs; i++) mats[i] = material;
                o.sharedMaterials = mats;
                o.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
                o.receiveShadows = false;
                o.enabled = false;
                _layers.Add(o);
            }
        }

        /// <summary>Shows the layer in this colour (alpha = how strong), or hides it.</summary>
        public void Show(bool on, Color color, float alpha)
        {
            color.a = alpha;
            _block.Clear();
            _block.SetColor(BaseColorId, color);
            _block.SetColor(ColorId, color);
            foreach (var o in _layers)
            {
                if (!o) continue;
                o.enabled = on;
                if (on) o.SetPropertyBlock(_block);
            }
        }

        public static bool IsLayer(Component c) => c && c.name == ObjectName;
    }
}
