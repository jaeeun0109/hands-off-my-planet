using System.Collections.Generic;
using UnityEngine;

namespace HandsOffMyPlanet.Gameplay
{
    /// <summary>
    /// 테라포밍: 맵 위 초록 땅(마을)과 공격당한 땅을 칸 지도로 들고 그려 준다.
    ///
    ///   웨이브마다 : 그 웨이브 도안(마을 배치)의 초록 원(Map/Village/Greenery/VillageGrassGround)이 초록 땅.
    ///                새 배치로 바뀌면 ResetGreen()으로 다시 그림.
    ///   웨이브 중  : 외계인이 마을 물건을 때리면 그 자리 초록이 벗겨져 주황색 화성 땅이 드러남 (보스는 더 넓게).
    ///                (오버레이 셰이더의 _ScarReveal을 끄면 갈색 흙으로 칠함)
    ///   승리       : 맵 전체가 초록으로 퍼짐 (GreenAll).
    ///
    /// 그리기: 지형 타일(Map/Terrain/Tile_*)에 오버레이 재질을 하나 더 붙임 → 파인 땅도 그대로 따라감.
    /// 초록이 벗겨진 곳의 풀·꽃은 숨김.
    /// </summary>
    public class Terraform : MonoBehaviour
    {
        public static Terraform Instance { get; private set; }

        [Header("공격당한 땅")]
        [Tooltip("일반 외계인이 때릴 때 벗겨지는 반지름 (m)")]
        public float alienScar = 3.5f;
        [Tooltip("보스가 때릴 때 벗겨지는 반지름 (m)")]
        public float bossScar = 6f;
        [Tooltip("한 번 때릴 때마다 벗겨지는 정도 (3번쯤 맞으면 완전히 주황)")]
        [Range(0.05f, 1f)] public float scarPerHit = 0.34f;

        [Header("승리 연출")]
        [Tooltip("승리 때 풀·꽃을 새로 심는 간격 (m²마다 하나)")]
        public float propSpacing = 24f;

        [Header("그리기")]
        public Shader overlayShader;
        [Tooltip("초록 땅 텍스처 (지형 윗면과 같은 UV로 깔림). 비우면 셰이더 기본 노이즈 색")]
        public Texture2D grassTexture;
        [Tooltip("칸 지도 해상도 (한 변 칸 수)")]
        public int resolution = 384;

        [Header("Debug (read-only)")]
        [SerializeField] float greenPercent;
        [Tooltip("초록이 건물·나무 바깥으로 더 나가는 여유 (m)")]
        public float greenMargin = 2f;
        [Tooltip("웨이브 1~3: 마을 가운데(모닥불)는 이 반지름(m)까지 무조건 초록")]
        public float greenCore = 6f;

        // ---- grid ----
        int _n;
        float _x0, _z0, _cell, _cellArea;
        float[] _green, _brown;          // current (0..1)
        float[] _from, _to, _start;      // spread animation per cell
        readonly List<int> _animating = new List<int>();
        bool[] _inMap;
        int _inMapCount, _startGreenCells;
        Texture2D _tex;
        Color32[] _pixels;
        bool _dirty;
        Material _mat;
        Vector3 _mapCenter, _village;
        float _mapRadius;

        readonly List<(Renderer r, Material[] mats)> _patched = new List<(Renderer, Material[])>();
        readonly List<Renderer> _hiddenDiscs = new List<Renderer>();

        // grass / flowers of the current village
        readonly List<Transform> _templates = new List<Transform>();
        Transform _propParent;
        readonly List<(Transform t, int cell)> _props = new List<(Transform, int)>();

        /// <summary>맵에서 초록 땅 비율 (%).</summary>
        public float GreenPercent => greenPercent;
        /// <summary>이번 웨이브 시작 때 초록 땅 중 아직 남은 비율 (0..1).</summary>
        public float GreenKept { get; private set; } = 1f;
        public bool IsSpreading => _animating.Count > 0;

        void Awake() => Instance = this;
        void OnDestroy()
        {
            if (Instance == this) Instance = null;
            foreach (var (r, mats) in _patched) if (r) r.sharedMaterials = mats;
            foreach (var r in _hiddenDiscs) if (r) r.forceRenderingOff = false;
            if (_mat) Destroy(_mat);
            if (_tex) Destroy(_tex);
            Health.AnyDamaged -= OnAnyDamaged;
        }

        void Start()
        {
            if (!GameWorld.HasMap) { enabled = false; return; }
            _mapCenter = GameWorld.MapCenter;
            _mapRadius = GameWorld.MapRadius;
            BuildGrid();
            BuildOverlay();
            Health.AnyDamaged += OnAnyDamaged;
            ResetGreen();
        }

        /// <summary>주황 구역들 (외계인이 나오는 곳): 중심, 반지름. 비어 있으면 마을 원 밖이 전부 주황.</summary>
        public readonly List<(Vector3 center, float radius)> OrangeZones = new List<(Vector3, float)>();

        /// <summary>Direction (deg, from the map centre) of the first orange patch, or -1 when there is none.</summary>
        public float FirstZoneAngle
        {
            get
            {
                if (OrangeZones.Count == 0) return -1f;
                var v = OrangeZones[0].center - _mapCenter;
                float a = Mathf.Atan2(v.x, v.z) * Mathf.Rad2Deg;
                return a < 0f ? a + 360f : a;
            }
        }

