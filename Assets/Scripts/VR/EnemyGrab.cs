using System.Collections.Generic;
using HandsOffMyPlanet.Gameplay;
using UnityEngine;

namespace HandsOffMyPlanet.VR
{
    /// <summary>
    /// The god picks an enemy up by hand (pinch / grip while touching it) and flings it.
    /// While held it hangs from the hand BY ITS HEAD and swings a little like a pendulum
    /// (the whole body as one piece, so arms and legs never pass through each other);
    /// let go and it flies with the hand's swing.
    ///   lands after a long fall (killHeight) or a hard throw -> dies (flashes red and disappears)
    ///   lands after a low drop -> falls over, gets back up (FallGetUp) and walks on
    ///   falls onto a hand -> just bumps into it (HandBodies: plain physics), rests on it or rolls off
    ///   flies off the map -> shrinks away while falling
    /// escapeAfter > 0 (boss): it breaks free after that many seconds, drops to the ground and walks on.
    /// Toolkit-independent: it only talks to a GrabAdapter (XRIGrabAdapter now, a Meta SDK one later).
    /// </summary>
    [RequireComponent(typeof(Health))]
    public class EnemyGrab : MonoBehaviour
    {
        [Tooltip("Only the right hand / right controller can grab it.")]
        public bool rightHandOnly = false;

        [Header("Highlight (a see-through colour layer over its own colours)")]
        [Tooltip("Layer colour while a hand is close enough to grab it.")]
        public Color hoverColor = new Color(1f, 0.92f, 0.35f);
        [Tooltip("Layer colour while it is held.")]
        public Color heldColor = new Color(0.35f, 0.95f, 1f);
        [Tooltip("How strong the colour layer is (0 = invisible, 1 = covers its own colours).")]
        [Range(0.05f, 1f)] public float overlayAlpha = 0.45f;
        [Tooltip("Transparent unlit material for the colour layer (Assets/Materials/GrabOverlay).")]
        public Material overlayMaterial;

        [Header("Hanging from the hand")]
        [Tooltip("Where it is held: this far down from the top of the model (share of its height) = the head.")]
        [Range(0f, 0.5f)] public float headDepth = 0.12f;
        [Tooltip("How strongly gravity pulls the hanging body back down (share of real gravity at hand size). Lower = floppier.")]
        public float swingGravity = 0.35f;
        [Tooltip("How quickly the swinging calms down. Higher = stiffer.")]
        public float swingDamping = 5f;
        [Tooltip("Furthest the body swings away from hanging straight down (degrees).")]
        [Range(0f, 80f)] public float maxSwing = 45f;

        [Header("Escape (boss)")]
        [Tooltip("Breaks free after this many seconds of being held (0 = never).")]
        public float escapeAfter = 0f;
        [Tooltip("Seconds the drop back to the ground takes after breaking free.")]
        public float escapeDropTime = 0.25f;

        [Header("Throw")]
        [Tooltip("Thrown speed = swing speed x this.")]
        public float throwMultiplier = 1f;
        [Tooltip("Fastest it can be thrown (world units/s). 80 with 5x gravity lands about one map radius away.")]
        public float maxThrowSpeed = 80f;
        [Tooltip("Gravity while flying, x normal. The player is giant, so normal gravity looks like slow motion.")]
        public float gravityMultiplier = 5f;

        [Header("Landing")]
        [Tooltip("Falls at least this far (world m) before landing = dies. Lower = lands on its feet and walks on.")]
        public float killHeight = 10f;
        [Tooltip("Hits something at least this fast (world m/s) = dies, however low (a hard throw). 0 = the speed of a fall from killHeight.")]
        public float killSpeed = 0f;
        [Tooltip("맵 안에 세게 떨어지기를 이만큼 해야 죽음 (보스 3). 그 전에는 넘어졌다 일어나서 다시 걸음. 맵 밖으로 던지면 바로 사라짐")]
        [Min(1)] public int fallsToKill = 1;

        [Header("Hand bumps (A 추가)")]
        [Tooltip("들고 있는 외계인이 다른 손바닥에 닿으면 손에서 놓여 그 손에 부딪혀 떨어짐 (올려놓기)")]
        public bool dropOnOtherHand = true;
        [Tooltip("날아가는 외계인을 손으로 치면: 손 속도 x 이만큼으로 튕겨 나감 (0 = 그냥 부딪히기만)")]
        public float handHitMultiplier = 1.2f;
        [Tooltip("이 속도(실제 m/s)보다 느리게 닿으면 치기가 아니라 그냥 받치기 (손 위에 얹힘)")]
        public float handHitMinSpeed = 0.4f;

