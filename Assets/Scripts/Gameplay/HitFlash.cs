using System.Collections.Generic;
using UnityEngine;

namespace HandsOffMyPlanet.Gameplay
{
    /// <summary>Tints every mesh of the object red for a moment (hit feedback, no health bar).</summary>
    public class HitFlash : MonoBehaviour
    {
        public Color flashColor = new Color(1f, 0.12f, 0.08f);
        public float duration = 0.2f;

        static readonly int BaseColor = Shader.PropertyToID("_BaseColor");
        static readonly int ColorId = Shader.PropertyToID("_Color");

        readonly List<Renderer> _renderers = new List<Renderer>();
        MaterialPropertyBlock _block;
        float _until;
        bool _on;

        void Awake()
        {
            _block = new MaterialPropertyBlock();
            foreach (var r in GetComponentsInChildren<Renderer>(true))
                if (r is MeshRenderer || r is SkinnedMeshRenderer) _renderers.Add(r);
        }

        public void Flash()
        {
            _until = Time.time + duration;
            Apply(true);
        }

        void Update()
        {
            if (_on && Time.time >= _until) Apply(false);
        }

        void OnDisable()
        {
            if (_on) Apply(false);
        }

        void Apply(bool on)
        {
            _on = on;
            foreach (var r in _renderers)
            {
                if (!r) continue;
                int count = r.sharedMaterials.Length;
                for (int i = 0; i < count; i++)
                {
                    _block.Clear();
                    if (on)
                    {
                        _block.SetColor(BaseColor, flashColor);
                        _block.SetColor(ColorId, flashColor);
                    }
                    r.SetPropertyBlock(_block, i);
                }
            }
        }
    }
}