        /// <summary>
        /// 지금 마을 배치의 초록으로 다시 그림 (공격 자국은 지워짐). 웨이브마다 새 배치가 깔린 뒤 부름.
        ///   zones = 0 : 마을 원판 크기만 초록, 밖은 전부 주황 (웨이브 1~2)
        ///   zones > 0 : 맵 끝까지 초록, 가장자리 zones 곳만 주황 구역 = 외계인이 나오는 곳 (웨이브 3~5).
        ///               radius = 구역 폭(가장자리를 따라 반지름 m), depth = 가장자리에서 안쪽으로 들어오는 깊이(m).
        ///               방향은 집이 적고 서랍장(플레이어) 반대쪽, 여러 곳이면 서로 멀리.
        /// </summary>
        public void ResetGreen(int zones = 0, float radius = 0f, float depth = 0f, float angle = -1f, bool arrange = true) =>
            ResetGreen(new GreenSpec { zones = zones, radius = radius, depth = depth, angle = angle, extraAngle = -1f }, null, arrange);

        /// <summary>One wave's green: everything but orange patches at the rim (zones > 0), or just around its village's things (zones 0).</summary>
        public struct GreenSpec
        {
            public int zones;
            public float radius, depth, angle;
            /// <summary>One more orange patch anywhere on the rim (extraAngle &lt; 0 = none), e.g. to take one arm of the green away.</summary>
            public float extraAngle, extraRadius, extraDepth;
            /// <summary>That wave's village (scene object or prefab): where "around the village" is. Null = the one on the map.</summary>
            public GameObject village;
            /// <summary>The whole map green, no orange at all (ending).</summary>
            public bool all;
        }

        /// <summary>A green worked out for the cells: inside none of its patches, or inside its outline.</summary>
        class GreenLayer
        {
            public List<(Vector3 c, float r)> zones;
            public float[] reach;
            public Vector3 center;
            public bool Green(Terraform t, Vector3 p, int cell)
            {
                if (zones != null)
                {
                    foreach (var (c, r) in zones)
                        if (Flat(p, c) <= r + (t.Noise(cell) - 0.5f) * 6f) return false;
                    return true;
                }
                return t.InOutline(p, center, reach, t.greenCore, cell);
            }
        }

        /// <summary>
        /// This wave's green (own) joined with earlier waves' greens (keep): the green only grows from wave to wave.
        /// OrangeZones (where aliens come from) are the own spec's patches.
        /// </summary>
        public void ResetGreen(GreenSpec own, IList<GreenSpec> keep, bool arrange = true)
        {
            if (_green == null) return;
            _animating.Clear();
            ClearRecession();
            for (int i = 0; i < _green.Length; i++) { _green[i] = 0f; _brown[i] = 0f; }

            foreach (var r in _hiddenDiscs) if (r) r.forceRenderingOff = false;
            _hiddenDiscs.Clear();
            var disc = GameObject.Find("Map/Village/Greenery/VillageGrassGround");
            var edge = GameObject.Find("Map/Village/Greenery/VillageGrassEdge");
            var vil = GameObject.Find("Map/Village");
            _village = vil ? VillageCenter.Of(vil.transform) : _mapCenter;
            var objects = VillageObjects(vil);
            // old flat green discs (older village layouts): the overlay draws the green instead
            foreach (var g in new[] { disc, edge })
            {
                var r = g ? g.GetComponent<Renderer>() : null;
                if (r) { r.forceRenderingOff = true; _hiddenDiscs.Add(r); }
            }

            OrangeZones.Clear();
            OrangeZones.AddRange(ZonesFor(own));
            if (OrangeZones.Count > 0 && vil && arrange) KeepHousesOutOfZones(vil);   // the orange stays the full size: houses step back into the green

            // circle (zones 0): the green hugs everything in the village, seen from the village centre
            var layers = new List<GreenLayer>
            {
                own.all ? new GreenLayer { zones = new List<(Vector3, float)>() } :   // no patches = green everywhere
                OrangeZones.Count > 0
                    ? new GreenLayer { zones = new List<(Vector3, float)>(OrangeZones) }
                    : new GreenLayer { reach = Outline(_village, objects), center = _village }
            };
            if (keep != null)
                foreach (var s in keep)
                {
                    var z = ZonesFor(s);
                    if (z.Count > 0) { layers.Add(new GreenLayer { zones = z }); continue; }
                    if (!s.village) continue;
                    var c = Placed(s.village.transform, VillageCenter.Of(s.village.transform), vil);
                    layers.Add(new GreenLayer { reach = Outline(c, VillageObjects(s.village, vil)), center = c });
                }

            _startGreenCells = 0;
            for (int i = 0; i < _green.Length; i++)
            {
                if (!_inMap[i]) continue;
                var p = CellPos(i);
                bool green = false;
                foreach (var l in layers) if (l.Green(this, p, i)) { green = true; break; }
                if (!green) continue;
                _green[i] = 1f;
                _startGreenCells++;
            }

            if (OrangeZones.Count > 0 && vil && arrange) ClearOrange(vil);
            CollectProps();
            foreach (var (t, cell) in _props)   // grass / flowers left in the orange patch
                if (t && cell >= 0 && _green[cell] < 0.5f) t.gameObject.SetActive(false);
            Recount();
            _dirty = true;
        }