        [Header("Off the map")]
        [Tooltip("Seconds it takes to shrink away after leaving the map.")]
        public float vanishTime = 1.2f;

        enum State { Walking, Held, Escaping, Flying, Vanishing, GettingUp }

        static readonly int IsGrabbedId = Animator.StringToHash("IsGrabbed");
        static readonly int FallId = Animator.StringToHash("Fall");

        GrabAdapter _grab;
        Health _health;
        Rigidbody _rb;
        Animator _anim;
        EnemyAI _ai;
        bool _hasGrab, _hasFall;
        State _state;
        GrabHand _hand;
        Transform _source;
        float _flyStart, _vanishStart, _heldStart, _escapeStart;
        Vector3 _vanishScale, _escapeFrom, _escapeTo;
        readonly Queue<(float t, Vector3 p)> _trail = new Queue<(float, Vector3)>();
        readonly List<Renderer> _renderers = new List<Renderer>();
        GrabOverlay _overlay;   // same meshes again, drawn over the body in the layer colour
        bool _hovered;
        float _peakY, _stillSince;   // flying: highest point (fall height), resting without moving
        float _getUpTime = 1.2f, _getUpEnd;   // length of the FallGetUp animation
        int _handContacts;   // touching a hand (HandBodies) right now
        Collider[] _cols;

        // hanging: head (local, unscaled) held at the hand; the body is a point mass on a stick below it
        Vector3 _headLocal;
        float _bodyLength;
        Vector3 _body, _bodyPrev;
        float _yawOffset;

        public bool IsHeld => _state == State.Held;
        public bool IsAirborne => _state == State.Flying || _state == State.Vanishing;

        void Awake()
        {
            _health = GetComponent<Health>();
            _ai = GetComponent<EnemyAI>();
            _grab = GetComponent<GrabAdapter>();
            if (!_grab) { Debug.LogError($"{name}: EnemyGrab needs a GrabAdapter (e.g. XRIGrabAdapter).", this); enabled = false; return; }
            if (rightHandOnly) _grab.SetRightHandOnly(true);
            _grab.SetNearOnly(true);   // by hand only: the ray (kept for the drawer) passes over enemies
            _grab.SetPinchOnly(true);  // and only with a real thumb + index pinch
            _grab.Grabbed += OnGrab;
            _grab.Released += still => { if (still.IsValid) OnGrab(still); else Throw(); };
            _grab.HoverChanged += on => { _hovered = on; RefreshTint(); };
            foreach (var r in GetComponentsInChildren<Renderer>(true))
                if (r is MeshRenderer || r is SkinnedMeshRenderer) _renderers.Add(r);
            _overlay = new GrabOverlay(_renderers, overlayMaterial);

            _rb = GetComponent<Rigidbody>();
            if (!_rb) _rb = gameObject.AddComponent<Rigidbody>();
            _rb.isKinematic = true;   // EnemyAI walks it; physics only while flying
            _rb.useGravity = true;
            _rb.interpolation = RigidbodyInterpolation.None;
            _rb.collisionDetectionMode = CollisionDetectionMode.ContinuousSpeculative;
            _cols = GetComponentsInChildren<Collider>(true);
            HandBodies.Ensure();   // solid palms the alien can bump into

            _anim = GetComponentInChildren<Animator>();
            if (_anim)
                foreach (var p in _anim.parameters)
                {
                    if (p.nameHash == IsGrabbedId) _hasGrab = true;
                    if (p.nameHash == FallId) _hasFall = true;
                }
            if (_anim && _anim.runtimeAnimatorController)
                foreach (var clip in _anim.runtimeAnimatorController.animationClips)
                    if (clip && clip.name.Contains("GetUp")) _getUpTime = clip.length;
        }

        /// <summary>See-through yellow layer while a hand can grab it, see-through blue while held, nothing otherwise.</summary>
        void RefreshTint()
        {
            bool on = _state == State.Held || (_hovered && (_state == State.Walking || OnHand));
            _overlay?.Show(on, _state == State.Held ? heldColor : hoverColor, overlayAlpha);
        }

