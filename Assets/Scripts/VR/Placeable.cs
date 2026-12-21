using HandsOffMyPlanet.Gameplay;
using UnityEngine;

namespace HandsOffMyPlanet.VR
{
    /// <summary>
    /// Object the god places by hand (turret, fence): take it from the drawer (it sits in the hand by its top),
    /// carry it over the map - a see-through silhouette and a marker show where it will land (green = OK, red = can't) -
    /// and let go to drop it there. Throw it (let go while swinging) and it vanishes.
    ///   let go over the map, OK spot  : falls onto the marker and is placed
    ///   let go on a bad spot / off map: a drawer item vanishes, a placed one goes back where it was
    ///   thrown                        : vanishes (its count goes back to the drawer)
    /// A placed one can be picked up again by hand and moved (unless lockWhenPlaced): it stops firing while held,
    /// let go on an OK spot = placed there, on a bad spot = back where it stood.
    /// While a hand touches it it gets a see-through yellow layer, blue while held (GrabOverlay, like the enemies).
    /// Needs a GrabAdapter (XRIGrabAdapter) on the same object.
    /// </summary>
    public class Placeable : MonoBehaviour
    {
        [Tooltip("Can't be put down inside the village circle (turrets).")]
        public bool keepOutOfVillage = true;
        [Tooltip("Vanishes when let go on a bad spot (items taken from the drawer). Otherwise it goes back where it was.")]
        public bool destroyIfInvalid;
        [Tooltip("Wave-limit id it was taken under (set by the drawer). Vanishing without ever being placed gives it back.")]
        public string stockId;
        [Tooltip("Material of the landing marker and drop line (an opaque Unlit material works).")]
        public Material rayMaterial;
        [Tooltip("Drop line thickness in real meters (multiplied by the rig scale).")]
        public float rayWidth = 0.004f;
        [Tooltip("Only the right hand / right controller can pick it up.")]
        public bool rightHandOnly = true;
        [Tooltip("Once placed on the map it stays there for good (can't be picked up again).")]
        public bool lockWhenPlaced = false;
        [Header("Fence: pinch again to fix, lay a row")]
        [Tooltip("After it is put down it is not fixed yet: it can still be moved; one more pinch (without moving it) fixes it for good (with the whole row laid with it).")]
        public bool pinchToFix = false;
        [Tooltip("Lowered close to the ground and moved along it: more are laid one after another beside it (each one from the drawer count).")]
        public bool layInRow = false;
        [Tooltip("Laying a row: the item's bottom this close to the ground (real m, at hand size) = being laid.")]
        public float layHeight = 0.05f;
        [Tooltip("Colour of the layer while laid but not fixed yet.")]
        public Color pendingColor = new Color(1f, 0.75f, 0.2f);
        public Color validColor = new Color(0.3f, 1f, 0.4f);
        public Color invalidColor = new Color(1f, 0.25f, 0.2f);

        [Header("Silhouette preview")]
        [Tooltip("While carrying it, a see-through copy stands where it will land (green = OK, red = can't).")]
        public bool showSilhouette = true;
        [Tooltip("How see-through the silhouette is (0 = invisible, 1 = solid).")]
        [Range(0.05f, 1f)] public float silhouetteAlpha = 0.25f;
        [Tooltip("Transparent lit material for the silhouette (shading shows the shape). Empty = flat unlit colour.")]
        public Material silhouetteMaterial;

        [Header("Highlight (see-through colour layer, like the enemies)")]
        [Tooltip("Layer colour while a hand touches it (can grab it).")]
        public Color hoverColor = new Color(1f, 0.92f, 0.35f);
        [Tooltip("Layer colour while it is held.")]
        public Color heldColor = new Color(0.35f, 0.95f, 1f);
        [Tooltip("How strong the colour layer is (0 = invisible, 1 = covers its own colours).")]
        [Range(0.05f, 1f)] public float overlayAlpha = 0.35f;
        [Tooltip("Transparent unlit material for the colour layer (Assets/Materials/GrabOverlay).")]
        public Material overlayMaterial;

