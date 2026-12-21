using System;
using UnityEngine;

namespace HandsOffMyPlanet.VR
{
    /// <summary>A hand (or controller) holding something.</summary>
    public struct GrabHand
    {
        public HandSide side;
        /// <summary>Where the hand's ray starts, pointing along its forward.</summary>
        public Transform rayOrigin;
        /// <summary>The point that holds the object (the pinch point for a hand grab).</summary>
        public Transform hold;
        /// <summary>True for a grab by hand (touching it), false for a grab with the ray.</summary>
        public bool isNear;
        /// <summary>Toolkit-specific interactor; only the adapter that made it uses it.</summary>
        public object handle;

        public Transform HoldPoint => hold ? hold : rayOrigin;

        public bool IsValid => rayOrigin != null;
    }

    /// <summary>
    /// "This object can be pinched / gripped", independent of the XR toolkit.
    /// Placeable, FreeGrab and DrawerItemSpawner listen to this instead of XRI directly.
    /// The object is never moved by the toolkit: the listening script moves it.
    /// Put ONE implementation next to them: XRIGrabAdapter now, a Meta version later.
    /// </summary>
    public abstract class GrabAdapter : MonoBehaviour
    {
        /// <summary>A hand started holding this.</summary>
        public event Action<GrabHand> Grabbed;
        /// <summary>A hand let go. The argument is the hand that still holds it (IsValid false = nobody).</summary>
        public event Action<GrabHand> Released;
        /// <summary>Pointed at / no longer pointed at.</summary>
        public event Action<bool> HoverChanged;

        public abstract bool IsHeld { get; }
        public abstract void SetRightHandOnly(bool on);
        /// <summary>false = can't be grabbed or hovered any more (e.g. a turret once it is placed).</summary>
        public virtual void SetGrabbable(bool on) { }
        /// <summary>true = only a hand touching it can hover / grab it, never the ray.</summary>
        public virtual void SetNearOnly(bool on) { }
        /// <summary>true = a tracked hand grabs it only with a real thumb + index pinch (controllers: grip as usual).</summary>
        public virtual void SetPinchOnly(bool on) { }        /// <summary>Makes every hand let go now (Released is raised as usual).</summary>
        public virtual void ForceRelease() { }
        /// <summary>Make <paramref name="hand"/> drop <paramref name="from"/> and hold this instead.</summary>
        public abstract void TakeOver(GrabHand hand, GrabAdapter from);
        /// <summary>Vibrate the controller of that hand (does nothing for tracked hands).</summary>
        public abstract void Haptic(GrabHand hand, float amplitude, float seconds);

        protected void RaiseGrabbed(GrabHand hand) => Grabbed?.Invoke(hand);
        protected void RaiseReleased(GrabHand stillHolding) => Released?.Invoke(stillHolding);
        protected void RaiseHover(bool on) => HoverChanged?.Invoke(on);
    }
}
