using System.Collections;
using System.Collections.Generic;
using UnityEngine;
using UnityEngine.XR;

namespace HandsOffMyPlanet.VR
{
    /// <summary>
    /// Makes play start from exactly the view set up in the editor.
    /// With a headset the eyes are wherever the player's real head is (height, spot in the room, facing),
    /// times the rig scale, so the start view drifts from the editor one. This remembers the camera pose
    /// as saved in the scene and, once the headset tracks, moves/turns the whole rig so the eyes land there.
    /// The rig is levelled first (a tilted rig tilts the whole world in a headset): to see the editor view,
    /// the player looks down as the editor camera did.
    /// The tool drawer is then put in front of where the player is actually looking, a little below the eyes.
    /// Also re-applied when the player recenters the headset. Put it on the player rig (XR Origin).
    /// </summary>
    [DefaultExecutionOrder(-1000)]   // remember the pose before the XR rig changes anything
    public class StartViewAnchor : MonoBehaviour
    {
        [Tooltip("Eyes (camera). Empty = the rig input's head / main camera.")]
        [SerializeField] Transform head;
        [Tooltip("Also put the eyes at the editor height (off = keep the player's real head height).")]
        [SerializeField] bool matchHeight = true;
        [Tooltip("Turn the rig so the player starts facing the editor camera's direction.")]
        [SerializeField] bool matchFacing = true;

        [Header("Tool drawer in view")]
        [Tooltip("Drawer put in front of the player's eyes on start/recenter. Empty = the child named ToolDrawer.")]
        [SerializeField] Transform drawer;
        [Tooltip("How far in front of the eyes (real metres; times the rig scale).")]
        [SerializeField] float drawerDistance = 0.6f;
        [Tooltip("How far below the eyes (real metres; times the rig scale).")]
        [SerializeField] float drawerBelowEyes = 0.2f;
        [Tooltip("How far to the side (real metres, + = right).")]
        [SerializeField] float drawerSide = 0f;

        Vector3 _eyePos;
        float _eyeYaw;
        bool _pending;
        bool _subscribed;
        readonly List<XRInputSubsystem> _subsystems = new List<XRInputSubsystem>();

        void Awake()
        {
            if (!head)
            {
                var input = GetComponent<HandRigInput>();
                head = input ? input.Head : (Camera.main ? Camera.main.transform : null);
            }
            if (!head) { enabled = false; return; }
            _eyePos = head.position;
            _eyeYaw = Yaw(head.forward);
            if (!drawer) drawer = transform.Find("ToolDrawer");
        }

        IEnumerator Start()
        {
            // 헤드셋을 늦게 써도 맞도록, 시간 제한 없이 추적이 처음 잡힐 때까지 기다린다 (B 수정)
            while (!HeadTracked()) { TrySubscribe(); yield return null; }
            TrySubscribe();
            yield return null;   // let the first tracked pose land on the camera
            Apply();
        }

        // XR 장치가 늦게 준비돼도 재정렬 신호를 받도록, 연결될 때까지 다시 시도한다 (B 수정)
        void TrySubscribe()
        {
            if (_subscribed) return;
            SubsystemManager.GetSubsystems(_subsystems);
            if (_subsystems.Count == 0) return;
            foreach (var s in _subsystems) s.trackingOriginUpdated += OnRecenter;
            _subscribed = true;
        }

        void OnDestroy()
        {
            if (!_subscribed) return;
            foreach (var s in _subsystems) if (s != null) s.trackingOriginUpdated -= OnRecenter;
        }

        void OnRecenter(XRInputSubsystem _) => _pending = true;

        void LateUpdate()
        {
            TrySubscribe();
            if (!_pending) return;
            _pending = false;
            Apply();
        }

        static float Yaw(Vector3 f) { f.y = 0f; return f.sqrMagnitude < 1e-6f ? 0f : Mathf.Atan2(f.x, f.z) * Mathf.Rad2Deg; }

        static bool HeadTracked()
        {
            var d = InputDevices.GetDeviceAtXRNode(XRNode.CenterEye);
            if (!d.isValid) d = InputDevices.GetDeviceAtXRNode(XRNode.Head);
            return d.isValid && d.TryGetFeatureValue(CommonUsages.isTracked, out var tracked) && tracked;
        }

        /// <summary>Levels the rig, puts the eyes at the remembered editor pose, then the drawer in front of them.</summary>
        public void Apply()
        {
            if (!head) return;
            // a headset gives the head's own tilt: the rig itself must be level, or the whole world looks tilted
            transform.rotation = Quaternion.Euler(0f, transform.eulerAngles.y, 0f);
            if (matchFacing)
            {
                float delta = Mathf.DeltaAngle(Yaw(head.forward), _eyeYaw);
                transform.RotateAround(head.position, Vector3.up, delta);
            }
            var offset = _eyePos - head.position;
            if (!matchHeight) offset.y = 0f;
            transform.position += offset;
            PlaceDrawer();
        }

        /// <summary>Puts the drawer in front of where the player looks (sideways only), below the eyes, facing them.</summary>
        public void PlaceDrawer()
        {
            if (!drawer || !head) return;
            float s = transform.lossyScale.x;
            var yaw = Quaternion.Euler(0f, Yaw(head.forward), 0f);
            var pos = head.position + yaw * new Vector3(drawerSide, -drawerBelowEyes, drawerDistance) * s;
            // front faces the eyes, tipped back so it is looked at straight on
            var toEye = head.position - pos;
            var face = Quaternion.LookRotation(-toEye, Vector3.up);
            drawer.SetPositionAndRotation(pos, face);
        }
    }
}
