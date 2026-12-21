using System.Collections.Generic;
using Unity.XR.CoreUtils;
using UnityEngine;
using UnityEngine.XR.Hands;
using UnityEngine.XR.Interaction.Toolkit.Interactors;

namespace HandsOffMyPlanet.VR
{
    /// <summary>HandRigInput for the Unity XRI rig (XR Origin + XR Hands).</summary>
    public class XRIHandRigInput : HandRigInput
    {
        [SerializeField] XROrigin origin;
        [Tooltip("Interactors under these count for 'hand busy' (hovering/holding something).")]
        [SerializeField] Transform leftHandRoot;
        [SerializeField] Transform rightHandRoot;
        [SerializeField] Transform leftController;
        [SerializeField] Transform rightController;

        XRHandSubsystem _hands;
        readonly List<XRHandSubsystem> _found = new List<XRHandSubsystem>();
        XRBaseInteractor[][] _interactors;

        void Awake()
        {
            if (!origin) origin = GetComponentInParent<XROrigin>();
            if (origin)
                foreach (var t in origin.GetComponentsInChildren<Transform>(true))
                {
                    if (!leftController && t.name == "Left Controller") leftController = t;
                    if (!rightController && t.name == "Right Controller") rightController = t;
                }
            _interactors = new[] { Collect(leftHandRoot, leftController), Collect(rightHandRoot, rightController) };
        }

        static XRBaseInteractor[] Collect(Transform hand, Transform controller)
        {
            var list = new List<XRBaseInteractor>();
            if (hand) list.AddRange(hand.GetComponentsInChildren<XRBaseInteractor>(true));
            if (controller) list.AddRange(controller.GetComponentsInChildren<XRBaseInteractor>(true));
            return list.ToArray();
        }

        public override Transform Rig => origin ? origin.transform : transform;
        public override Transform Head => origin && origin.Camera ? origin.Camera.transform : Rig;
        public override Transform TrackingSpace =>
            origin && origin.CameraFloorOffsetObject ? origin.CameraFloorOffsetObject.transform : Rig;

        XRHandSubsystem Hands
        {
            get
            {
                if (_hands != null && _hands.running) return _hands;
                _hands = null;
                SubsystemManager.GetSubsystems(_found);
                foreach (var s in _found) if (s.running) { _hands = s; break; }
                return _hands;
            }
        }

        bool TryHand(HandSide side, out XRHand hand)
        {
            hand = default;
            var h = Hands;
            if (h == null) return false;
            hand = side == HandSide.Left ? h.leftHand : h.rightHand;
            return hand.isTracked;
        }

        public override bool IsHandTracked(HandSide side) => TryHand(side, out _);

        public override bool TryGetJoint(HandSide side, HandJoint joint, out Vector3 position)
        {
            position = default;
            if (!TryHand(side, out var hand)) return false;
            if (!hand.GetJoint((XRHandJointID)(int)joint).TryGetPose(out var pose)) return false;
            position = pose.position;   // XR Hands poses are already in tracking (camera floor offset) space
            return true;
        }

        public override bool IsHandBusy(HandSide side)
        {
            foreach (var it in _interactors[(int)side])
                if (it && it.isActiveAndEnabled && (it.hasSelection || it.hasHover)) return true;
            return false;
        }

        public override bool TryGetController(HandSide side, out Vector3 position)
        {
            var c = side == HandSide.Left ? leftController : rightController;
            position = default;
            if (!c || !c.gameObject.activeInHierarchy) return false;
            position = TrackingSpace.InverseTransformPoint(c.position);
            return true;
        }

        public override bool TryGetControllerForward(HandSide side, out Vector3 forward)
        {
            var c = side == HandSide.Left ? leftController : rightController;
            forward = default;
            if (!c || !c.gameObject.activeInHierarchy) return false;
            forward = TrackingSpace.InverseTransformDirection(c.forward);
            return true;
        }
    }
}