        void OnGrab(GrabHand hand)
        {
            if (_health.IsDead || _state == State.Vanishing || _state == State.Escaping) return;
            if (_state == State.Flying && !OnHand) return;   // in the air: only when it lies on a hand
            _handContacts = 0;
            if (!hand.isNear) return;   // by hand only (touching it)
            bool wasHeld = _state == State.Held;
            _hand = hand;
            _source = hand.HoldPoint;   // the pinch point
            if (!_source) return;

            if (!wasHeld)
            {
                // the head: top of the model, a little down
                var b = Bounds();
                var head = new Vector3(b.center.x, b.max.y - b.size.y * headDepth, b.center.z);
                _headLocal = transform.InverseTransformPoint(head);
                _bodyLength = Mathf.Max(0.01f, (head - b.center).magnitude);
                _body = _source.position + Vector3.down * _bodyLength;
                _bodyPrev = _body;
                _heldStart = Time.time;
            }
            _yawOffset = Mathf.DeltaAngle(Yaw(_source.rotation), transform.eulerAngles.y);

            _state = State.Held;
            _rb.isKinematic = true;
            if (_ai) _ai.Paused = true;
            if (_hasGrab) _anim.SetBool(IsGrabbedId, true);
            _trail.Clear();
            RefreshTint();
            _grab.Haptic(hand, 0.3f, 0.08f);
        }

        static float Yaw(Quaternion q) { var f = q * Vector3.forward; f.y = 0f; return f.sqrMagnitude < 1e-6f ? 0f : Mathf.Atan2(f.x, f.z) * Mathf.Rad2Deg; }

        Bounds Bounds()
        {
            Bounds b = new Bounds(transform.position, Vector3.zero);
            bool any = false;
            foreach (var r in _renderers)
            {
                if (!r) continue;
                if (any) b.Encapsulate(r.bounds); else { b = r.bounds; any = true; }
            }
            return b;
        }

        /// <summary>Hangs from the hand by the head; the body swings under gravity like a pendulum.</summary>
        void Hang(float dt)
        {
            var pivot = _source.position;
            float scale = HandRigInput.Current ? Mathf.Max(0.01f, HandRigInput.Current.Rig.lossyScale.x) : 1f;
            var g = Vector3.down * (9.81f * scale * swingGravity);

            // Verlet step of the body point, then keep it on its stick below the head
            var vel = (_body - _bodyPrev) * Mathf.Exp(-swingDamping * dt);
            _bodyPrev = _body;
            _body += vel + g * (dt * dt);
            var dir = _body - pivot;
            if (dir.sqrMagnitude < 1e-8f) dir = Vector3.down;
            dir.Normalize();
            float ang = Vector3.Angle(Vector3.down, dir);
            if (ang > maxSwing) dir = Vector3.Slerp(Vector3.down, dir, maxSwing / ang);
            _body = pivot + dir * _bodyLength;

            // upright body tilted toward the swing, facing where the hand turns it
            var yaw = Quaternion.Euler(0f, Yaw(_source.rotation) + _yawOffset, 0f);
            var rot = Quaternion.FromToRotation(Vector3.down, dir) * yaw;
            var headOffset = rot * Vector3.Scale(_headLocal, transform.lossyScale);
            transform.SetPositionAndRotation(pivot - headOffset, rot);
        }

        void Throw()
        {
            if (_state != State.Held) return;
            var v = SwingVelocity() * throwMultiplier;
            if (v.magnitude > maxThrowSpeed) v = v.normalized * maxThrowSpeed;

            int heldSide = (int)_hand.side;
            _grab.Haptic(_hand, Mathf.Lerp(0.2f, 1f, v.magnitude / maxThrowSpeed), 0.12f);
            _source = null;
            _hand = default;
            _state = State.Flying;
            _flyStart = Time.time;
            RefreshTint();
            // physics still has the pose from before it was picked up: start from where it is now
            _rb.position = transform.position;
            _rb.rotation = transform.rotation;
            Physics.SyncTransforms();
            _rb.isKinematic = false;
            _rb.interpolation = RigidbodyInterpolation.Interpolate;
            _rb.linearVelocity = v;
            _rb.angularVelocity = Random.insideUnitSphere * Mathf.Min(10f, v.magnitude * 0.4f);
            _peakY = transform.position.y;
            _stillSince = -1f;
            _handContacts = 0;
            HandBodies.IgnoreBriefly(_cols, 0.3f, heldSide);   // leaves the hand it was in without bumping it (the other hand can still hit it)
        }

        /// <summary>(A 추가) Held one touched the other palm: let go there, physics takes over (rests on it / rolls off).</summary>
        void DropOnHand()
        {
            var hand = _hand;
            Throw();                // state becomes Flying first: the release below does nothing more
            _grab.ForceRelease();
            _grab.Haptic(hand, 0.25f, 0.06f);
        }

