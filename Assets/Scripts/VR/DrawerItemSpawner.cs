using System.Collections;
using HandsOffMyPlanet.Gameplay;
using HandsOffMyPlanet.Tools;
using UnityEngine;
using UnityEngine.InputSystem;

namespace HandsOffMyPlanet.VR
{
    /// <summary>
    /// Drawer cell that hands out a new copy of its item: put the hand on the cell and pinch it with
    /// thumb and index finger (controller: squeeze the grip) and the copy is put straight into that hand,
    /// held by its top, ready to be placed. Just touching the cell gives nothing.
    /// The ray never takes items (the ray moves the drawer).
    /// Wave limit: each wave allows only so many of each item (WaveSettings → ItemStock); the cell shows
    /// how many are left ("x2", red at 0) and gives nothing once it is 0.
    /// Needs a GrabAdapter (XRIGrabAdapter now) on the cell.
    /// </summary>
    public class DrawerItemSpawner : MonoBehaviour
    {
        [Tooltip("Placeable prefab to hand out (needs a GrabAdapter + Placeable).")]
        public GameObject prefab;
        [Tooltip("Where the copy appears. Empty = this cell.")]
        public Transform spawnPoint;
        [Tooltip("Only the right hand / right controller can take items.")]
        public bool rightHandOnly = true;

        [Header("Thumb + index pinch")]
        [Tooltip("Only hand out the item on a real thumb + index pinch (off = any grab, even a light touch).")]
        public bool requirePinch = true;
        [Tooltip("Thumb and index tips closer than this (real m) = pinched.")]
        public float pinchClosed = 0.02f;
        [Tooltip("Controller grip pressed at least this far (0-1).")]
        [Range(0.3f, 1f)] public float gripClosed = 0.8f;

        [Header("Count left (wave limit)")]
        [Tooltip("Show how many are left this wave on the cell.")]
        public bool showCount = true;
        public Color countColor = Color.white;
        public Color emptyColor = new Color(1f, 0.3f, 0.25f);
        [Tooltip("Text height as a share of the cell height.")]
        [Range(0.1f, 0.6f)] public float countSize = 0.28f;

        [Header("Highlight")]
        [Tooltip("Item tint while a hand touches its cell.")]
        public Color hoverColor = new Color(1f, 0.92f, 0.35f);
        [Tooltip("Item tint while it is grabbed.")]
        public Color heldColor = new Color(0.35f, 0.95f, 1f);

        [Header("Preview look (A 추가)")]
        [Tooltip("칸의 물건을 미리보기로 보여 줌: 실제 모델은 숨기고 반투명 색 층만 (꺼내서 놓으면 진짜로 설치됨)")]
        public bool previewLook = false;
        public Color previewColor = new Color(0.55f, 0.85f, 1f);
        [Tooltip("다 써서 없을 때 색")]
        public Color previewEmptyColor = new Color(1f, 0.3f, 0.25f);
        [Range(0.05f, 1f)] public float previewAlpha = 0.5f;
        [Tooltip("반투명 색 층 재질. 비우면 프리팹의 Placeable 것을 씀 (Assets/Materials/GrabOverlay)")]
        public Material previewMaterial;

        GrabOverlay _preview;
        FreeGrab _drawer;
        GrabAdapter _cell;
        DrawerSlot _slot;
        TMPro.TextMeshPro _label;

        /// <summary>Id used for the wave limit: the slot's itemId (Turret_1..4, Fence), else the prefab name.</summary>
        public string StockId => _slot && !_slot.IsEmpty ? _slot.itemId : (prefab ? prefab.name : name);
        bool _waiting, _hovered, _held;
        readonly System.Collections.Generic.List<Renderer> _renderers = new System.Collections.Generic.List<Renderer>();
        MaterialPropertyBlock _block;
        static readonly int BaseColorId = Shader.PropertyToID("_BaseColor");
        static readonly int ColorId = Shader.PropertyToID("_Color");