        /// <summary>
        /// Houses standing in an orange patch move straight back out of it (toward the map centre),
        /// then houses that now bump into each other are spread apart again, never back into the orange.
        /// </summary>
        void KeepHousesOutOfZones(GameObject vil)
        {
            var hs = new List<(Transform t, float r)>();
            foreach (var d in vil.GetComponentsInChildren<Destructible>())
                if (d && d.kind == TargetKind.House) hs.Add((d.transform, SizeOf(d.transform) * 1.15f));
            var pos = new Vector3[hs.Count];
            for (int i = 0; i < hs.Count; i++) pos[i] = hs[i].t.position;

            const float edgeRoom = 4f;   // the zone's ragged edge is ±3 m
            void OutOfZones(int i)
            {
                foreach (var (c, r) in OrangeZones)
                {
                    var v = pos[i] - c; v.y = 0f;
                    float need = r + hs[i].r + edgeRoom;
                    if (v.magnitude >= need) continue;
                    var dir = v.magnitude > 0.01f ? v.normalized : (_mapCenter - c).normalized;
                    var to = c + dir * need;
                    pos[i] = new Vector3(to.x, pos[i].y, to.z);
                }
            }

            for (int i = 0; i < hs.Count; i++) OutOfZones(i);
            for (int it = 0; it < 300; it++)
            {
                bool moved = false;
                for (int a = 0; a < hs.Count; a++)
                    for (int b = a + 1; b < hs.Count; b++)
                    {
                        var d = pos[b] - pos[a]; d.y = 0f;
                        float need = hs[a].r + hs[b].r + VillageLayouts.houseGap, m = d.magnitude;
                        if (m >= need) continue;
                        var dir = m > 0.01f ? d / m : new Vector3(Mathf.Sin(a + b), 0f, Mathf.Cos(a + b));
                        pos[a] -= dir * (need - m) * 0.5f;
                        pos[b] += dir * (need - m) * 0.5f;
                        moved = true;
                    }
                for (int i = 0; i < hs.Count; i++)
                {
                    OutOfZones(i);
                    // stay on the map
                    var v = pos[i] - _mapCenter; v.y = 0f;
                    float max = _mapRadius - hs[i].r - 2f;
                    if (v.magnitude > max) pos[i] = new Vector3(_mapCenter.x + v.normalized.x * max, pos[i].y, _mapCenter.z + v.normalized.z * max);
                }
                if (!moved) break;
            }

            // no room left for some: the outer one of a pair still touching is left out
            var drop = new bool[hs.Count];
            for (int a = 0; a < hs.Count; a++)
                for (int b = a + 1; b < hs.Count; b++)
                {
                    if (drop[a] || drop[b]) continue;
                    var d = pos[b] - pos[a]; d.y = 0f;
                    if (d.magnitude >= (hs[a].r + hs[b].r) * 0.72f) continue;   // really on top of each other
                    int outer = Flat(pos[a], _mapCenter) > Flat(pos[b], _mapCenter) ? a : b;
                    drop[outer] = true;
                }

            int dropped = 0;
            for (int i = 0; i < hs.Count; i++)
            {
                var t = hs[i].t;
                if (drop[i]) { t.gameObject.SetActive(false); Destroy(t.gameObject); dropped++; continue; }
                var to = pos[i];
                if (GameWorld.TryGroundPoint(t.position, out var g0) && GameWorld.TryGroundPoint(to, out var g1)) to.y = t.position.y - g0.y + g1.y;
                t.position = to;
            }
            if (dropped > 0) Debug.Log($"Terraform: {dropped} house(s) left out (no room beside the orange patches)");
        }

        /// <summary>Trees, bushes and props standing on the orange are taken away (nothing floats alone in the orange).</summary>
        void ClearOrange(GameObject vil)
        {
            // houses may have stepped back onto trees: those trees go too
            var houses = new List<(Vector3 p, float r)>();
            foreach (var d in vil.GetComponentsInChildren<Destructible>())
                if (d && d.kind == TargetKind.House) houses.Add((d.transform.position, SizeOf(d.transform)));
            bool UnderHouse(Vector3 p)
            {
                foreach (var (hp, hr) in houses) if (Flat(p, hp) < hr + 0.5f) return true;
                return false;
            }

            var gone = new List<GameObject>();
            foreach (var d in vil.GetComponentsInChildren<Destructible>())
                if (d && d.kind != TargetKind.House && d.kind != TargetKind.Turret && (!IsGreenCell(d.transform.position) || UnderHouse(d.transform.position))) gone.Add(d.gameObject);
            foreach (var n in new[] { "Greenery/Bushes", "Greenery/Trees", "PlazaProps" })
            {
                var g = vil.transform.Find(n);
                if (g) foreach (Transform t in g) if (!IsGreenCell(t.position) || UnderHouse(t.position)) gone.Add(t.gameObject);
            }
            foreach (var g in gone)
            {
                if (!g) continue;
                g.SetActive(false);
                Destroy(g);
            }
        }

        bool IsGreenCell(Vector3 p) { int c = CellOf(p); return c >= 0 && _green[c] >= 0.5f; }

        const int Bins = 180;
        static int Bin(Vector3 v) => ((Mathf.RoundToInt(Mathf.Atan2(v.x, v.z) * Mathf.Rad2Deg / 360f * Bins) % Bins) + Bins) % Bins;