        [Header("Throw / drop")]
        [Tooltip("Letting go with the hand moving faster than this (real m/s) = thrown away.")]
        public float throwSpeed = 1.2f;
        [Tooltip("Seconds the drop onto the marker takes.")]
        public float dropTime = 0.25f;
        [Tooltip("Seconds a thrown / rejected item takes to shrink away.")]
        public float vanishTime = 0.3f;
        [Tooltip("내려놓을 때 가장자리에서 이 거리(m) 안의 외계인은 밀려난다. 바로 아래 외계인은 깔려 죽는다")]   // (B 추가)
        public float pushDistance = 1f;

        static readonly int BaseColor = Shader.PropertyToID("_BaseColor");

        enum State { Placed, Held, Dropping, Vanishing }

        /// <summary>Standing on the map for real (enemies can attack it, turrets fire). Not while it is still a preview.</summary>
        public bool IsPlaced => _state == State.Placed && !_pending;
        /// <summary>Put down but waiting for the fixing pinch.</summary>
        public bool IsPending => _pending;

        // fence row: the ones laid in one go share a list, one pinch fixes them all
        bool _pending;
        System.Collections.Generic.List<Placeable> _row;
        GameObject _source;          // prefab to lay more copies from (set by the drawer)
        bool _laying;
        Vector3 _lastLaid;
        float _length = 1f;          // along the row (world)
        Vector3 _longAxisLocal = Vector3.right;
        float _height;
        float _nextSink, _digRef = float.NaN, _footRef;

        /// <summary>Drawer: this item may lay a row of copies of prefab.</summary>
        public void SetSource(GameObject prefab) => _source = prefab;

        GrabAdapter _grab;
        State _state = State.Placed;
        GrabHand _holder;
        Transform _hold;
        Vector3 _topLocal;          // the point that sits in the hand: top middle (local, unscaled)
        LineRenderer _line;
        Transform _marker;
        Material _mat;
        Transform _ghost;           // silhouette at the landing spot
        Material _ghostMat;
        Vector3 _restorePos;
        Quaternion _restoreRot;
        Vector3 _landPoint;
        bool _onMap, _valid;
        bool _everPlaced;
        bool _hovered;
        GrabOverlay _overlay;
        float _footprint, _bottom;  // horizontal radius, height of the pivot above the lowest point
        float _t0;
        Vector3 _from;
        Vector3 _vanishScale;
        readonly System.Collections.Generic.Queue<(float t, Vector3 p)> _trail =
            new System.Collections.Generic.Queue<(float, Vector3)>();

        void Awake()
        {
            _grab = GetComponent<GrabAdapter>();
            if (!_grab) { Debug.LogError($"{name}: Placeable needs a GrabAdapter (e.g. XRIGrabAdapter).", this); enabled = false; return; }
            if (rightHandOnly) _grab.SetRightHandOnly(true);
            _grab.SetNearOnly(true);   // by hand only, never with the ray
            _grab.SetPinchOnly(true);  // and only with a real thumb + index pinch
            _grab.Grabbed += OnGrab;
            _grab.Released += OnRelease;
            _grab.HoverChanged += on => { _hovered = on; RefreshTint(); };

            var b = WorldBounds();
            _footprint = Mathf.Max(b.extents.x, b.extents.z);
            _bottom = transform.position.y - b.min.y;
            // held by its top: the top middle of the model, a little down (in the upright local frame, unscaled)
            var lb = LocalBounds();
            _topLocal = new Vector3(lb.center.x, lb.max.y - lb.size.y * 0.08f, lb.center.z);
            _height = b.size.y;
            // long side (a fence panel): the row runs along it
            _longAxisLocal = lb.size.x >= lb.size.z ? Vector3.right : Vector3.forward;
            _length = Mathf.Max(0.1f, Mathf.Max(b.size.x, b.size.z) * 0.98f);   // panels just touch
            if (GetComponent<Destructible>() is Destructible d && d.kind == TargetKind.Turret) lockWhenPlaced = true;   // a turret stays where it was first put
            BuildPreview();

            var meshes = new System.Collections.Generic.List<Renderer>();
            foreach (var r in GetComponentsInChildren<Renderer>(true))
                if (r is MeshRenderer || r is SkinnedMeshRenderer) meshes.Add(r);
            _overlay = new GrabOverlay(meshes, overlayMaterial);
        }