        /// <summary>Yellow while a hand touches the cell, cyan while it is grabbed (like the enemies).</summary>
        void RefreshTint()
        {
            int drawerState = _drawer ? _drawer.HighlightState : 0;   // (A 추가) the whole drawer pointed at / held
            if (_preview != null)
            {
                // (A 추가) preview: only the see-through layer, in the state's colour
                var c = _held || drawerState == 2 ? heldColor
                      : _hovered || drawerState == 1 ? hoverColor
                      : ItemStock.Left(StockId) == 0 ? previewEmptyColor : previewColor;
                _preview.Show(true, c, previewAlpha);
                return;
            }
            bool tint = _held || _hovered || drawerState > 0;
            var col = _held || drawerState == 2 ? heldColor : hoverColor;
            if (_block == null) _block = new MaterialPropertyBlock();
            foreach (var r in _renderers)
            {
                if (!r) continue;
                for (int i = 0; i < r.sharedMaterials.Length; i++)
                {
                    _block.Clear();
                    if (tint) { _block.SetColor(BaseColorId, col); _block.SetColor(ColorId, col); }
                    r.SetPropertyBlock(_block, i);
                }
            }
        }

        static InputAction s_leftGrip, s_rightGrip;

        void Awake()
        {
            _cell = GetComponent<GrabAdapter>();
            if (!_cell) { Debug.LogError($"{name}: DrawerItemSpawner needs a GrabAdapter (e.g. XRIGrabAdapter).", this); enabled = false; return; }
            if (rightHandOnly) _cell.SetRightHandOnly(true);
            _cell.SetNearOnly(true);   // items by hand only; the ray is for moving the drawer
            if (requirePinch) _cell.SetPinchOnly(true);
            _slot = GetComponent<DrawerSlot>();
            _cell.Grabbed += hand =>
            {
                if (!prefab || !hand.isNear) return;   // by hand only (touching the cell)
                _held = true; RefreshTint();
                if (!_waiting) StartCoroutine(HandOver(hand));
            };
            _cell.Released += still => { _held = still.IsValid; RefreshTint(); };
            _cell.HoverChanged += on => { _hovered = on; if (_slot) _slot.SetSelected(on); RefreshTint(); };
            // only the item shown in the cell (under the spawn point), not the cell frame
            var icon = spawnPoint ? spawnPoint : transform;
            foreach (var r in icon.GetComponentsInChildren<Renderer>(true))
                if ((r is MeshRenderer || r is SkinnedMeshRenderer) && (!_slot || r != _slot.highlight) && !GrabOverlay.IsLayer(r)) _renderers.Add(r);

            _drawer = GetComponentInParent<FreeGrab>();
            if (_drawer) _drawer.HighlightChanged += _ => RefreshTint();

            // (A 추가) the item in the cell is shown as a preview (see-through layer), the real model is hidden
            if (previewLook)
            {
                var mat = previewMaterial;
                if (!mat && prefab && prefab.TryGetComponent<Placeable>(out var pl)) mat = pl.overlayMaterial;
                if (mat)
                {
                    _preview = new GrabOverlay(_renderers, mat);
                    foreach (var r in _renderers) if (r) r.enabled = false;
                    RefreshTint();
                }
            }

            if (showCount) BuildLabel();

            if (s_leftGrip == null)
            {
                s_leftGrip = new InputAction("DrawerGripLeft", InputActionType.Value, "<XRController>{LeftHand}/{Grip}", expectedControlType: "Axis");
                s_rightGrip = new InputAction("DrawerGripRight", InputActionType.Value, "<XRController>{RightHand}/{Grip}", expectedControlType: "Axis");
                s_leftGrip.Enable();
                s_rightGrip.Enable();
            }
        }

        void OnEnable() { ItemStock.Changed += OnStockChanged; RefreshLabel(); }
        void OnDisable() { ItemStock.Changed -= OnStockChanged; }
        void OnStockChanged(string id) { if (id == StockId) { RefreshLabel(); if (_preview != null) RefreshTint(); } }