        /// <summary>
        /// Outline around `center`: for every direction, how far out the green must go to cover the objects
        /// there (their size + greenMargin), softened so it is one smooth connected blob.
        /// </summary>
        float[] Outline(Vector3 center, List<(Vector3 p, float size, bool house)> objs)
        {
            var reach = new float[Bins];
            foreach (var o in objs)
            {
                var v = o.p - center; v.y = 0f;
                float d = v.magnitude, pad = o.size + greenMargin;
                float half = Mathf.Atan2(pad, Mathf.Max(0.5f, d)) * Mathf.Rad2Deg;   // closer = covers more degrees
                float ang = Mathf.Atan2(v.x, v.z) * Mathf.Rad2Deg;
                for (float a = -half; a <= half; a += 360f / Bins)
                {
                    int b = ((Mathf.RoundToInt((ang + a) / 360f * Bins) % Bins) + Bins) % Bins;
                    // the far side of the object's round footprint in this direction
                    float off = d * Mathf.Sin(a * Mathf.Deg2Rad);
                    float r = d * Mathf.Cos(a * Mathf.Deg2Rad) + Mathf.Sqrt(Mathf.Max(0f, pad * pad - off * off));
                    reach[b] = Mathf.Max(reach[b], r);
                }
            }
            var soft = new float[Bins];
            for (int b = 0; b < Bins; b++)
            {
                float m = reach[b];
                for (int k = 1; k <= 10; k++)
                    m = Mathf.Max(m, reach[(b + k) % Bins] - k * 0.9f, reach[(b - k + Bins) % Bins] - k * 0.9f);
                soft[b] = m;
            }
            return soft;
        }

        bool InOutline(Vector3 p, Vector3 center, float[] reach, float core, int cell)
        {
            var v = p - center; v.y = 0f;
            return v.magnitude <= Mathf.Max(core, reach[Bin(v)]) + (Noise(cell) - 0.5f) * 2.5f;
        }

        /// <summary>
        /// The village's things: buildings, trees, bushes, props (not fences, grass, flowers), with their size.
        /// A village prefab (not in the scene) is read as if it stood where `placeAs` (the map's village) stands.
        /// </summary>
        static List<(Vector3 p, float size, bool house)> VillageObjects(GameObject vil, GameObject placeAs = null)
        {
            var list = new List<(Vector3, float, bool)>();
            if (!vil) return list;
            var root = vil.transform;
            foreach (var d in vil.GetComponentsInChildren<Destructible>())
                if (d && d.kind != TargetKind.Fence) list.Add((Placed(root, d.transform.position, placeAs), SizeOf(d.transform), d.kind == TargetKind.House));
            foreach (var n in new[] { "Greenery/Bushes", "Greenery/Trees", "PlazaProps" })
            {
                var g = root.Find(n);
                if (g) foreach (Transform t in g) list.Add((Placed(root, t.position, placeAs), SizeOf(t), false));
            }
            return list;
        }

        /// <summary>A point of a village prefab, moved to where the map's village stands (scene objects stay where they are).</summary>
        static Vector3 Placed(Transform villageRoot, Vector3 p, GameObject placeAs)
        {
            if (villageRoot.gameObject.scene.IsValid() || !placeAs) return p;
            return placeAs.transform.TransformPoint(villageRoot.InverseTransformPoint(p));
        }

        /// <summary>The orange patches of one wave's spec (evenly spaced ones + the extra one).</summary>
        List<(Vector3 c, float r)> ZonesFor(GreenSpec s)
        {
            var list = new List<(Vector3, float)>();
            if (s.zones > 0 && s.radius > 0f)
                PlaceOrangeZones(list, s.zones, s.radius, Mathf.Clamp(s.depth, 1f, s.radius * 1.5f), s.angle);
            if (s.extraAngle >= 0f && s.extraRadius > 0f)
                list.Add((ZoneCenter(s.extraAngle * Mathf.Deg2Rad, s.extraRadius, Mathf.Clamp(s.extraDepth, 1f, s.extraRadius * 1.5f)), s.extraRadius));
            return list;
        }

        /// <summary>Footprint radius on the ground (m), from its renderers (from its meshes for a prefab).</summary>
        static float SizeOf(Transform t)
        {
            if (!t.gameObject.scene.IsValid()) return SizeOfAsset(t);
            bool any = false;
            var b = new Bounds(t.position, Vector3.zero);
            foreach (var r in t.GetComponentsInChildren<Renderer>())
            {
                if (!any) { b = r.bounds; any = true; } else b.Encapsulate(r.bounds);
            }
            if (!any) return 1f;
            var c = b.center - t.position; c.y = 0f;
            return Mathf.Clamp(Mathf.Max(b.extents.x, b.extents.z) * 0.85f + c.magnitude, 0.5f, 7f);
        }

        /// <summary>SizeOf for a prefab's object (its renderers have no bounds outside a scene): from its meshes.</summary>
        static float SizeOfAsset(Transform t)
        {
            bool any = false;
            var b = new Bounds(t.position, Vector3.zero);
            foreach (var mf in t.GetComponentsInChildren<MeshFilter>())
            {
                if (!mf.sharedMesh) continue;
                var mb = mf.sharedMesh.bounds;
                var m = mf.transform.localToWorldMatrix;
                for (int k = 0; k < 8; k++)
                {
                    var corner = mb.center + Vector3.Scale(mb.extents, new Vector3((k & 1) == 0 ? -1 : 1, (k & 2) == 0 ? -1 : 1, (k & 4) == 0 ? -1 : 1));
                    var w = m.MultiplyPoint3x4(corner);
                    if (!any) { b = new Bounds(w, Vector3.zero); any = true; } else b.Encapsulate(w);
                }
            }
            if (!any) return 1f;
            var c = b.center - t.position; c.y = 0f;
            return Mathf.Clamp(Mathf.Max(b.extents.x, b.extents.z) * 0.85f + c.magnitude, 0.5f, 7f);
        }

