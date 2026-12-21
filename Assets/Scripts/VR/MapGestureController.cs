using HandsOffMyPlanet.Gameplay;
using UnityEngine;
using UnityEngine.InputSystem;

namespace HandsOffMyPlanet.VR
{
    /// <summary>
    /// The map is a round table top the god spins like a turntable (no zoom, no moving).
    /// The world itself never moves: the player rig turns around the map center instead,
    /// so physics and enemies are unaffected. The sky and the sun turn along with the rig,
    /// so to the player only the map turns.
    ///
    ///   pinch (or grip) the EDGE of the map and drag it around : the map turns with your hand
    ///   let go while moving                                    : it keeps spinning and slows down
    ///                                                            (faster flick = longer spin)
    ///   grab it again                                          : stops the spin
    /// Either hand works; a pinch that starts on something grabbable (drawer cell, turret, enemy)
    /// is left to that grab.
    /// </summary>
    public class MapGestureController : MonoBehaviour
    {
        [Tooltip("Rig input (XRIHandRigInput). Empty = found on this object / the active one.")]
        [SerializeField] HandRigInput input;

        [Header("Map (empty = taken from the terrain, Map/Terrain)")]
        [SerializeField] bool autoFromGround = true;
        [SerializeField] Vector3 mapCenter = new Vector3(4f, 0f, 6f);
        [SerializeField] float mapRadius = 60f;

        [Header("Edge grab")]
        [Tooltip("Pinch must be at least this far out (share of the radius) to grab the edge.")]
        [SerializeField] float edgeInner = 0.85f;
        [Tooltip("...and at most this far out (share of the radius) - a bit beyond the rim still counts.")]
        [SerializeField] float edgeOuter = 1.15f;
        [Tooltip("How far above/below the map surface the pinch may be (real meters).")]
        [SerializeField] float edgeHeight = 0.12f;

        [Header("Pinch")]
        [Tooltip("Thumb-index tip distance (m) that starts a pinch.")]
        [SerializeField] float pinchStart = 0.02f;
        [Tooltip("Thumb-index tip distance (m) that ends a pinch.")]
        [SerializeField] float pinchEnd = 0.035f;
        [Tooltip("Hand smoothing: higher = follows faster, lower = steadier.")]
        [SerializeField] float handSmoothing = 25f;

        [Header("Spin (inertia)")]
        [Tooltip("How quickly a released spin slows down. Lower = spins longer.")]
        [SerializeField] float spinDamping = 1.2f;
        [Tooltip("Fastest spin (degrees per second).")]
        [SerializeField] float maxSpin = 540f;
        [Tooltip("Spin multiplier on release: 1 = exactly the hand's speed.")]
        [SerializeField] float flickStrength = 1f;

        [Header("Rim glow (edge reacts to the hand)")]
        [Tooltip("Show a glowing rim on the map edge: soft when a hand can grab it, bright while turning.")]
        [SerializeField] bool rimGlow = true;
        [SerializeField] Color rimReadyColor = new Color(1f, 0.85f, 0.3f, 0.45f);
        [SerializeField] Color rimGrabColor = new Color(1f, 0.75f, 0.15f, 1f);
        [Tooltip("Rim thickness in real meters.")]
        [SerializeField] float rimWidth = 0.012f;

        [Header("Only the map turns")]
        [Tooltip("Turn the sky with the rig so it looks still: only the map seems to turn.")]
        [SerializeField] bool keepSkyStill = true;
        [Tooltip("Turn the sun (directional light) with the rig too, so it stays put around the player and the map turns under it.")]
        [SerializeField] bool keepSunStill = true;

        [Header("Debug (read-only)")]
        [SerializeField] string gestureDebug;
        [SerializeField] float spinSpeed;

        InputAction _leftGrip, _rightGrip;

        readonly bool[] _pinching = new bool[2];
        readonly Vector3[] _raw = new Vector3[2];
        readonly Vector3[] _smooth = new Vector3[2];
        int _grabHand = -1;          // hand holding the edge, -1 = none
        float _lastAngle;            // hand angle around the center last frame (rig-local, degrees)
        float _spin;                 // degrees per second (map turning, positive = clockwise from above)

        HandRigInput In
        {
            get
            {
                if (input) return input;
                input = GetComponent<HandRigInput>();
                if (!input) input = HandRigInput.Current;
                return input;
            }
        }
        Transform Rig => In.Rig;

        void Awake()
        {
            _leftGrip = new InputAction("MapGrabLeft", InputActionType.Value, expectedControlType: "Axis");
            _leftGrip.AddBinding("<XRController>{LeftHand}/{Grip}");
            _rightGrip = new InputAction("MapGrabRight", InputActionType.Value, expectedControlType: "Axis");
            _rightGrip.AddBinding("<XRController>{RightHand}/{Grip}");
        }