        /// <summary>See-through yellow while a hand touches it, blue while held, nothing otherwise.</summary>
        void RefreshTint()
        {
            // not fixed yet: only a see-through preview of it shows (its colour layer), the real model is hidden
            SetPreviewLook(_pending && _state == State.Placed);
            bool held = _state == State.Held;
            if (!held && _pending && !_hovered) { _overlay?.Show(true, pendingColor, overlayAlpha * 0.8f); return; }
            _overlay?.Show(held || (_hovered && _state == State.Placed), held ? heldColor : hoverColor, overlayAlpha);
        }

        readonly System.Collections.Generic.List<Renderer> _real = new System.Collections.Generic.List<Renderer>();
        bool _previewLook;

        void SetPreviewLook(bool on)
        {
            if (on == _previewLook) return;
            _previewLook = on;
            if (_real.Count == 0)
                foreach (var r in GetComponentsInChildren<Renderer>(true))
                    if ((r is MeshRenderer || r is SkinnedMeshRenderer) && !GrabOverlay.IsLayer(r)) _real.Add(r);
            foreach (var r in _real) if (r) r.enabled = !on;
        }

        void OnDestroy()
        {
            // (A 추가) gone while previews of its row were still waiting: they go too (count back to the drawer)
            if (_row != null)
                foreach (var p in _row)
                    if (p && p != this && p._pending) { p._pending = false; p.SetPreviewLook(false); p.Vanish(); }
            if (_marker) Destroy(_marker.gameObject);
            if (_mat) Destroy(_mat);
            if (_ghost) Destroy(_ghost.gameObject);
            if (_ghostMat) Destroy(_ghostMat);
        }

        /// <summary>See-through copy of this object's meshes (no colliders, no scripts), shown at the landing spot.</summary>
        void BuildSilhouette()
        {
            if (silhouetteMaterial) _ghostMat = new Material(silhouetteMaterial);   // lit: light and shade show the shape
            else
            {
                var shader = Shader.Find("Sprites/Default");   // flat: transparent, unlit
                if (!shader) return;
                _ghostMat = new Material(shader);
            }
            _ghost = new GameObject(name + " (Silhouette)").transform;
            _ghost.localScale = transform.lossyScale;
            var toLocal = transform.worldToLocalMatrix;
            foreach (var r in GetComponentsInChildren<Renderer>(true))
            {
                Mesh mesh = null;
                if (r is MeshRenderer && r.TryGetComponent<MeshFilter>(out var mf)) mesh = mf.sharedMesh;
                else if (r is SkinnedMeshRenderer smr) mesh = smr.sharedMesh;
                if (!mesh || r.transform == _line.transform || GrabOverlay.IsLayer(r)) continue;

                var part = new GameObject(r.name).transform;
                part.SetParent(_ghost, false);
                var rel = toLocal * r.transform.localToWorldMatrix;
                part.localPosition = rel.GetColumn(3);
                part.localRotation = rel.rotation;
                part.localScale = rel.lossyScale;
                part.gameObject.AddComponent<MeshFilter>().sharedMesh = mesh;
                var pr = part.gameObject.AddComponent<MeshRenderer>();
                var mats = new Material[mesh.subMeshCount];
                for (int i = 0; i < mats.Length; i++) mats[i] = _ghostMat;
                pr.sharedMaterials = mats;
                pr.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
                pr.receiveShadows = false;
            }
            _ghost.gameObject.SetActive(false);
        }

        void BuildPreview()
        {
            _mat = rayMaterial ? new Material(rayMaterial) : new Material(Shader.Find("Universal Render Pipeline/Unlit"));

            var lineGo = new GameObject("DropLine");
            lineGo.transform.SetParent(transform, false);
            _line = lineGo.AddComponent<LineRenderer>();
            _line.useWorldSpace = true;
            _line.positionCount = 2;
            _line.sharedMaterial = _mat;
            _line.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
            _line.enabled = false;

            var m = GameObject.CreatePrimitive(PrimitiveType.Cylinder);
            m.name = "LandingMarker";
            Destroy(m.GetComponent<Collider>());
            m.GetComponent<Renderer>().sharedMaterial = _mat;
            m.GetComponent<Renderer>().shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
            _marker = m.transform;
            _marker.localScale = new Vector3(_footprint * 2.2f, 0.05f, _footprint * 2.2f);
            m.SetActive(false);
        }