        bool OnHand => _state == State.Flying && _handContacts > 0;

        float KillSpeed => killSpeed > 0f ? killSpeed : Mathf.Sqrt(2f * Physics.gravity.magnitude * Mathf.Max(1f, gravityMultiplier) * killHeight);

        /// <summary>Landed softly (low drop): stands up where it is and walks on.</summary>
        void Land()
        {
            _handContacts = 0;
            _rb.linearVelocity = Vector3.zero;
            _rb.angularVelocity = Vector3.zero;
            _rb.isKinematic = true;
            _rb.interpolation = RigidbodyInterpolation.None;
            var p = GameWorld.TryGroundPoint(transform.position, out var g) ? g : transform.position;
            transform.SetPositionAndRotation(p, Quaternion.Euler(0f, transform.eulerAngles.y, 0f));
            if (_hasGrab) _anim.SetBool(IsGrabbedId, false);
            if (_hasFall)
            {
                // falls over and gets back up (FallGetUp), then walks on
                _anim.SetTrigger(FallId);
                _state = State.GettingUp;
                _getUpEnd = Time.time + _getUpTime;
            }
            else GetUp();
            RefreshTint();
        }

        void GetUp()
        {
            _state = State.Walking;
            if (_ai) _ai.Paused = false;   // back on the NavMesh, picks a target again
            RefreshTint();
        }

        int _hardFalls;

        void Die()
        {
            // tough ones (boss) take several hard falls: until then it gets back up
            if (++_hardFalls < fallsToKill)
            {
                var flash = GetComponent<HitFlash>();
                if (flash) flash.Flash();
                Land();
                return;
            }
            if (_hasFall) _anim.SetTrigger(FallId);
            _health.TakeDamage(_health.Max * 10f, gameObject);
        }

        /// <summary>Boss: wriggles out of the hand and drops back onto the ground, then walks on.</summary>
        void Escape()
        {
            var hand = _hand;
            _state = State.Escaping;   // set first: the release that follows must not throw it
            _source = null;
            _hand = default;
            _grab.ForceRelease();
            _grab.Haptic(hand, 0.8f, 0.15f);
            _escapeStart = Time.time;
            _escapeFrom = transform.position;
            _escapeTo = GameWorld.TryGroundPoint(transform.position, out var g) ? g : transform.position;
            RefreshTint();
        }

        void FinishEscape()
        {
            transform.SetPositionAndRotation(_escapeTo, Quaternion.Euler(0f, transform.eulerAngles.y, 0f));
            _state = State.Walking;
            if (_hasGrab) _anim.SetBool(IsGrabbedId, false);
            if (_ai) _ai.Paused = false;   // back on the NavMesh
            RefreshTint();
        }

        Vector3 SwingVelocity()
        {
            if (_trail.Count < 2) return Vector3.zero;
            (float t, Vector3 p) first = default, last = default;
            bool any = false;
            foreach (var s in _trail) { if (!any) { first = s; any = true; } last = s; }
            float dt = last.t - first.t;
            return dt > 1e-4f ? (last.p - first.p) / dt : Vector3.zero;
        }

        void FixedUpdate()
        {
            if (IsAirborne && gravityMultiplier > 1f)
                _rb.AddForce(Physics.gravity * (gravityMultiplier - 1f), ForceMode.Acceleration);
        }

