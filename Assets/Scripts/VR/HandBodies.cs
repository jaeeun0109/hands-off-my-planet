using System.Collections;
using UnityEngine;

namespace HandsOffMyPlanet.VR
{
    /// <summary>
    /// A solid palm on each tracked hand: a kinematic box that follows the palm, so falling / thrown
    /// aliens really bump into the hand, roll off it or rest on it (plain physics, nothing sticks).
    /// Made by itself (EnemyGrab calls Ensure), no scene setup.
    /// On the "Ignore Raycast" layer: ground / placement raycasts don't see it.
    /// </summary>
    public class HandBodies : MonoBehaviour
    {
        public static HandBodies Instance { get; private set; }

        public static void Ensure()
        {
            if (!Instance) new GameObject("HandBodies").AddComponent<HandBodies>();
        }

        public static bool IsHand(Collider c) =>
            c && Instance && (c == Instance._box[0] || c == Instance._box[1]);

        [Tooltip("Palm thickness (real m).")]
        public float thickness = 0.03f;
        [Tooltip("Extra margin around the palm, across and along (real m).")]
        public float margin = 0.02f;

        const int IgnoreRaycastLayer = 2;

        readonly Rigidbody[] _rb = new Rigidbody[2];
        readonly BoxCollider[] _box = new BoxCollider[2];
        readonly bool[] _on = new bool[2];
        readonly BoxCollider[] _touch = new BoxCollider[2];
        readonly Vector3[] _vel = new Vector3[2], _last = new Vector3[2];

        /// <summary>Sends the palm's touches of standing structures to their HandCollidable.</summary>
        class Sensor : MonoBehaviour
        {
            HandBodies _owner;
            int _side;
            public void Init(HandBodies owner, int side) { _owner = owner; _side = side; }
            void OnTriggerEnter(Collider c) => Send(c, true);
            void OnTriggerStay(Collider c) => Send(c, false);
            void Send(Collider c, bool first)
            {
                if (c.isTrigger) return;
                var hc = c.GetComponentInParent<HandCollidable>();
                if (!hc) return;
                float scale = HandRigInput.Current ? Mathf.Max(0.01f, HandRigInput.Current.TrackingSpace.lossyScale.x) : 1f;
                var v = _owner._vel[_side];
                hc.Touch(transform.position, v, v.magnitude / scale, first);
            }
        }

        void Awake()
        {
            if (Instance && Instance != this) { Destroy(gameObject); return; }
            Instance = this;
            var mat = new PhysicsMaterial("Palm")
            {
                dynamicFriction = 0.8f, staticFriction = 1f, bounciness = 0f,
                frictionCombine = PhysicsMaterialCombine.Maximum, bounceCombine = PhysicsMaterialCombine.Minimum,
            };
            for (int i = 0; i < 2; i++)
            {
                var go = new GameObject(i == 0 ? "LeftPalm" : "RightPalm") { layer = IgnoreRaycastLayer };
                go.transform.SetParent(transform, false);
                var rb = go.AddComponent<Rigidbody>();
                rb.isKinematic = true;
                rb.useGravity = false;
                rb.interpolation = RigidbodyInterpolation.Interpolate;
                rb.collisionDetectionMode = CollisionDetectionMode.ContinuousSpeculative;
                var box = go.AddComponent<BoxCollider>();
                box.sharedMaterial = mat;
                box.enabled = false;
                // a slightly bigger trigger: touches standing structures too (HandCollidable)
                var touch = go.AddComponent<BoxCollider>();
                touch.isTrigger = true;
                touch.enabled = false;
                go.AddComponent<Sensor>().Init(this, i);
                _rb[i] = rb;
                _box[i] = box;
                _touch[i] = touch;
            }
        }

        void OnDestroy() { if (Instance == this) Instance = null; }