        // ---------------- grab / release ----------------

        void OnGrab(GrabHand hand)
        {
            if (_state == State.Vanishing) return;
            if (_state == State.Placed)
            {
                _restorePos = transform.position;
                _restoreRot = transform.rotation;
            }
            if (!hand.isNear) return;   // by hand only
            _holder = hand;
            _hold = hand.HoldPoint;
            _state = State.Held;
            _trail.Clear();
            _laying = false;
            RefreshTint();
        }

        void OnRelease(GrabHand stillHolding)
        {
            if (_state != State.Held) return;
            if (stillHolding.IsValid) { OnGrab(stillHolding); return; }   // other hand still holds it
            ShowPreview(false);

            float realSpeed = HandSpeed() / RigScale();
            _holder = default;
            _hold = null;

            if (_pending && Flat(transform.position, _restorePos) < _length * 0.5f && realSpeed <= throwSpeed)
            {
                Restore();   // pinched without moving it: fixed for good (with its row)
                Fix();
            }
            else if (realSpeed > throwSpeed) { if (_pending || RowLaid) DiscardRow(); else Vanish(); }   // thrown away (a preview takes its whole row with it)
            else
            {
                UpdateLanding();
                if ((_pending || RowLaid) && !_onMap) { DiscardRow(); RefreshTint(); return; }   // a preview put outside the map: thrown away
                if (RowLaid)
                {
                    // laying a row: the last one goes on the end of the row (if the hand got that far), the held one is used up
                    if (_laying && Flat(_landPoint, _lastLaid) >= _length * 0.6f) LayNext(_landPoint, force: true);
                    PlaceRow();   // (A 추가) the previews laid so far are all placed together now
                    if (_ownUnitUsed) stockId = null;   // its count belongs to the first fence now
                    Vanish();
                }
                else if (_onMap && _valid) StartDrop();
                else if (destroyIfInvalid) Vanish();
                else Restore();
            }
            RefreshTint();
        }

        void StartDrop()
        {
            _state = State.Dropping;
            _t0 = Time.time;
            _from = transform.position;
        }

        void Vanish()
        {
            // thrown away (also a placed one) / dropped on a bad spot before it was ever placed: back to the drawer count
            if (!string.IsNullOrEmpty(stockId)) { ItemStock.Return(stockId); stockId = null; }
            _state = State.Vanishing;
            _t0 = Time.time;
            _vanishScale = transform.localScale;
        }

        /// <summary>Not wanted after all: every preview not fixed yet (this one and its row) goes, back to the drawer count.</summary>
        void DiscardRow()
        {
            var all = _row ?? new System.Collections.Generic.List<Placeable> { this };
            if (_ownUnitUsed) stockId = null;   // (A 추가) its count went to the first fence, which gives it back
            foreach (var p in all)
            {
                if (!p || (p != this && !p._pending)) continue;
                p._pending = false;
                p.SetPreviewLook(false);
                p.Vanish();
            }
            if (!all.Contains(this)) Vanish();
        }

        void Restore()
        {
            transform.SetPositionAndRotation(_restorePos, _restoreRot);
            _state = State.Placed;
            _digRef = float.NaN;
        }

        static float Flat(Vector3 a, Vector3 b) { a.y = b.y = 0f; return Vector3.Distance(a, b); }

        /// <summary>(A 추가) Previews were laid in a row while this one is held.</summary>
        /// (not "still laying": lifting the hand off the map stops laying, but the previews laid so far stay this one's)
        bool RowLaid
        {
            get
            {
                if (_row == null) return false;
                foreach (var p in _row) if (p && p != this && p._pending) return true;
                return false;
            }
        }
        bool _ownUnitUsed;   // (A 추가) the held one's count went to the first fence of its row

