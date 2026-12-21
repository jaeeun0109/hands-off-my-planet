using System.Collections.Generic;
using UnityEngine;

namespace HandsOffMyPlanet.VR
{
    /// <summary>
    /// Grab it with the ray and it moves AND turns exactly with the hand,
    /// as if rigidly attached to it. Let go and it stays floating there. Used for the tool drawer.
    /// Its own meshes turn yellow while a hand touches it and cyan while held
    /// (parts that are grabbable on their own, like the drawer cells, keep their own colours).
    /// Ray only for the drawer: its frame colliders are on the "RayOnly" layer, which the hands' near
    /// casters don't see (so a hand on a drawer cell takes the item, not the whole drawer).
    /// Needs a GrabAdapter (XRIGrabAdapter now) on the same object.
    /// </summary>
    public class FreeGrab : MonoBehaviour
    {
        [Tooltip("Only the right hand / right controller can grab it.")]
        public bool rightHandOnly = true;
        [Tooltip("손 추적일 때 엄지·검지 끝을 정확히 붙인 핀치로만 잡힘 (살짝 쥐거나 닿기만 하면 안 잡힘). 컨트롤러는 그대로")]
        public bool pinchOnly = true;

        [Header("레이로 잡았을 때 민감도")]
        [Tooltip("손(레이 끝)이 움직인 만큼의 몇 배로 따라가나 (1 = 레이 끝에 딱 붙음, 낮을수록 살짝 밀면 조금만 감)")]
        [Range(0.1f, 1f)] public float rayMoveGain = 0.45f;
        [Tooltip("손을 돌린 만큼의 몇 배로 돌아가나 (1 = 그대로)")]
        [Range(0f, 1f)] public float rayTurnGain = 0.5f;
        [Tooltip("따라가는 부드러움 (초). 0 = 바로, 클수록 손 떨림이 덜 전해짐")]
        [Range(0f, 0.3f)] public float smoothing = 0.08f;

        [Header("Highlight")]
        public Color hoverColor = new Color(1f, 0.92f, 0.35f);
        public Color heldColor = new Color(0.35f, 0.95f, 1f);
        [Tooltip("(A 추가) 가리키거나 잡으면 칸과 물건까지 전체에 불이 들어옴 (끄면 틀만)")]
        public bool tintAll = true;

        /// <summary>(A 추가) 0 = nothing, 1 = pointed at (yellow), 2 = held (blue). Drawer cells follow it.</summary>
        public int HighlightState => _source ? 2 : _hovered ? 1 : 0;
        public event System.Action<int> HighlightChanged;

        static readonly int BaseColorId = Shader.PropertyToID("_BaseColor");
        static readonly int ColorId = Shader.PropertyToID("_Color");

        GrabAdapter _grab;
        Transform _source;
        Vector3 _offsetPos;      // in the source's rotation frame
        Quaternion _offsetRot;
        bool _byRay;
        Vector3 _startPos, _startTargetPos;   // where it and the rigid target were when grabbed
        Quaternion _startRot, _startTargetRot;
        bool _hovered;
        readonly List<Renderer> _renderers = new List<Renderer>();
        MaterialPropertyBlock _block;

        void Awake()
        {
            _grab = GetComponent<GrabAdapter>();
            if (!_grab) { Debug.LogError($"{name}: FreeGrab needs a GrabAdapter (e.g. XRIGrabAdapter).", this); enabled = false; return; }
            if (rightHandOnly) _grab.SetRightHandOnly(true);
            if (pinchOnly) _grab.SetPinchOnly(true);
            _grab.Grabbed += Hold;
            _grab.Released += still =>
            {
                if (still.IsValid) Hold(still);   // the other hand keeps it
                else { _source = null; RefreshTint(); }
            };
            _grab.HoverChanged += on => { _hovered = on; RefreshTint(); };

            foreach (var r in GetComponentsInChildren<Renderer>(true))
                if ((r is MeshRenderer || r is SkinnedMeshRenderer) && (tintAll || r.GetComponentInParent<GrabAdapter>() == _grab)
                    && !r.GetComponent<TMPro.TMP_Text>())   // the count numbers keep their own colours
                    _renderers.Add(r);
        }

        void Hold(GrabHand hand)
        {
            // with the ray: rigidly on the end of the ray (swing the hand to move it around); by hand: the pinch point
            _source = hand.isNear ? hand.HoldPoint : hand.rayOrigin;
            if (!_source) return;
            var inv = Quaternion.Inverse(_source.rotation);
            _offsetPos = inv * (transform.position - _source.position);
            _offsetRot = inv * transform.rotation;
            _byRay = !hand.isNear;
            _startPos = _startTargetPos = transform.position;
            _startRot = _startTargetRot = transform.rotation;
            RefreshTint();
        }

        void LateUpdate()
        {
            if (!_source) return;
            // rigid on the end of the ray / in the hand
            var pos = _source.position + _source.rotation * _offsetPos;
            var rot = _source.rotation * _offsetRot;
            if (_byRay)
            {
                // on the far end of a ray a small turn of the wrist is a big move: only part of it is passed on
                pos = _startPos + (pos - _startTargetPos) * rayMoveGain;
                var turn = rot * Quaternion.Inverse(_startTargetRot);
                rot = Quaternion.SlerpUnclamped(Quaternion.identity, turn, rayTurnGain) * _startRot;
                if (smoothing > 0f)
                {
                    float k = 1f - Mathf.Exp(-Time.deltaTime / smoothing);
                    pos = Vector3.Lerp(transform.position, pos, k);
                    rot = Quaternion.Slerp(transform.rotation, rot, k);
                }
            }
            transform.SetPositionAndRotation(pos, rot);
        }

        void RefreshTint()
        {
            bool held = _source;
            bool tint = held || _hovered;
            var col = held ? heldColor : hoverColor;
            if (_block == null) _block = new MaterialPropertyBlock();
            HighlightChanged?.Invoke(HighlightState);   // (A 추가) cells / items light up with it
            foreach (var r in _renderers)
            {
                if (!r || GrabOverlay.IsLayer(r)) continue;   // see-through layers are coloured by their owners
                var mats = r.sharedMaterials;
                for (int i = 0; i < mats.Length; i++)
                {
                    _block.Clear();
                    if (tint)
                    {
                        // keep the material's own transparency
                        float a = mats[i] && mats[i].HasProperty(BaseColorId) ? mats[i].GetColor(BaseColorId).a : 1f;
                        var c = new Color(col.r, col.g, col.b, a);
                        _block.SetColor(BaseColorId, c);
                        _block.SetColor(ColorId, c);
                    }
                    r.SetPropertyBlock(_block, i);
                }
            }
        }
    }
}
