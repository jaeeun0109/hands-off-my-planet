using UnityEngine;
using UnityEngine.XR.Interaction.Toolkit.Filtering;
using UnityEngine.XR.Interaction.Toolkit.Interactables;
using UnityEngine.XR.Interaction.Toolkit.Interactors;

namespace HandsOffMyPlanet.VR
{
    /// <summary>
    /// Lets a tracked hand pick the interactable up only while thumb and index tips are actually together
    /// (a real pinch), not on a light grab or a touch. Controllers are not affected (their grip is the grab).
    /// Hover (the yellow "can grab" colour) is not affected either.
    /// </summary>
    public class PinchOnlyFilter : IXRSelectFilter
    {
        /// <summary>Thumb-index tip distance (real metres) that counts as a pinch.</summary>
        public static float PinchDistance = 0.02f;

        public bool canProcess => true;

        public bool Process(IXRSelectInteractor interactor, IXRSelectInteractable interactable)
        {
            var side = interactor.handedness == InteractorHandedness.Left ? HandSide.Left : HandSide.Right;
            return IsPinching(side);
        }

        /// <summary>True for a real thumb + index pinch; always true when the hand isn't tracked (controller) or there is no rig input.</summary>
        public static bool IsPinching(HandSide side)
        {
            var input = HandRigInput.Current;
            if (!input || !input.IsHandTracked(side)) return true;
            return input.TryGetJoint(side, HandJoint.ThumbTip, out var thumb) &&
                   input.TryGetJoint(side, HandJoint.IndexTip, out var index) &&
                   Vector3.Distance(thumb, index) < PinchDistance;
        }

        public static void Apply(XRBaseInteractable target) => target.selectFilters.Add(new PinchOnlyFilter());
    }
}