        void LateUpdate()
        {
            switch (_state)
            {
                case State.Held:
                    if (!_source) { Throw(); return; }
                    if (escapeAfter > 0f && Time.time - _heldStart >= escapeAfter) { Escape(); return; }
                    Hang(Mathf.Min(Time.deltaTime, 0.05f));
                    // (A 추가) put onto / bumped into the other hand: it comes out of the holding hand
                    if (dropOnOtherHand && Time.time - _heldStart > 0.15f &&
                        HandBodies.Touches(_cols, _hand.side == HandSide.Left ? HandSide.Right : HandSide.Left)) { DropOnHand(); return; }
                    // last ~0.1 s of movement of the hand = the swing
                    _trail.Enqueue((Time.time, _source.position));
                    while (_trail.Count > 2 && Time.time - _trail.Peek().t > 0.1f) _trail.Dequeue();
                    break;

                case State.Escaping:
                {
                    float k = Mathf.Clamp01((Time.time - _escapeStart) / Mathf.Max(0.01f, escapeDropTime));
                    transform.position = Vector3.Lerp(_escapeFrom, _escapeTo, k * k);
                    transform.rotation = Quaternion.Slerp(transform.rotation, Quaternion.Euler(0f, transform.eulerAngles.y, 0f), k);
                    if (k >= 1f) FinishEscape();
                    break;
                }

                case State.Flying:
                    // nothing under it any more = it left the map
                    if (!GameWorld.TryGroundPoint(transform.position, out var ground)) { StartVanish(); break; }
                    // lying on a hand: just physics; the fall height counts from the hand once it drops off
                    if (_handContacts > 0) { _peakY = transform.position.y; _stillSince = -1f; break; }
                    _peakY = Mathf.Max(_peakY, transform.position.y);
                    // put down gently (no hit, or came to rest on something): stands up and walks on
                    if (Time.time - _flyStart > 0.15f && _rb.linearVelocity.magnitude < 0.5f)
                    {
                        if (_stillSince < 0f) _stillSince = Time.time;
                        else if (Time.time - _stillSince > 0.3f)
                        {
                            if (_peakY - ground.y >= killHeight) Die(); else Land();
                        }
                    }
                    else _stillSince = -1f;
                    break;

                case State.GettingUp:
                    if (Time.time >= _getUpEnd) GetUp();
                    break;

                case State.Vanishing:
                    float v = 1f - (Time.time - _vanishStart) / Mathf.Max(0.01f, vanishTime);
                    if (v <= 0f) { Destroy(gameObject); return; }
                    transform.localScale = _vanishScale * v;
                    break;
            }
        }

        void OnCollisionEnter(Collision c)
        {
            if (_state != State.Flying) return;
            if (HandBodies.IsHand(c.collider))
            {
                _handContacts++;
                HitByHand(c.collider);   // (A 추가) swatted: flies off with the hand's speed
                RefreshTint();
                return;
            }
            if (Time.time - _flyStart < 0.05f) return;
            if (c.collider.GetComponentInParent<EnemyGrab>() == this) return;
            if (c.collider.GetComponentInParent<EnemyGrab>()) return;   // bumped another alien: keeps falling
            // hit the map (ground, a house, a rock...): a long fall or a hard throw kills it, a low drop it lands from
            float fell = _peakY - transform.position.y;
            if (fell >= killHeight || c.relativeVelocity.magnitude >= KillSpeed) Die();
            else Land();
        }

        /// <summary>(A 추가) A palm moving fast into it knocks it away (a slow one just catches it).</summary>
        void HitByHand(Collider palm)
        {
            if (handHitMultiplier <= 0f || _rb.isKinematic) return;
            var hv = HandBodies.VelocityOf(palm);
            float scale = HandRigInput.Current ? Mathf.Max(0.01f, HandRigInput.Current.TrackingSpace.lossyScale.x) : 1f;
            if (hv.magnitude / scale < handHitMinSpeed) return;
            var v = hv * handHitMultiplier;
            if (Vector3.Dot(v, _rb.linearVelocity) < v.sqrMagnitude) _rb.linearVelocity = v;   // the hand wins over its own flight
            if (_rb.linearVelocity.magnitude > maxThrowSpeed) _rb.linearVelocity = _rb.linearVelocity.normalized * maxThrowSpeed;
            _rb.angularVelocity = Random.insideUnitSphere * Mathf.Min(10f, v.magnitude * 0.4f);
            _peakY = transform.position.y;   // the fall counts from where it was hit
            _flyStart = Time.time;
            _handContacts = 0;                 // knocked away, not lying on the hand
            HandBodies.IgnoreBriefly(_cols, 0.15f);   // don't get dragged along by the palm
        }

        void OnCollisionExit(Collision c)
        {
            if (HandBodies.IsHand(c.collider) && _handContacts > 0) { _handContacts--; RefreshTint(); }
        }

        void StartVanish()
        {
            _hovered = false;
            _state = State.Vanishing;
            _vanishStart = Time.time;
            _vanishScale = transform.localScale;
            foreach (var col in GetComponentsInChildren<Collider>()) col.enabled = false;   // keeps falling, hits nothing
        }

        // ---- for testing without a headset (mouse / editor scripts) ----
        public void SimulateGrab(Transform hold) => OnGrab(new GrabHand { side = HandSide.Right, rayOrigin = hold, hold = hold, isNear = true });
        public void SimulateRelease() => Throw();
    }
}