        /// <summary>Number at the bottom of the cell's front face (the side facing the player).</summary>
        void BuildLabel()
        {
            // the cell box in its own local space
            Bounds b;
            if (TryGetComponent<BoxCollider>(out var box)) b = new Bounds(box.center, box.size);
            else if (_slot && _slot.highlight)
            {
                var wb = _slot.highlight.bounds;
                b = new Bounds(transform.InverseTransformPoint(wb.center), transform.InverseTransformVector(wb.size));
                b.size = new Vector3(Mathf.Abs(b.size.x), Mathf.Abs(b.size.y), Mathf.Abs(b.size.z));
            }
            else b = new Bounds(Vector3.zero, Vector3.one);

            var go = new GameObject("Count");
            go.transform.SetParent(transform, false);
            // front = -Z (the drawer faces the player with its back, +Z, away); bottom middle, just in front of the face
            go.transform.localPosition = new Vector3(b.center.x, b.min.y + b.size.y * 0.16f, b.min.z - b.size.z * 0.02f);
            go.transform.localRotation = Quaternion.identity;
            _label = go.AddComponent<TMPro.TextMeshPro>();
            _label.alignment = TMPro.TextAlignmentOptions.Center;
            _label.enableWordWrapping = false;
            _label.fontStyle = TMPro.FontStyles.Bold;
            _label.rectTransform.sizeDelta = new Vector2(b.size.x, b.size.y * countSize * 1.4f);
            _label.fontSize = b.size.y * countSize * 10f;   // TMP 3D: font size 10 ~ 1 unit tall
            _label.outlineWidth = 0.2f;
            _label.outlineColor = new Color32(0, 0, 0, 200);
            RefreshLabel();
        }

        void RefreshLabel()
        {
            if (!_label) return;
            int left = ItemStock.Left(StockId);
            _label.gameObject.SetActive(left >= 0);   // no limit: no number
            if (left < 0) return;
            _label.text = "x" + left;
            _label.color = left > 0 ? countColor : emptyColor;
        }

        IEnumerator HandOver(GrabHand hand)
        {
            _waiting = true;
            yield return null;   // don't swap grabs inside the grab callback
            // touching / a light grab is not enough: wait for the thumb + index pinch; letting go first gives nothing
            while (requirePinch && !IsPinching(hand.side))
            {
                if (!_cell.IsHeld) { _waiting = false; yield break; }
                yield return null;
            }
            _waiting = false;
            if (!_cell.IsHeld) yield break;

            // none left this wave: nothing comes out, a short buzz instead
            if (!ItemStock.Take(StockId))
            {
                _cell.Haptic(hand, 0.4f, 0.12f);
                yield break;
            }

            var at = spawnPoint ? spawnPoint : transform;
            var item = Instantiate(prefab, at.position, Quaternion.identity);
            var placeable = item.GetComponent<Placeable>();
            if (placeable) { placeable.destroyIfInvalid = true; placeable.stockId = StockId; placeable.SetSource(prefab); }
            var grab = item.GetComponent<GrabAdapter>();
            if (grab) grab.TakeOver(hand, _cell);
        }

        /// <summary>Thumb and index tips touching (hand tracking), or the grip squeezed (controller).</summary>
        public bool IsPinching(HandSide side)
        {
            var input = HandRigInput.Current;
            if (!input) return true;   // no rig input (tests): don't block

            if (input.IsHandTracked(side))
                return input.TryGetJoint(side, HandJoint.ThumbTip, out var thumb) &&
                       input.TryGetJoint(side, HandJoint.IndexTip, out var index) &&
                       Vector3.Distance(thumb, index) < pinchClosed;

            if (input.TryGetController(side, out _))
            {
                var grip = side == HandSide.Left ? s_leftGrip : s_rightGrip;
                return grip != null && grip.ReadValue<float>() >= gripClosed;
            }
            return false;
        }
    }
}