        void Start()
        {
            if (autoFromGround && GameWorld.HasMap)
            {
                mapCenter = GameWorld.MapCenter;
                mapRadius = GameWorld.MapRadius;
            }
        }

        InputAction[] Actions => new[] { _leftGrip, _rightGrip };
        void OnEnable() { foreach (var a in Actions) a.Enable(); }
        void OnDisable() { foreach (var a in Actions) a.Disable(); }
        void OnDestroy() { foreach (var a in Actions) a.Dispose(); OnDisableSky(); }

        void Update()
        {
            if (!In) return;
            float dt = Time.unscaledDeltaTime;
            UpdatePinches(dt);

            if (_grabHand >= 0) DragEdge(dt);
            else if (Mathf.Abs(_spin) > 0.5f)
            {
                TurnMap(_spin * dt);
                _spin *= Mathf.Exp(-spinDamping * dt);
            }
            else _spin = 0f;

            UpdateRim(dt);
            spinSpeed = _spin;
            gestureDebug = _grabHand >= 0 ? (_grabHand == 0 ? "left hand on the edge" : "right hand on the edge")
                         : Mathf.Abs(_spin) > 0.5f ? "spinning" : "-";
        }

        void UpdatePinches(float dt)
        {
            float a = 1f - Mathf.Exp(-handSmoothing * dt);
            for (int i = 0; i < 2; i++)
            {
                var side = (HandSide)i;
                bool tracked = false;
                float gap = float.MaxValue;
                if (In.TryGetJoint(side, HandJoint.ThumbTip, out var thumb) &&
                    In.TryGetJoint(side, HandJoint.IndexTip, out var index))
                {
                    tracked = true;
                    gap = Vector3.Distance(thumb, index);
                    _raw[i] = (thumb + index) * 0.5f;
                }
                bool gripGrab = false;
                if (In.TryGetController(side, out var ctrl))
                {
                    float grip = (i == 0 ? _leftGrip : _rightGrip).ReadValue<float>();
                    gripGrab = _pinching[i] ? grip > 0.3f : grip > 0.6f;
                    if (gripGrab) { tracked = true; gap = 0f; _raw[i] = ctrl; }
                }

                bool was = _pinching[i];
                bool now = tracked && (gripGrab || (was ? gap < pinchEnd : gap < pinchStart));
                _pinching[i] = now;

                if (now && !was)
                {
                    _smooth[i] = _raw[i];
                    // grab the edge (only one hand at a time, not when the pinch is on an item)
                    if (_grabHand < 0 && !In.IsHandBusy(side) && OnEdge(i))
                    {
                        _grabHand = i;
                        _lastAngle = HandAngle(i);
                        _spin = 0f;   // catching it stops the spin
                    }
                }
                else if (now) _smooth[i] = Vector3.Lerp(_smooth[i], _raw[i], a);

                if (!now && _grabHand == i) _grabHand = -1;   // let go: keeps _spin = inertia
            }
        }

        bool OnEdge(int i) => OnEdgePoint(HandWorld(i));

        bool OnEdgePoint(Vector3 p)
        {
            var flat = new Vector2(p.x - mapCenter.x, p.z - mapCenter.z).magnitude;
            float realHeight = Mathf.Abs(p.y - mapCenter.y) / Mathf.Max(0.01f, Rig.lossyScale.x);
            return flat >= mapRadius * edgeInner && flat <= mapRadius * edgeOuter && realHeight <= edgeHeight;
        }

        void DragEdge(float dt)
        {
            float angle = HandAngle(_grabHand);
            float delta = Mathf.DeltaAngle(_lastAngle, angle);
            _lastAngle = angle;
            TurnMap(delta);
            // remember how fast it is turning, for the spin after letting go
            float v = dt > 1e-5f ? delta / dt * flickStrength : 0f;
            _spin = Mathf.Clamp(Mathf.Lerp(_spin, v, 1f - Mathf.Exp(-12f * dt)), -maxSpin, maxSpin);
        }

        /// <summary>Hand angle around the map center, measured in the rig's own frame (so turning the rig doesn't change it).</summary>
        float HandAngle(int i)
        {
            var c = Rig.InverseTransformPoint(mapCenter);
            var h = Rig.InverseTransformPoint(HandWorld(i));
            var d = h - c;
            return Mathf.Atan2(d.x, d.z) * Mathf.Rad2Deg;
        }

        Vector3 HandWorld(int i) => In.TrackingSpace.TransformPoint(_smooth[i]);