        /// <summary>
        /// `count` orange patches spread evenly around the map edge (2 = opposite sides, 3 = every 120°),
        /// the whole set turned so the fewest houses / trees end up inside them.
        /// </summary>
        void PlaceOrangeZones(List<(Vector3 c, float r)> into, int count, float radius, float depth, float angleDeg = -1f)
        {
            float step = Mathf.PI * 2f / count;
            if (angleDeg >= 0f)   // fixed direction (saved with the wave's layout)
            {
                for (int z = 0; z < count; z++)
                    into.Add((ZoneCenter(angleDeg * Mathf.Deg2Rad + z * step, radius, depth), radius));
                return;
            }
            var village = GameObject.Find("Map/Village");
            var things = village ? village.GetComponentsInChildren<Destructible>() : new Destructible[0];
            float bestOffset = 0f, bestScore = float.MaxValue;
            for (int k = 0; k < 72; k++)
            {
                float off = k * step / 72f;
                float score = 0f;
                for (int z = 0; z < count; z++)
                {
                    var c = ZoneCenter(off + z * step, radius, depth);
                    foreach (var d in things)
                    {
                        if (!d || d.kind == TargetKind.Fence) continue;
                        if (Flat(d.transform.position, c) > radius + 2f) continue;
                        score += d.kind == TargetKind.House ? 10f : 1f;
                    }
                }
                if (score < bestScore) { bestScore = score; bestOffset = off; }
            }
            for (int z = 0; z < count; z++)
                into.Add((ZoneCenter(bestOffset + z * step, radius, depth), radius));
        }

        // centre outside the rim: the patch is `depth` deep from the map edge and wide along it
        Vector3 ZoneCenter(float a, float radius, float depth) =>
            _mapCenter + new Vector3(Mathf.Sin(a), 0f, Mathf.Cos(a)) * (_mapRadius + radius - depth);

        // ---------------- grid ----------------

        void BuildGrid()
        {
            _inMapCount = 0;
            _n = Mathf.Clamp(resolution, 64, 1024);
            float half = _mapRadius + 2f;
            _x0 = _mapCenter.x - half;
            _z0 = _mapCenter.z - half;
            _cell = half * 2f / _n;
            _cellArea = _cell * _cell;
            int count = _n * _n;
            _green = new float[count]; _brown = new float[count];
            _from = new float[count]; _to = new float[count]; _start = new float[count];
            _claimed = new bool[count];
            _ragged = new float[count];
            for (int i = 0; i < count; i++) _ragged[i] = -1f;   // filled on first use (only cells near attacks)
            _inMap = new bool[count];
            for (int i = 0; i < count; i++)
            {
                _inMap[i] = Flat(CellPos(i), _mapCenter) <= _mapRadius - 0.5f;
                if (_inMap[i]) _inMapCount++;
            }
            _tex = new Texture2D(_n, _n, TextureFormat.RGBA32, false, true)
            {
                name = "TerraformMask", wrapMode = TextureWrapMode.Clamp, filterMode = FilterMode.Bilinear
            };
            _pixels = new Color32[count];
        }

        Vector3 CellPos(int i) => new Vector3(_x0 + (i % _n + 0.5f) * _cell, 0f, _z0 + (i / _n + 0.5f) * _cell);
        int CellOf(Vector3 p)
        {
            int x = Mathf.FloorToInt((p.x - _x0) / _cell), z = Mathf.FloorToInt((p.z - _z0) / _cell);
            return x < 0 || z < 0 || x >= _n || z >= _n ? -1 : z * _n + x;
        }
        static float Flat(Vector3 a, Vector3 b) { a.y = b.y = 0f; return Vector3.Distance(a, b); }
        float Noise(int i)
        {
            var p = CellPos(i);
            return Mathf.PerlinNoise(p.x * 0.09f + 13.1f, p.z * 0.09f + 7.7f);
        }

        // ---------------- drawing ----------------

        void SetGrass(Material m)
        {
            m.SetTexture("_GrassTex", grassTexture);
            m.SetFloat("_UseGrassTex", grassTexture ? 1f : 0f);
        }

        void BuildOverlay()
        {
            if (!overlayShader) overlayShader = Shader.Find("HandsOffMyPlanet/TerraformOverlay");
            if (!overlayShader) { Debug.LogWarning("Terraform: overlay shader missing"); return; }
            _mat = new Material(overlayShader) { name = "TerraformOverlay (runtime)" };
            SetGrass(_mat);
            _mat.SetTexture("_Mask", _tex);
            _mat.SetVector("_MaskRect", new Vector4(_x0, _z0, 1f / (_cell * _n), 1f / (_cell * _n)));

            var terrain = GameObject.Find("Map/Terrain");
            if (!terrain) return;
            foreach (var r in terrain.GetComponentsInChildren<MeshRenderer>(true))
            {
                if (!r.name.StartsWith("Tile")) continue;
                var mats = r.sharedMaterials;
                _patched.Add((r, mats));
                var more = new Material[mats.Length + 1];
                mats.CopyTo(more, 0);
                more[mats.Length] = _mat;   // one extra slot = the whole mesh drawn again with the overlay
                r.sharedMaterials = more;
            }
        }

        void Upload()
        {
            for (int i = 0; i < _pixels.Length; i++)
                _pixels[i] = new Color32((byte)(Mathf.Clamp01(_green[i]) * 255f), (byte)(Mathf.Clamp01(_brown[i]) * 255f), 0, 255);
            _tex.SetPixels32(_pixels);
            _tex.Apply(false);
            _dirty = false;
        }