        void FixedUpdate()
        {
            for (int i = 0; i < 2; i++)
            {
                if (!TryPose((HandSide)i, out var pos, out var rot, out var size))
                {
                    if (_on[i]) { _box[i].enabled = _touch[i].enabled = false; _on[i] = false; }
                    continue;
                }
                _box[i].size = size;
                _touch[i].size = size + Vector3.one * (0.01f * HandRigInput.Current.TrackingSpace.lossyScale.x);
                _vel[i] = _on[i] ? (pos - _last[i]) / Time.fixedDeltaTime : Vector3.zero;
                _last[i] = pos;
                if (!_on[i])
                {
                    // just appeared: jump there (no sweep through everything in between)
                    _rb[i].position = pos;
                    _rb[i].rotation = rot;
                    _rb[i].transform.SetPositionAndRotation(pos, rot);
                    _box[i].enabled = _touch[i].enabled = true;
                    _on[i] = true;
                }
                else
                {
                    _rb[i].MovePosition(pos);   // moved, not teleported: what it touches gets pushed along
                    _rb[i].MoveRotation(rot);
                }
            }
        }

        /// <summary>Box over the palm (wrist to knuckles, index to little finger), in world space.</summary>
        bool TryPose(HandSide side, out Vector3 pos, out Quaternion rot, out Vector3 size)
        {
            pos = default; rot = Quaternion.identity; size = default;
            var input = HandRigInput.Current;
            if (!input || !input.IsHandTracked(side)) return false;
            if (!input.TryGetJoint(side, HandJoint.Wrist, out var wrist) ||
                !input.TryGetJoint(side, HandJoint.MiddleProximal, out var knuckle) ||
                !input.TryGetJoint(side, HandJoint.IndexProximal, out var index) ||
                !input.TryGetJoint(side, HandJoint.LittleProximal, out var little)) return false;
            var ts = input.TrackingSpace;
            float s = ts.lossyScale.x;   // real m -> world
            var n = Vector3.Cross(index - wrist, little - wrist);
            if (side == HandSide.Right) n = -n;   // palm side
            var fwd = knuckle - wrist;
            if (n.sqrMagnitude < 1e-10f || fwd.sqrMagnitude < 1e-8f) return false;
            n = ts.TransformDirection(n).normalized;
            var fwdW = ts.TransformDirection(fwd).normalized;
            // the box's top face is the palm surface
            pos = ts.TransformPoint((wrist + knuckle) * 0.5f) - n * (thickness * 0.5f * s);
            rot = Quaternion.LookRotation(Vector3.ProjectOnPlane(fwdW, n), n);
            size = new Vector3((Vector3.Distance(index, little) + margin) * s,
                               thickness * s,
                               (fwd.magnitude + margin) * s);
            return true;
        }

        /// <summary>How fast this palm moves (world units/s). Zero for anything that is not a palm.</summary>
        public static Vector3 VelocityOf(Collider c)
        {
            if (!Instance || !c) return Vector3.zero;
            for (int i = 0; i < 2; i++) if (c == Instance._box[i]) return Instance._vel[i];
            return Vector3.zero;
        }

        /// <summary>Does that hand's palm overlap any of these (solid, enabled) colliders right now.</summary>
        public static bool Touches(Collider[] cols, HandSide side)
        {
            int i = (int)side;
            if (!Instance || cols == null || i < 0 || i > 1 || !Instance._on[i]) return false;
            var b = Instance._box[i];
            var bt = b.transform;
            foreach (var c in cols)
            {
                if (!c || !c.enabled || c.isTrigger || !c.gameObject.activeInHierarchy) continue;
                var ct = c.transform;
                if (Physics.ComputePenetration(c, ct.position, ct.rotation, b, bt.position, bt.rotation, out _, out _)) return true;
            }
            return false;
        }

        /// <summary>Just let go from the hand: don't bump into the palm it is still overlapping.
        /// onlySide = just that hand's palm (the other hand can still hit it), -1 = both.</summary>
        public static void IgnoreBriefly(Collider[] cols, float seconds, int onlySide = -1)
        {
            if (!Instance || cols == null) return;
            Instance.StartCoroutine(Instance.IgnoreFor(cols, seconds, onlySide));
        }

        IEnumerator IgnoreFor(Collider[] cols, float seconds, int onlySide)
        {
            for (int i = 0; i < 2; i++) if (onlySide < 0 || onlySide == i) foreach (var c in cols) if (c) Physics.IgnoreCollision(c, _box[i], true);
            yield return new WaitForSeconds(seconds);
            for (int i = 0; i < 2; i++) if (onlySide < 0 || onlySide == i) foreach (var c in cols) if (c) Physics.IgnoreCollision(c, _box[i], false);
        }
    }
}
