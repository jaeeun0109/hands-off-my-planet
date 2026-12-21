using UnityEngine.XR.Interaction.Toolkit.Filtering;
using UnityEngine.XR.Interaction.Toolkit.Interactables;
using UnityEngine.XR.Interaction.Toolkit.Interactors;

namespace HandsOffMyPlanet.VR
{
    /// <summary>Lets only right-hand interactors (right hand / right controller) hover and pick an interactable.</summary>
    public class RightHandOnlyFilter : IXRSelectFilter, IXRHoverFilter
    {
        public bool canProcess => true;

        public bool Process(IXRSelectInteractor interactor, IXRSelectInteractable interactable) =>
            interactor.handedness == InteractorHandedness.Right;

        public bool Process(IXRHoverInteractor interactor, IXRHoverInteractable interactable) =>
            interactor.handedness == InteractorHandedness.Right;

        /// <summary>Adds the filter to an interactable.</summary>
        public static void Apply(XRBaseInteractable target)
        {
            var f = new RightHandOnlyFilter();
            target.selectFilters.Add(f);
            target.hoverFilters.Add(f);
        }
    }
}