        float _nextUpload;
        void Update()
        {
            if (_animating.Count > 0) Animate();
            if ((_fronts.Count > 0 || _fading.Count > 0) && Time.time >= _nextRecede)
            {
                StepRecession(Mathf.Min(0.25f, Time.time - _lastRecede));
                _lastRecede = Time.time;
                _nextRecede = Time.time + 0.05f;
            }
            if (_dirty && Time.unscaledTime >= _nextUpload)
            {
                Upload();
                _nextUpload = Time.unscaledTime + 0.05f;
            }
        }

        void Animate()
        {
            float now = Time.time;
            HashSet<int> greened = null;
            for (int k = _animating.Count - 1; k >= 0; k--)
            {
                int i = _animating[k];
                float t = Mathf.Clamp01((now - _start[i]) / 0.7f);
                _green[i] = Mathf.Lerp(_from[i], _to[i], Mathf.SmoothStep(0f, 1f, t));
                if (t >= 1f)
                {
                    _animating.RemoveAt(k);
                    if (_to[i] > 0.5f) { PlantProp(i); (greened ??= new HashSet<int>()).Add(i); }
                }
            }
            if (greened != null) ShowPropsOn(greened);
            _dirty = true;
            if (_animating.Count == 0) Recount();
        }

        int _greenCells;
        /// <summary>Full count over the grid (after a big change: new board, green spreading).</summary>
        void Recount()
        {
            int g = 0;
            for (int i = 0; i < _green.Length; i++) if (_inMap[i] && _green[i] > 0.5f && _brown[i] < 0.5f) g++;
            _greenCells = g;
            SetGreenStats();
        }

        void SetGreenStats()
        {
            greenPercent = _inMapCount > 0 ? 100f * _greenCells / _inMapCount : 0f;
            GreenKept = _startGreenCells > 0 ? Mathf.Clamp01((float)_greenCells / _startGreenCells) : 1f;
        }

        // ---------------- attacked ground ----------------

        void OnAnyDamaged(Health h, float amount, GameObject attacker)
        {
            if (!(h is Destructible d) || !attacker) return;
            if (!attacker.TryGetComponent<EnemyAI>(out var ai)) return;
            // centred on the spot of the object that was hit: only the ground around that one object goes
            var hit = d.ClosestPoint(attacker.transform.position);
            Scar(hit, ai.role == EnemyAI.Role.Boss ? bossScar : alienScar, scarPerHit);
        }

        // ---- receding green (Zerg-creep style): the green edge near the attack pulls back, ragged ----
        class Front
        {
            public Vector3 p; public float budget, reach;
            // cells waiting to go, cheapest first (cost grows along a ragged path → tendrils, not a round bite)
            public readonly SortedSet<(float cost, int cell)> open = new SortedSet<(float, int)>();
            public readonly Dictionary<int, float> seen = new Dictionary<int, float>();
            public bool seeded;
        }
        readonly List<Front> _fronts = new List<Front>();
        readonly List<int> _fading = new List<int>();
        bool[] _claimed;
        float _nextRecede, _lastRecede;
        readonly List<(float score, int cell)> _cand = new List<(float, int)>();

        [Header("초록이 물러남 (저그 점막처럼)")]
        [Tooltip("공격 한 번에 사라지는 초록 넓이 = scarPerHit × π × (alienScar/bossScar)²")]
        public float recedeSpeed = 120f;   // m² per second per attacked spot
        [Tooltip("맞은 물체에서 땅이 벗겨지는 최대 거리 (m). 그 밖의 땅·풀은 그대로. 0 = 흉터 반경의 1.5배 (일반 약 5m, 보스 9m)")]
        public float recedeReach = 0f;

        bool Alive(int i) => _inMap[i] && _green[i] >= 0.5f && _brown[i] < 0.5f && !_claimed[i];

        void ClearRecession()
        {
            _fronts.Clear();
            _fading.Clear();
            if (_claimed != null) System.Array.Clear(_claimed, 0, _claimed.Length);
        }

        /// <summary>
        /// Attacked at p: the green around there recedes, eaten from its edge inward with a ragged border
        /// (not a round bite). radius × amount says how much ground goes.
        /// </summary>
        public void Scar(Vector3 p, float radius, float amount)
        {
            if (_green == null || CellOf(p) < 0) return;
            float area = amount * Mathf.PI * radius * radius;
            foreach (var f in _fronts)
                if (Flat(f.p, p) < radius * 0.5f) { f.budget += area; return; }   // same spot keeps eating
            _fronts.Add(new Front { p = p, budget = area, reach = recedeReach > 0f ? recedeReach : radius * 1.5f });
        }

        // ragged, tendril-like edge: two octaves of noise. Fixed per cell, so worked out once and kept
        float[] _ragged;
        float Ragged(int i)
        {
            float v = _ragged[i];
            if (v >= 0f) return v;
            var q = CellPos(i);
            v = Mathf.PerlinNoise(q.x * 0.35f + 3.3f, q.z * 0.35f + 9.1f) * 0.65f
              + Mathf.PerlinNoise(q.x * 1.1f + 17f, q.z * 1.1f + 1.7f) * 0.35f;
            _ragged[i] = v;
            return v;
        }

