using System.Collections.Generic;
using UnityEngine;
using UnityEngine.XR.Interaction.Toolkit.Interactors.Casters;
using UnityEngine.XR.Interaction.Toolkit.Interactors.Visuals;

namespace HandsOffMyPlanet.VR
{
    /// <summary>
    /// XRI ray settings are in world units (meters for a 1:1 rig). The god rig is scaled up (x100 and changes
    /// with zoom), so the hand ray would only reach 10 cm and be too thin to see. This multiplies ray length,
    /// thickness and cast radius by the rig scale every frame.
    /// Also makes the ray easier to hit with (wider cone, thicker line).
    /// </summary>
    [DefaultExecutionOrder(-200)]   // before the interactors cast
    public class RigScaleCompensator : MonoBehaviour
    {
        [Tooltip("Scale the original XRI values were made for.")]
        [SerializeField] float referenceScale = 1f;
        [Tooltip("레이 선 굵기 배율 (보이는 선)")]
        [SerializeField] float rayLineWidth = 2.5f;
        [Tooltip("레이 판정 원뿔 각도 (도): 클수록 대충 겨눠도 맞음. 0 = XRI 설정 그대로")]
        [SerializeField] float rayConeAngle = 20f;

        struct CasterBase { public CurveInteractionCaster caster; public float distance, radius; }
        struct VisualBase { public CurveVisualController visual; public float maxDistance, resting; public LineRenderer line; }

        readonly List<CasterBase> _casters = new List<CasterBase>();
        readonly List<VisualBase> _visuals = new List<VisualBase>();
        float _lastScale = -1f;

        void Awake()
        {
            foreach (var c in GetComponentsInChildren<CurveInteractionCaster>(true))
            {
                _casters.Add(new CasterBase { caster = c, distance = c.castDistance, radius = c.sphereCastRadius });
                // a fatter ray: aimed roughly, it still hits (the ray only takes the drawer)
                if (rayConeAngle > 0f)
                {
                    c.hitDetectionType = CurveInteractionCaster.HitDetectionType.ConeCast;
                    c.coneCastAngle = Mathf.Max(c.coneCastAngle, rayConeAngle);
                }
            }
            foreach (var v in GetComponentsInChildren<CurveVisualController>(true))
                _visuals.Add(new VisualBase
                {
                    visual = v,
                    maxDistance = v.maxVisualCurveDistance,
                    resting = v.restingVisualLineLength,
                    line = v.GetComponent<LineRenderer>(),
                });
        }

        void Update()
        {
            float s = transform.lossyScale.x / referenceScale;
            if (Mathf.Approximately(s, _lastScale)) return;
            _lastScale = s;
            foreach (var c in _casters)
            {
                if (!c.caster) continue;
                c.caster.castDistance = c.distance * s;
                c.caster.sphereCastRadius = c.radius * s;
            }
            foreach (var v in _visuals)
            {
                if (!v.visual) continue;
                v.visual.maxVisualCurveDistance = v.maxDistance * s;
                v.visual.restingVisualLineLength = v.resting * s;
                if (v.line) v.line.widthMultiplier = s * rayLineWidth;   // XRI sets start/end width, the multiplier is ours
            }
        }
    }
}
