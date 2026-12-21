using System.Collections.Generic;
using HandsOffMyPlanet.Gameplay;
using UnityEngine;

namespace HandsOffMyPlanet.VR
{
    /// <summary>
    /// Hands (and controller models) can't sink into the map: when a finger or the controller would go
    /// below the map surface, the whole visible hand is lifted to rest on top of it.
    /// Only the visuals move - tracking and grabbing still use the real hand.
    /// Put it on the player rig; hand / controller visual roots are found by name (or set them here).
    /// </summary>
    public class HandSurfaceBlocker : MonoBehaviour
    {
        [Tooltip("Visual roots to keep above the map. Empty = found automatically (hand wrist bones, controller models).")]
        [SerializeField] List<Transform> visualRoots = new List<Transform>();
        [Tooltip("Finger thickness kept above the surface (real meters).")]
        [SerializeField] float skin = 0.008f;
        [Tooltip("Only push up when the hand is at most this deep in the map (real m) - reaching under the table is left alone.")]
        [SerializeField] float maxDepth = 0.25f;

        class Target
        {
            public Transform root;
            public Transform[] points;     // joints (hands) - empty for controllers
            public Renderer[] renderers;   // mesh renderers (controllers)
            public Vector3 baseLocal;      // pose the tracking gave it this frame
            public Vector3 written;        // what we wrote last
            public bool hasWritten;
            public HandSide side;          // 어느 손인지 (땅 파는 손은 밀어 올리지 않기 위해, B 추가)
        }

        readonly List<Target> _targets = new List<Target>();

        void Start()
        {
            if (visualRoots.Count == 0) FindRoots();
            foreach (var r in visualRoots)
            {
                if (!r) continue;
                var t = new Target { root = r, side = r.name.StartsWith("L") ? HandSide.Left : HandSide.Right };   // L_Wrist, Left Controller Visual
                bool isHand = r.name.EndsWith("_Wrist");
                t.points = isHand ? r.GetComponentsInChildren<Transform>(true) : new Transform[0];
                t.renderers = isHand ? new Renderer[0] : r.GetComponentsInChildren<MeshRenderer>(true);
                t.baseLocal = r.localPosition;
                _targets.Add(t);
            }
            Application.onBeforeRender += Apply;   // after the hand tracking's own before-render update
        }

        void OnDestroy() => Application.onBeforeRender -= Apply;

        void FindRoots()
        {
            foreach (var t in GetComponentsInChildren<Transform>(true))
                if (t.name == "L_Wrist" || t.name == "R_Wrist" ||
                    t.name == "Left Controller Visual" || t.name == "Right Controller Visual")
                    visualRoots.Add(t);
        }

        void LateUpdate() => Apply();

        void Apply()
        {
            if (!GameWorld.HasMap) return;
            var c3 = GameWorld.MapCenter;
            var center = new Vector2(c3.x, c3.z);
            float radius = GameWorld.MapRadius;
            float topMax = GameWorld.GroundTopMax;
            float scale = Mathf.Max(0.01f, transform.lossyScale.x);
            float skinW = skin * scale, depthW = maxDepth * scale;

            foreach (var t in _targets)
            {
                if (!t.root || !t.root.gameObject.activeInHierarchy) continue;
                // tracking rewrote the pose since our last push -> that is the new base; otherwise keep the old base
                if (!t.hasWritten || (t.root.localPosition - t.written).sqrMagnitude > 1e-10f) t.baseLocal = t.root.localPosition;
                t.root.localPosition = t.baseLocal;

                // 땅을 파는 중인 손은 흙에 들어가도록 밀어 올리지 않는다 (B 추가)
                var digger = HandsOffMyPlanet.Dig.TerrainDigger.Instance;
                if (digger != null && digger.IsDigging(t.side))
                {
                    t.written = t.root.localPosition;
                    t.hasWritten = true;
                    continue;
                }

                // how far the deepest point is under the (bumpy) ground right below it
                float push = 0f;
                if (t.points.Length > 0)
                {
                    foreach (var p in t.points)
                        push = Mathf.Max(push, Depth(p.position, p.position.y - skinW, center, radius, topMax, depthW));
                }
                else
                {
                    foreach (var r in t.renderers)
                    {
                        if (!r || !r.enabled) continue;
                        var rb = r.bounds;
                        push = Mathf.Max(push, Depth(rb.center, rb.min.y, center, radius, topMax, depthW));
                    }
                }

                if (push > 0f)
                    t.root.position += Vector3.up * push;
                t.written = t.root.localPosition;
                t.hasWritten = true;
            }
        }

        /// <summary>Depth of a point (bottom height y) under the ground below w; 0 when above it, off the map or too deep (= going under on purpose).</summary>
        static float Depth(Vector3 w, float y, Vector2 center, float radius, float topMax, float maxDepth)
        {
            if (y > topMax) return 0f;   // above every hill: no need to look
            if ((new Vector2(w.x, w.z) - center).sqrMagnitude > radius * radius) return 0f;
            if (!GameWorld.TryGroundPoint(new Vector3(w.x, y, w.z), out var g)) return 0f;
            float d = g.y - y;
            return d > 0f && d < maxDepth ? d : 0f;
        }
    }
}
