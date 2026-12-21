using UnityEngine;
using UnityEngine.XR.Interaction.Toolkit;
using UnityEngine.XR.Interaction.Toolkit.Interactables;
using UnityEngine.XR.Interaction.Toolkit.Interactors;

namespace HandsOffMyPlanet.VR
{
    /// <summary>
    /// GrabAdapter for Unity XRI: needs an XRGrabInteractable or XRSimpleInteractable on the same object.
    /// The hand ray is the XRI far ray (NearFarInteractor curve origin) when there is one.
    /// </summary>
    [DisallowMultipleComponent]
    public class XRIGrabAdapter : GrabAdapter
    {
        XRBaseInteractable _it;
        bool _init;

        XRBaseInteractable Interactable { get { Init(); return _it; } }

        void Awake() => Init();

        void Init()
        {
            if (_init) return;
            _init = true;
            _it = GetComponent<XRBaseInteractable>();
            if (!_it) { Debug.LogError($"{name}: XRIGrabAdapter needs an XRI interactable.", this); return; }

            if (_it is XRGrabInteractable g)
            {
                // our scripts move the object, XRI must not (and never throws it)
                g.trackPosition = false;
                g.trackRotation = false;
                g.throwOnDetach = false;
            }
            _it.selectEntered.AddListener(a => RaiseGrabbed(ToHand(a.interactorObject, _it)));
            _it.selectExited.AddListener(_ =>
                RaiseReleased(_it.isSelected ? ToHand(_it.firstInteractorSelecting, _it) : default));
            _it.hoverEntered.AddListener(_ => RaiseHover(true));
            _it.hoverExited.AddListener(_ => { if (!_it.isHovered) RaiseHover(false); });
        }

        public override bool IsHeld => Interactable && Interactable.isSelected;

        public override void SetRightHandOnly(bool on)
        {
            if (on && Interactable) RightHandOnlyFilter.Apply(Interactable);
        }

        public override void SetGrabbable(bool on)
        {
            if (Interactable) Interactable.enabled = on;
        }

        public override void SetNearOnly(bool on)
        {
            if (on && Interactable) NearOnlyFilter.Apply(Interactable);
        }

        public override void SetPinchOnly(bool on)
        {
            if (on && Interactable) PinchOnlyFilter.Apply(Interactable);
        }
        public override void ForceRelease()
        {
            var it = Interactable;
            if (it && it.isSelected && it.interactionManager)
                it.interactionManager.CancelInteractableSelection((IXRSelectInteractable)it);
        }

        public override void TakeOver(GrabHand hand, GrabAdapter from)
        {
            var interactor = hand.handle as IXRSelectInteractor;
            var it = Interactable;
            if (interactor == null || !it) return;
            var manager = it.interactionManager;
            if (!manager) return;
            if (from is XRIGrabAdapter f && f.Interactable && f.Interactable.interactorsSelecting.Contains(interactor))
                manager.SelectExit(interactor, (IXRSelectInteractable)f.Interactable);
            manager.SelectEnter(interactor, (IXRSelectInteractable)it);
        }

        public override void Haptic(GrabHand hand, float amplitude, float seconds)
        {
            if (hand.handle is XRBaseInputInteractor input) input.SendHapticImpulse(amplitude, seconds);
        }

        static GrabHand ToHand(IXRSelectInteractor interactor, XRBaseInteractable interactable)
        {
            if (interactor == null) return default;
            var nf = interactor as NearFarInteractor;
            var ray = nf && nf.curveOrigin ? nf.curveOrigin : interactor.transform;
            return new GrabHand
            {
                side = interactor.handedness == InteractorHandedness.Left ? HandSide.Left : HandSide.Right,
                rayOrigin = ray,
                hold = interactable ? interactor.GetAttachTransform(interactable) : interactor.transform,
                isNear = !nf || nf.selectionRegion.Value != NearFarInteractor.Region.Far,
                handle = interactor,
            };
        }
    }
}
