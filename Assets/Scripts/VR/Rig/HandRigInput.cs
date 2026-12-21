using UnityEngine;

namespace HandsOffMyPlanet.VR
{
    public enum HandSide { Left = 0, Right = 1 }

    /// <summary>
    /// Hand joints (same order and numbers as OpenXR / XR Hands' XRHandJointID, so the XRI version can cast).
    /// </summary>
    public enum HandJoint
    {
        Wrist = 1, Palm,
        ThumbMetacarpal, ThumbProximal, ThumbDistal, ThumbTip,
        IndexMetacarpal, IndexProximal, IndexIntermediate, IndexDistal, IndexTip,
        MiddleMetacarpal, MiddleProximal, MiddleIntermediate, MiddleDistal, MiddleTip,
        RingMetacarpal, RingProximal, RingIntermediate, RingDistal, RingTip,
        LittleMetacarpal, LittleProximal, LittleIntermediate, LittleDistal, LittleTip,
    }

    /// <summary>
    /// Everything the game reads from the player rig, independent of the XR toolkit.
    /// Put ONE implementation on the player rig: XRIHandRigInput (Unity XRI + XR Hands) now,
    /// a Meta Interaction SDK version once the team's Meta rig is in.
    /// </summary>
    public abstract class HandRigInput : MonoBehaviour
    {
        /// <summary>The active rig input in the scene.</summary>
        public static HandRigInput Current { get; private set; }

        protected virtual void OnEnable() => Current = this;
        protected virtual void OnDisable() { if (Current == this) Current = null; }

        /// <summary>Root that is moved / scaled / turned to move and zoom the map.</summary>
        public abstract Transform Rig { get; }
        /// <summary>The player's eyes (center eye camera).</summary>
        public abstract Transform Head { get; }
        /// <summary>Joint and controller positions are given local to this transform (real meters).</summary>
        public abstract Transform TrackingSpace { get; }

        public abstract bool IsHandTracked(HandSide side);
        /// <summary>Joint position in tracking space.</summary>
        public abstract bool TryGetJoint(HandSide side, HandJoint joint, out Vector3 position);
        /// <summary>True while the hand / controller is hovering or holding something grabbable.</summary>
        public abstract bool IsHandBusy(HandSide side);
        /// <summary>Controller position in tracking space; false when the controller isn't in use.</summary>
        public abstract bool TryGetController(HandSide side, out Vector3 position);
        /// <summary>Controller forward direction in tracking space; false when the controller isn't in use.</summary>
        public virtual bool TryGetControllerForward(HandSide side, out Vector3 forward) { forward = default; return false; }
    }
}
