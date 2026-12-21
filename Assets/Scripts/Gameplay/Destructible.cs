using System.Collections.Generic;
using UnityEngine;

namespace HandsOffMyPlanet.Gameplay
{
    public enum TargetKind { House, Fence, Turret, Tent, Tree, Prop }

    /// <summary>
    /// A village object enemies can attack (house, fence, turret, tent, tree, prop).
    /// Each kind has its own default HP; change Max Health in the inspector per object.
    /// </summary>
    [SelectionBase]   // clicking the model in the Scene view selects this object (where the HP is)
    public class Destructible : Health
    {
        [Header("물건 종류")]
        [Tooltip("집 / 울타리 / 포탑 / 텐트 / 나무 / 소품. 종류를 바꾸면 최대 체력이 그 종류의 기본값으로 바뀜 (직접 고친 값이면 그대로 둠). 소품은 적이 공격하지 않음")]
        public TargetKind kind = TargetKind.Prop;
        [SerializeField, HideInInspector] TargetKind lastKind = TargetKind.Prop;

        public static readonly List<Destructible> All = new List<Destructible>();

        public static float DefaultHealth(TargetKind k)
        {
            switch (k)
            {
                case TargetKind.House: return 300f;
                case TargetKind.Turret: return 150f;
                case TargetKind.Fence: return 120f;
                case TargetKind.Tent: return 100f;
                case TargetKind.Tree: return 60f;
                default: return 40f;
            }
        }

        Collider[] _colliders;
        HandsOffMyPlanet.VR.Placeable _placeable;

        /// <summary>False while the god is holding it (enemies ignore it then).</summary>
        public bool IsTargetable => !IsDead && (!_placeable || _placeable.IsPlaced);

        protected override void Awake()
        {
            base.Awake();
            _colliders = GetComponentsInChildren<Collider>();
            _placeable = GetComponent<HandsOffMyPlanet.VR.Placeable>();
        }

        void OnEnable() => All.Add(this);
        void OnDisable() => All.Remove(this);

        void Reset()
        {
            maxHealth = DefaultHealth(kind);
            lastKind = kind;
        }

        void OnValidate()
        {
            if (kind == lastKind) return;
            // kind changed in the inspector: take the new kind's default HP unless it was hand-tuned
            if (Mathf.Approximately(maxHealth, DefaultHealth(lastKind))) maxHealth = DefaultHealth(kind);
            lastKind = kind;
        }

        /// <summary>(B 추가) Middle of this object's colliders (where a laser aims; the ray stops on the real surface on the way).</summary>
        public Vector3 Center
        {
            get
            {
                bool found = false;
                var b = new Bounds(transform.position, Vector3.zero);
                if (_colliders != null)
                    foreach (var c in _colliders)
                    {
                        if (!c || !c.enabled || c.isTrigger) continue;
                        if (found) b.Encapsulate(c.bounds); else { b = c.bounds; found = true; }
                    }
                return b.center;
            }
        }

        /// <summary>Closest point on this object's surface to p (used for attack range).</summary>
        public Vector3 ClosestPoint(Vector3 p)
        {
            bool found = false;
            Vector3 best = transform.position;
            float bestD = float.MaxValue;
            if (_colliders != null)
                foreach (var c in _colliders)
                {
                    if (!c || !c.enabled || c.isTrigger) continue;
                    var q = (c is MeshCollider mc && !mc.convex) ? c.bounds.ClosestPoint(p) : c.ClosestPoint(p);
                    float d = (q - p).sqrMagnitude;
                    if (d < bestD) { bestD = d; best = q; found = true; }
                }
            return found ? best : transform.position;
        }
    }
}