        /// <summary>(A 추가) Let go after laying a row: every preview in it becomes a real fence at once.</summary>
        void PlaceRow()
        {
            if (_row == null) return;
            foreach (var p in _row)
            {
                if (!p || p == this || !p._pending) continue;
                p._pending = false;
                p._state = State.Placed;
                p._grab.SetGrabbable(!p.lockWhenPlaced);
                p.RefreshTint();
                EnemyAI.OnPlaced(p.transform.position - Vector3.up * p._bottom, p._footprint, p.pushDistance);   // (B 추가) crush / push aliens
                DustEffects.Spawn(p.transform.position - Vector3.up * p._bottom, p._footprint);   // same dust as a single placement
            }
            if (_holder.IsValid) _grab.Haptic(_holder, 0.6f, 0.1f);
        }

        /// <summary>Fixed for good: this one and the rest of its row.</summary>
        void Fix()
        {
            var all = _row ?? new System.Collections.Generic.List<Placeable> { this };
            foreach (var p in all)
            {
                if (!p) continue;
                p._pending = false;
                p._grab.SetGrabbable(false);
                p.RefreshTint();
            }
            _grab.Haptic(_holder.IsValid ? _holder : new GrabHand { side = HandSide.Right, isNear = true }, 0.6f, 0.1f);
        }

        // ---------------- laying a row ----------------

        /// <summary>Held low over the ground and moved: lays a copy every panel length along the way.</summary>
        void UpdateLaying()
        {
            if (!layInRow || !_source || _everPlaced || !_onMap) { _laying = false; return; }
            float above = (transform.position.y - _bottom) - _landPoint.y;
            bool low = above < Mathf.Max(_height, layHeight * RigScale());
            if (!low) return;   // lifted: pauses the row (it goes on where it stopped)
            if (!_laying)
            {
                _laying = true;
                _row ??= new System.Collections.Generic.List<Placeable> { this };
                if (!_valid) return;
                LayCopy(_landPoint, UprightRotation());   // first panel where it was lowered
                return;
            }
            LayNext(_landPoint, force: false);
        }

        /// <summary>One more panel right beside the last one, toward toward.</summary>
        void LayNext(Vector3 toward, bool force)
        {
            var step = toward - _lastLaid; step.y = 0f;
            if (step.sqrMagnitude < 1e-6f || (!force && step.magnitude < _length)) return;
            var dir = step.normalized;
            var at = _lastLaid + dir * _length;   // right beside the last one
            if (!GameWorld.TryGroundPoint(at, out var g)) return;
            var rot = Quaternion.FromToRotation(_longAxisLocal, dir);
            rot = Quaternion.Euler(0f, rot.eulerAngles.y, 0f);
            if (!SpotOk(g)) { _lastLaid = at; return; }   // blocked here: skip this panel
            // the first panel was put down before the row had a direction: turn it along the row
            if (_row.Count == 2 && _row[1] && _row[1] != this) _row[1].transform.rotation = rot;
            LayCopy(g, rot);
        }

        bool SpotOk(Vector3 p) => (!keepOutOfVillage || !GameWorld.InVillage(p, _footprint)) && IsFree(p);

        void LayCopy(Vector3 ground, Quaternion rot)
        {
            // (A 추가) the first one laid uses the held one's own count; each further one takes one more from the drawer
            if (_ownUnitUsed && !ItemStock.Take(stockId)) { _grab.Haptic(_holder, 0.3f, 0.1f); return; }   // none left
            _ownUnitUsed = true;
            var go = Instantiate(_source, ground + Vector3.up * _bottom, rot);
            var p = go.GetComponent<Placeable>();
            _lastLaid = ground;
            if (!p) return;
            p.stockId = stockId;              // thrown away later = back to the drawer
            p.destroyIfInvalid = false;
            p._everPlaced = true;
            p._row = _row;
            p._digRef = float.NaN;
            _row.Add(p);
            // (A 추가) only a preview until the held one is let go (PlaceRow), then all of them are placed together
            p._pending = true;
            p._grab.SetGrabbable(false);
            p.RefreshTint();
            go.transform.localScale = _source.transform.localScale * 0.2f;
            p.StartCoroutine(p.Pop(_source.transform.localScale));
        }