        /// <summary>
        /// Where a front starts eating: the green edge near the attack (nearest first);
        /// no edge within reach → a hole opens right at the attack.
        /// </summary>
        void Seed(Front f)
        {
            f.seeded = true;
            int c = CellOf(f.p);
            if (c < 0) return;
            int cx = c % _n, cz = c / _n, rc = Mathf.CeilToInt(f.reach / _cell);
            for (int z = Mathf.Max(1, cz - rc); z <= Mathf.Min(_n - 2, cz + rc); z++)
                for (int x = Mathf.Max(1, cx - rc); x <= Mathf.Min(_n - 2, cx + rc); x++)
                {
                    int i = z * _n + x;
                    if (!Alive(i)) continue;
                    if (Alive(i - 1) && Alive(i + 1) && Alive(i - _n) && Alive(i + _n)) continue;   // not on the edge
                    float d = Flat(CellPos(i), f.p);
                    if (d > f.reach) continue;
                    float cost = d * 0.6f + Ragged(i) * 2f;
                    f.seen[i] = cost;
                    f.open.Add((cost, i));
                }
            if (f.open.Count == 0 && Alive(c)) { f.seen[c] = 0f; f.open.Add((0f, c)); }
        }

        void StepRecession(float dt)
        {
            // cells already given up fade from green to orange
            bool crossed = false;
            for (int k = _fading.Count - 1; k >= 0; k--)
            {
                int i = _fading[k];
                float before = _brown[i];
                _brown[i] = Mathf.Min(1f, _brown[i] + dt * 2.5f);
                if (before < 0.5f && _brown[i] >= 0.5f)
                {
                    crossed = true;
                    if (_inMap[i] && _green[i] > 0.5f) _greenCells--;   // counted as we go, not over the whole grid
                }
                if (_brown[i] >= 1f) _fading.RemoveAt(k);
            }
            if (_fading.Count > 0 || crossed) _dirty = true;

            for (int fi = _fronts.Count - 1; fi >= 0; fi--)
            {
                var f = _fronts[fi];
                if (!f.seeded) Seed(f);
                int want = Mathf.Min(Mathf.CeilToInt(f.budget / _cellArea), Mathf.CeilToInt(recedeSpeed * dt / _cellArea));
                int take = 0;
                while (take < want && f.open.Count > 0)
                {
                    var (cost, i) = f.open.Min;
                    f.open.Remove(f.open.Min);
                    if (!Alive(i)) continue;
                    _claimed[i] = true;
                    _fading.Add(i);
                    take++;
                    int x = i % _n, z = i / _n;
                    for (int dz = -1; dz <= 1; dz++)
                        for (int dx = -1; dx <= 1; dx++)
                        {
                            if (dx == 0 && dz == 0) continue;
                            int nx = x + dx, nz = z + dz;
                            if (nx < 0 || nz < 0 || nx >= _n || nz >= _n) continue;
                            int j = nz * _n + nx;
                            if (!Alive(j)) continue;
                            if (Flat(CellPos(j), f.p) > f.reach) continue;   // stays around the object that was hit
                            // ragged cost: cheap noise valleys race ahead as tendrils, ridges lag behind
                            float r = Ragged(j);
                            float c = cost + _cell * (dx != 0 && dz != 0 ? 1.414f : 1f) * (0.15f + 3f * r * r * r);
                            if (f.seen.TryGetValue(j, out var old) && old <= c) continue;
                            f.seen[j] = c;
                            f.open.Add((c, j));
                        }
                }
                f.budget -= take * _cellArea;
                if (f.budget <= 0f || f.open.Count == 0) _fronts.RemoveAt(fi);
            }

            if (crossed)
            {
                foreach (var (t, cell) in _props)
                    if (t && t.gameObject.activeSelf && cell >= 0 && _brown[cell] >= 0.5f) t.gameObject.SetActive(false);
                SetGreenStats();
            }
        }

        // ---------------- victory ----------------

        /// <summary>승리: 맵 전체가 초록으로 (마을에서 가까운 곳부터 퍼져 나감).</summary>
        public void GreenAll(float seconds = 6f)
        {
            if (_green == null) return;
            _animating.Clear();
            ClearRecession();
            for (int i = 0; i < _brown.Length; i++) _brown[i] = 0f;
            var dist = DistanceToGreen();
            float max = 1f;
            for (int i = 0; i < dist.Length; i++) if (_inMap[i] && dist[i] < 1e8f) max = Mathf.Max(max, dist[i]);
            for (int i = 0; i < _green.Length; i++)
                if (_inMap[i] && _green[i] < 0.5f)
                {
                    _from[i] = _green[i];
                    _to[i] = 1f;
                    _start[i] = Time.time + (dist[i] < 1e8f ? dist[i] / max : 1f) * seconds;
                    _animating.Add(i);
                }
            RefreshProps();
            _dirty = true;
        }

        /// <summary>(A 추가) 패배: 초록 땅과 그 위에 자란 나무가 다 사라지고 주황 땅만 남음.</summary>
        public void ClearAll(float seconds = 1.5f)
        {
            if (_green == null) return;
            _animating.Clear();
            ClearRecession();
            for (int i = 0; i < _brown.Length; i++) _brown[i] = 0f;
            for (int i = 0; i < _green.Length; i++)
                if (_green[i] > 0f)
                {
                    _from[i] = _green[i];
                    _to[i] = 0f;
                    _start[i] = Time.time + Random.Range(0f, seconds);
                    _animating.Add(i);
                }
            foreach (var (t, _) in _props) if (t) t.gameObject.SetActive(false);
            _dirty = true;
        }

