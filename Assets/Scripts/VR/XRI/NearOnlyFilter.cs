using UnityEngine;
using UnityEngine.XR.Interaction.Toolkit.Filtering;
using UnityEngine.XR.Interaction.Toolkit.Interactables;
using UnityEngine.XR.Interaction.Toolkit.Interactors;
using UnityEngine.XR.Interaction.Toolkit.Interactors.Casters;

namespace HandsOffMyPlanet.VR
{
    /// <summary>
    /// Lets a NearFarInteractor hover / pick an interactable only when its near sphere (the hand) touches it,
    /// so the far ray passes over it. Other interactors are not affected.
    /// </summary>
    public class NearOnlyFilter : IXRSelectFilter, IXRHoverFilter
    {
        public bool canProcess => true;

        public bool Process(IXRSelectInteractor interactor, IXRSelectInteractable interactable) =>
            Touching(interactor as NearFarInteractor, interactable as XRBaseInteractable);

        public bool Process(IXRHoverInteractor interactor, IXRHoverInteractable interactable) =>
            Touching(interactor as NearFarInteractor, interactable as XRBaseInteractable);

        static bool Touching(NearFarInteractor nf, XRBaseInteractable it)
        {
            if (!nf || !it) return true;
            if (!(nf.nearInteractionCaster is SphereInteractionCaster sphere) || !sphere.effectiveCastOrigin) return true;
            var p = sphere.effectiveCastOrigin.position;
            float r = sphere.castRadius * sphere.transform.lossyScale.x * 1.1f;
            foreach (var c in it.colliders)
                if (c && c.enabled && (c.ClosestPoint(p) - p).sqrMagnitude <= r * r) return true;
            return false;
        }

        public static void Apply(XRBaseInteractable target)
        {
            var f = new NearOnlyFilter();
            target.selectFilters.Add(f);
            target.hoverFilters.Add(f);
        }
    }
}