        System.Collections.IEnumerator Pop(Vector3 full)
        {
            float t0 = Time.time;
            while (Time.time - t0 < 0.15f) { transform.localScale = full * Mathf.Lerp(0.2f, 1f, (Time.time - t0) / 0.15f); yield return null; }
            transform.localScale = full;
        }

        void SetPending()
        {
            _pending = pinchToFix;
            if (_pending) _grab.SetGrabbable(true);
            RefreshTint();
        }

        // ---------------- per frame ----------------

        void LateUpdate()
        {
            switch (_state)
            {
                case State.Placed:
                    FollowGround();
                    break;

                case State.Held:
                    if (!_hold) { OnRelease(default); return; }
                    // hangs from the hand by its top, stays upright
                    var up = UprightRotation();
                    transform.SetPositionAndRotation(_hold.position - up * Vector3.Scale(_topLocal, transform.lossyScale), up);
                    _trail.Enqueue((Time.time, transform.position));
                    while (_trail.Count > 2 && Time.time - _trail.Peek().t > 0.1f) _trail.Dequeue();
                    UpdateLanding();
                    UpdateLaying();
                    ShowPreview(true);
                    break;

                case State.Dropping:
                {
                    // falls (accelerating) onto the landing spot
                    float k = Mathf.Clamp01((Time.time - _t0) / Mathf.Max(0.01f, dropTime));
                    var target = _landPoint + Vector3.up * _bottom;
                    transform.position = Vector3.Lerp(_from, target, k * k);
                    if (k >= 1f)
                    {
                        transform.SetPositionAndRotation(target, UprightRotation());
                        EnemyAI.OnPlaced(_landPoint, _footprint, pushDistance);   // (B 추가) crush / push aliens
                        DustEffects.Spawn(_landPoint, _footprint);   // (B 추가) 땅 파기와 같은 흙먼지
                        _state = State.Placed;
                        _digRef = float.NaN;   // new spot: measure the ground again
                        bool first = !_everPlaced;
                        _everPlaced = true;
                        destroyIfInvalid = false;
                        if (pinchToFix && (first || _pending))
                        {
                            if (_row == null) _row = new System.Collections.Generic.List<Placeable> { this };
                            SetPending();   // waits for the fixing pinch
                        }
                        else if (lockWhenPlaced) _grab.SetGrabbable(false);   // placed for good
                        RefreshTint();
                    }
                    break;
                }

                case State.Vanishing:
                {
                    float k = 1f - (Time.time - _t0) / Mathf.Max(0.01f, vanishTime);
                    if (k <= 0f) { Destroy(gameObject); return; }
                    transform.localScale = _vanishScale * k;
                    break;
                }
            }
        }

        /// <summary>The ground under it was dug away: it sinks down into the pit (stays standing on the ground).</summary>
        void FollowGround()
        {
            if (!_everPlaced || Time.time < _nextSink) return;
            var digger = HandsOffMyPlanet.Dig.TerrainDigger.Instance;
            if (!digger || !digger.TryGetSurface(transform.position, out float ground)) { _nextSink = Time.time + 0.25f; return; }
            if (float.IsNaN(_digRef)) { _digRef = ground; _footRef = transform.position.y - _bottom; }   // ground as it was when put down
            // only how much was dug away since then counts (the dig grid is not exactly the drawn ground)
            float target = _footRef - Mathf.Max(0f, _digRef - ground);
            float gap = (transform.position.y - _bottom) - target;
            if (gap < 0.05f) { _nextSink = Time.time + 0.2f; return; }   // standing on the ground
            // falls toward the new ground (fast, but not a jump)
            float step = Mathf.Max(gap * 10f, 5f) * Time.deltaTime;
            transform.position += Vector3.down * Mathf.Min(gap, step);
        }