        /// <summary>Distance (m) from every cell to the nearest green cell (chamfer distance transform).</summary>
        float[] DistanceToGreen()
        {
            const float INF = 1e9f;
            var d = new float[_green.Length];
            for (int i = 0; i < d.Length; i++) d[i] = _green[i] >= 0.5f ? 0f : INF;
            float a = _cell, b = _cell * 1.4142f;
            for (int z = 0; z < _n; z++)
                for (int x = 0; x < _n; x++)
                {
                    int i = z * _n + x;
                    if (x > 0) d[i] = Mathf.Min(d[i], d[i - 1] + a);
                    if (z > 0)
                    {
                        d[i] = Mathf.Min(d[i], d[i - _n] + a);
                        if (x > 0) d[i] = Mathf.Min(d[i], d[i - _n - 1] + b);
                        if (x < _n - 1) d[i] = Mathf.Min(d[i], d[i - _n + 1] + b);
                    }
                }
            for (int z = _n - 1; z >= 0; z--)
                for (int x = _n - 1; x >= 0; x--)
                {
                    int i = z * _n + x;
                    if (x < _n - 1) d[i] = Mathf.Min(d[i], d[i + 1] + a);
                    if (z < _n - 1)
                    {
                        d[i] = Mathf.Min(d[i], d[i + _n] + a);
                        if (x < _n - 1) d[i] = Mathf.Min(d[i], d[i + _n + 1] + b);
                        if (x > 0) d[i] = Mathf.Min(d[i], d[i + _n - 1] + b);
                    }
                }
            return d;
        }

        // ---------------- grass / flowers ----------------

        void CollectProps()
        {
            _templates.Clear();
            _props.Clear();
            _propParent = null;
            _ownField = false;
            foreach (var n in new[] { "Grass", "Flowers", FieldGroup })
            {
                var g = GameObject.Find("Map/Village/Greenery/" + n);
                if (!g) continue;
                if (n == FieldGroup) { _ownField = g.transform.childCount > 0; if (!_propParent) _propParent = g.transform; foreach (Transform t in g.transform) _props.Add((t, CellOf(t.position))); continue; }
                if (!_propParent) _propParent = g.transform;
                foreach (Transform t in g.transform)
                {
                    if (_templates.Count < 40) _templates.Add(t);
                    _props.Add((t, CellOf(t.position)));
                }
            }
        }

        /// <summary>(A 추가) Greenery group of flowers laid over the whole map (ending village prefab): hidden until the green reaches them.</summary>
        public const string FieldGroup = "FieldFlowers";
        bool _ownField;   // the village has its own map-wide flowers: no random planting

        /// <summary>(A 추가) Cells that just turned green: their hidden flowers / grass come up.</summary>
        void ShowPropsOn(HashSet<int> cells)
        {
            foreach (var (t, cell) in _props)
                if (t && !t.gameObject.activeSelf && cells.Contains(cell) && _brown[cell] < 0.5f)
                {
                    var s = t.localScale;
                    t.gameObject.SetActive(true);
                    StartCoroutine(PopProp(t, s));
                }
        }

        void PlantProp(int i)
        {
            if (_ownField || _templates.Count == 0 || !_propParent) return;
            if (Random.value > _cellArea / Mathf.Max(1f, propSpacing)) return;
            var p = CellPos(i) + new Vector3(Random.Range(-0.5f, 0.5f), 0f, Random.Range(-0.5f, 0.5f)) * _cell;
            if (!GameWorld.TryGroundPoint(p, out var g) || g.y > _mapCenter.y + 2f) return;   // not on mountains
            var tpl = _templates[Random.Range(0, _templates.Count)];
            if (!tpl) return;
            var t = Instantiate(tpl, g, Quaternion.Euler(0f, Random.Range(0f, 360f), 0f), _propParent);
            t.gameObject.SetActive(true);
            var s = tpl.localScale * Random.Range(0.8f, 1.15f);
            _props.Add((t, i));
            StartCoroutine(PopProp(t, s));
        }

        System.Collections.IEnumerator PopProp(Transform t, Vector3 s)
        {
            float t0 = Time.time;
            while (t && Time.time - t0 < 0.5f)
            {
                t.localScale = s * Mathf.SmoothStep(0.05f, 1f, (Time.time - t0) / 0.5f);
                yield return null;
            }
            if (t) t.localScale = s;
        }

        void HideProps(Vector3 p, float radius)
        {
            foreach (var (t, cell) in _props)
                if (t && t.gameObject.activeSelf && Flat(t.position, p) <= radius && cell >= 0 && _brown[cell] >= 0.5f)
                    t.gameObject.SetActive(false);
        }

        void RefreshProps()
        {
            foreach (var (t, cell) in _props)
                if (t && cell >= 0) t.gameObject.SetActive(_brown[cell] < 0.5f && _green[cell] >= 0.5f);   // (A) not before the green reaches it
        }

        /// <summary>Green (not torn up) at p?</summary>
        public bool IsGreen(Vector3 p)
        {
            if (_green == null) return false;
            int c = CellOf(p);
            return c >= 0 && _green[c] >= 0.5f && _brown[c] < 0.5f;
        }

        /// <summary>The green map is there (play, or the editor preview).</summary>
        public bool HasGreenMap => _green != null;

        /// <summary>Any green within `margin` (m) of p: the village's ground (no digging, no turrets there).</summary>
        public bool IsGreenNear(Vector3 p, float margin)
        {
            if (IsGreen(p)) return true;
            if (margin <= 0.01f) return false;
            for (float r = Mathf.Min(margin, _cell * 2f); ; r = Mathf.Min(margin, r + _cell * 2f))
            {
                int steps = Mathf.Clamp(Mathf.CeilToInt(2f * Mathf.PI * r / (_cell * 1.5f)), 8, 64);
                for (int k = 0; k < steps; k++)
                {
                    float a = k * Mathf.PI * 2f / steps;
                    if (IsGreen(p + new Vector3(Mathf.Cos(a) * r, 0f, Mathf.Sin(a) * r))) return true;
                }
                if (r >= margin) return false;
            }
        }
    }
}