        /// <summary>Turn the map by degrees (positive = clockwise seen from above) = turn the rig the other way.
        /// The sky and the sun turn along with the rig, so to the player only the map turns.</summary>
        void TurnMap(float degrees)
        {
            if (Mathf.Abs(degrees) < 1e-5f) return;
            Rig.RotateAround(mapCenter, Vector3.up, -degrees);

            if (keepSkyStill && Sky)
            {
                // skybox _Rotation turns the sky by -angle around Y (Unity's sense), i.e. +degrees here = same as the rig
                _skyRotation = Mathf.Repeat(_skyRotation + degrees, 360f);
                _sky.SetFloat(SkyRotationId, _skyRotation);
            }
            if (keepSunStill && RenderSettings.sun)
                RenderSettings.sun.transform.RotateAround(RenderSettings.sun.transform.position, Vector3.up, -degrees);
        }

        static readonly int SkyRotationId = Shader.PropertyToID("_Rotation");
        Material _sky, _skyOriginal;
        float _skyRotation;

        /// <summary>A copy of the scene's skybox (the asset itself is never changed) that can be turned.</summary>
        Material Sky
        {
            get
            {
                if (_sky) return _sky;
                var src = RenderSettings.skybox;
                if (!src || !src.HasProperty(SkyRotationId)) return null;
                _skyOriginal = src;
                _sky = new Material(src) { name = src.name + " (turning)" };
                _skyRotation = src.GetFloat(SkyRotationId);
                RenderSettings.skybox = _sky;
                return _sky;
            }
        }

        void OnDisableSky()
        {
            if (_skyOriginal) RenderSettings.skybox = _skyOriginal;
            if (_sky) Destroy(_sky);
            _sky = null;
        }

        // ---------------- rim glow ----------------

        LineRenderer _rim;
        float _rimLevel;   // 0 = hidden, 1 = ready (hand at the edge), 2 = grabbed / spinning

        void BuildRim()
        {
            var go = new GameObject("MapRimGlow");
            go.transform.SetParent(transform.parent, false);   // not under the rig: the rim stays on the map
            _rim = go.AddComponent<LineRenderer>();
            _rim.useWorldSpace = true;
            _rim.loop = true;
            _rim.positionCount = 128;
            _rim.numCornerVertices = 0;
            _rim.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
            _rim.receiveShadows = false;
            _rim.sharedMaterial = new Material(Shader.Find("Sprites/Default"));
            float y = mapCenter.y + 0.15f;
            for (int i = 0; i < _rim.positionCount; i++)
            {
                float a = i * Mathf.PI * 2f / _rim.positionCount;
                _rim.SetPosition(i, new Vector3(mapCenter.x + Mathf.Sin(a) * mapRadius, y, mapCenter.z + Mathf.Cos(a) * mapRadius));
            }
            _rim.enabled = false;
        }

        void UpdateRim(float dt)
        {
            if (!rimGlow) { if (_rim) _rim.enabled = false; return; }
            if (!_rim) BuildRim();

            float target = 0f;
            if (_grabHand >= 0) target = 2f;
            else if (Mathf.Abs(_spin) > 0.5f) target = 1f + Mathf.Clamp01(Mathf.Abs(_spin) / 90f);   // fades as it slows
            else if (HandAtEdge()) target = 1f;
            _rimLevel = Mathf.MoveTowards(_rimLevel, target, dt * 6f);

            _rim.enabled = _rimLevel > 0.01f;
            if (!_rim.enabled) return;
            var c = _rimLevel <= 1f
                ? new Color(rimReadyColor.r, rimReadyColor.g, rimReadyColor.b, rimReadyColor.a * _rimLevel)
                : Color.Lerp(rimReadyColor, rimGrabColor, _rimLevel - 1f);
            _rim.startColor = _rim.endColor = c;
            float w = rimWidth * Rig.lossyScale.x * (_rimLevel > 1f ? Mathf.Lerp(1f, 1.6f, _rimLevel - 1f) : 1f);
            _rim.widthMultiplier = w;
        }

        /// <summary>A free hand (not on an item) is where a pinch would grab the edge.</summary>
        bool HandAtEdge()
        {
            for (int i = 0; i < 2; i++)
            {
                var side = (HandSide)i;
                Vector3 p;
                if (In.TryGetJoint(side, HandJoint.ThumbTip, out var t) && In.TryGetJoint(side, HandJoint.IndexTip, out var ix)) p = (t + ix) * 0.5f;
                else if (!In.TryGetController(side, out p)) continue;
                if (In.IsHandBusy(side)) continue;
                if (OnEdgePoint(In.TrackingSpace.TransformPoint(p))) return true;
            }
            return false;
        }

        // ---- for other systems ----
        public Vector3 MapCenter => mapCenter;
        public float MapRadius => mapRadius;
        public void StopSpin() => _spin = 0f;
    }
}