        void ShowPreview(bool on)
        {
            bool show = on && _onMap;
            _line.enabled = show;
            _marker.gameObject.SetActive(show);
            if (showSilhouette && show && !_ghost) BuildSilhouette();
            if (_ghost) _ghost.gameObject.SetActive(show && showSilhouette);
            if (!show) return;
            var col = _valid ? validColor : invalidColor;
            _mat.SetColor(BaseColor, col);
            if (_ghost && showSilhouette)
            {
                _ghost.SetPositionAndRotation(_landPoint + Vector3.up * _bottom, UprightRotation());
                _ghost.localScale = transform.lossyScale;
                var gc = new Color(col.r, col.g, col.b, silhouetteAlpha);
                if (_ghostMat.HasProperty(BaseColor)) _ghostMat.SetColor(BaseColor, gc);
                else _ghostMat.color = gc;
            }
            _marker.position = _landPoint + Vector3.up * 0.05f;
            var bottom = transform.position - Vector3.up * _bottom;
            _line.SetPosition(0, bottom);
            _line.SetPosition(1, _landPoint);
            _line.widthMultiplier = rayWidth * RigScale();
        }

        float HandSpeed()
        {
            if (_trail.Count < 2) return 0f;
            (float t, Vector3 p) first = default, last = default;
            bool any = false;
            foreach (var s in _trail) { if (!any) { first = s; any = true; } last = s; }
            float dt = last.t - first.t;
            return dt > 1e-4f ? (last.p - first.p).magnitude / dt : 0f;
        }

        Quaternion UprightRotation()
        {
            var fwd = transform.forward; fwd.y = 0f;
            if (fwd.sqrMagnitude < 1e-4f) fwd = Vector3.forward;
            return Quaternion.LookRotation(fwd, Vector3.up);
        }

        /// <summary>Scale of the player rig (100 = map seen as a table top).</summary>
        float RigScale()
        {
            var t = _holder.HoldPoint;
            if (!t && HandRigInput.Current) t = HandRigInput.Current.Rig;
            return t ? Mathf.Max(0.01f, t.lossyScale.x) : 100f;
        }

        /// <summary>Where it would land straight below it, and whether that spot is OK.</summary>
        void UpdateLanding()
        {
            _onMap = false;
            _valid = false;
            if (!GameWorld.TryGroundPoint(transform.position, out var g)) return;
            _onMap = true;
            _landPoint = g;
            _valid = (!keepOutOfVillage || !GameWorld.InVillage(_landPoint, _footprint)) && IsFree(_landPoint);
        }

        /// <summary>True when nothing solid (house, rock, other turret...) is where it would land.</summary>
        bool IsFree(Vector3 point)
        {
            var r = _footprint * 0.8f;
            var center = point + Vector3.up * (r + 0.3f);
            foreach (var c in Physics.OverlapSphere(center, r, ~0, QueryTriggerInteraction.Ignore))
            {
                if (GameWorld.IsGround(c) || c.transform.IsChildOf(transform)) continue;   // terrain tiles / rim / mountains are floor
                if (c.GetComponentInParent<EnemyAI>()) continue;
                if (HandBodies.IsHand(c)) continue;   // the player's own palm
                return false;
            }
            return true;
        }

        /// <summary>Box around the meshes in this object's own (unrotated, unscaled) frame.</summary>
        Bounds LocalBounds()
        {
            bool any = false;
            var lb = new Bounds();
            foreach (var mf in GetComponentsInChildren<MeshFilter>())
            {
                if (!mf.sharedMesh) continue;
                var mb = mf.sharedMesh.bounds;
                for (int i = 0; i < 8; i++)
                {
                    var corner = mb.center + Vector3.Scale(mb.extents, new Vector3((i & 1) == 0 ? -1 : 1, (i & 2) == 0 ? -1 : 1, (i & 4) == 0 ? -1 : 1));
                    var p = transform.InverseTransformPoint(mf.transform.TransformPoint(corner));
                    if (any) lb.Encapsulate(p); else { lb = new Bounds(p, Vector3.zero); any = true; }
                }
            }
            return any ? lb : new Bounds(Vector3.zero, Vector3.one);
        }

        Bounds WorldBounds()
        {
            var rs = GetComponentsInChildren<Renderer>();
            if (rs.Length == 0) return new Bounds(transform.position, Vector3.one);
            var b = rs[0].bounds;
            foreach (var r in rs) b.Encapsulate(r.bounds);
            return b;
        }

        // ---- for testing without a headset ----
        public void SimulateGrab(Transform hand) => OnGrab(new GrabHand { side = HandSide.Right, rayOrigin = hand, hold = hand, isNear = true });
        public void SimulateRelease() => OnRelease(default);
    }
}
