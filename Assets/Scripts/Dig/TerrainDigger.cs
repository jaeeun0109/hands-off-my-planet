using System.Collections.Generic;
using HandsOffMyPlanet.Gameplay;
using HandsOffMyPlanet.VR;
using Unity.AI.Navigation;
using Unity.Jobs;
using UnityEngine;

namespace HandsOffMyPlanet.Dig
{
    // 손가락이 땅에 들어간 깊이만큼 지형 타일을 판다. (AI 작성)
    // 높이는 1m 격자에 저장하고, 바뀐 타일만 정점을 고친다. 콜라이더는 손을 뗀 뒤 백그라운드에서 다시 만든다.
    // 손 위치는 팀원의 HandRigInput(실제 추적 위치)에서 읽는다. 보이는 손 뼈는 HandSurfaceBlocker가 땅 위로 밀어 올리기 때문.
    public class TerrainDigger : MonoBehaviour
    {
        [Header("손")]
        [Tooltip("비워 두면 씬에서 켜져 있는 HandRigInput(XRIHandRigInput)을 쓴다.")]
        [SerializeField] HandRigInput input;

        [Header("지형")]
        [Tooltip("Terrain.fbx를 씬에 놓은 오브젝트. 이름이 Tile_로 시작하는 자식을 판다.")]
        [SerializeField] Transform terrainRoot;
        [SerializeField] float terrainRadius = 120f;
        [SerializeField] float gridStep = 1f;
        [Tooltip("(안 씀) 예전 마을 원. 이제 초록 땅이냐로 판단함 (GameWorld.InVillage)")]
        [SerializeField] Renderer villageArea;
        [Tooltip("이름이 이걸로 시작하는 지형 조각(산) 주변은 못 판다. 나중에 Unblock으로 풀 수 있다.")]
        [SerializeField] string blockedPartPrefix = "Mountain";
        [Tooltip("산 둘레에서 이만큼(지형 기준) 더 떨어져야 판다")]
        [SerializeField] float blockedMargin = 2f;

        [Header("파기 (지형 기준 단위)")]
        [SerializeField] float maxDepth = 4f;
        [Tooltip("구덩이 반지름")]
        [SerializeField] float digRadius = 3f;
        [Tooltip("손끝이 땅 표면보다 이만큼 들어가야 파기 시작한다 (손 떨림으로 소리만 나는 것 막기)")]
        [SerializeField] float startDepth = 0.2f;
        [Tooltip("손끝이 땅 표면보다 이만큼 올라와야 손을 뗀 것으로 본다")]
        [SerializeField] float releaseHeight = 1.5f;
        [Tooltip("팔 수 있는 깊이(maxDepth)보다 이만큼 더 내려가야 땅을 뚫고 지나간 것으로 보고 그만 판다")]
        [SerializeField] float passDepth = 4f;
        [Tooltip("위에서 눌러야 판다: 땅에 들어갈 때 손끝 움직임이 수직에서 이 각도 안이어야 한다")]
        [SerializeField] float pressAngle = 55f;
        [Tooltip("손 떨림 허용: 이 속도(지형 기준 단위/초)까지의 옆 움직임은 각도와 상관없이 봐준다")]
        [SerializeField] float pressSlack = 2f;
        [Tooltip("외계인 발밑이 이만큼(월드 m) 꺼지면 떨어지기 시작한다")]
        [SerializeField] float catchGap = 0.3f;

        [Header("길찾기")]
        [Tooltip("판 자리를 다시 구울 NavMesh Surface들. 비워 두면 씬에서 찾는다.")]
        [SerializeField] NavMeshSurface[] navSurfaces;
        [Tooltip("마지막으로 판 뒤 이만큼(초) 지나면 NavMesh를 다시 굽는다")]
        [SerializeField] float navDelay = 0.5f;

        [Header("파는 자리 물건")]
        [Tooltip("이 오브젝트들의 바로 아래 자식이 파는 자리에 있으면 사라진다 (바위, 나무, 캠프 등 묶음)")]
        [SerializeField] Transform[] propGroups;
        [Tooltip("파는 동안 먼지를 다시 내는 간격(초)")]
        [SerializeField] float dustInterval = 0.4f;

        [Header("소리")]
        [SerializeField] AudioSource audioSource;
        [Tooltip("파기 시작할 때 전부 겹쳐서 한 번 재생한다.")]
        [SerializeField] AudioClip[] digSounds;
        [Tooltip("파기 시작할 때 이 중 서로 다른 두 개를 골라 같이 재생한다 (dig3 조각 7개).")]
        [SerializeField] AudioClip[] strokeSounds;
        [Tooltip("파는 동안 반복 재생한다.")]
        [SerializeField] AudioClip digLoop;

        const float BakeDelay = 0.2f;   // 마지막으로 판 뒤 이만큼 지나면 콜라이더를 굽는다
        const float LoopHold = 0.2f;    // 이만큼 안 파이면 반복 소리를 멈춘다

        class Tile
        {
            public Mesh mesh;
            public MeshCollider collider;
            public Vector3[] verts;
            public Vector3[] normals;
            public float[] px, pz;      // 정점의 지형 기준 x, z
            public int[] cell;          // 정점이 쓰는 격자 칸
            public Matrix4x4 tileFromRoot;
            public float minX, maxX, minZ, maxZ;
            public bool dirty;
            public bool needsBake;
            public float lastEdit;
            public int version, bakingVersion;
            public bool baking;
            public JobHandle bakeHandle;
        }

        struct BakeJob : IJob
        {
            public int meshId;
            public void Execute() { Physics.BakeMesh(meshId, false); }
        }

        static readonly HandSide[] Sides = { HandSide.Left, HandSide.Right };

        /// <summary>씬에 하나 있는 땅 파기. 다른 코드가 판 자리 높이를 물어볼 때 쓴다.</summary>
        public static TerrainDigger Instance { get; private set; }

        /// <summary>마을 땅(이 안은 못 팜). 웨이브마다 마을이 바뀌면 새 마을 땅으로 바꿔 줌.</summary>
        public Renderer VillageArea { get => villageArea; set => villageArea = value; }

        readonly List<Tile> _tiles = new List<Tile>();
        readonly HashSet<Collider> _tileColliders = new HashSet<Collider>();
        AsyncOperation[] _navOps;
        bool _navRequested;
        float[] _orig, _cur, _base;
        bool[] _blocked;          // 못 파는 칸 (산 주변)
        int _n;
        readonly bool[] _digging = new bool[2];
        readonly bool[] _armed = new bool[2];          // 파는 범위 위에 떠 있었다 (위에서 눌러 들어갈 수 있다)
        readonly bool[] _hasPrev = new bool[2];
        readonly Vector3[] _prev = new Vector3[2];     // 지난 프레임 손끝 (지형 기준)
        readonly Vector3[] _vel = new Vector3[2];      // 손끝 속도 (부드럽게, 지형 기준)
        readonly float[] _nextDust = new float[2];
        AudioSource _loopSource;
        float _lastCarveTime = -1f;
        float _lastFillTime = -1f;

        /// <summary>판 자리가 생길 때마다 그 월드 위치를 알린다 (한 번 찌를 때 처음 한 번, 그 뒤 구덩이 반지름만큼 옮길 때마다). 공사 UFO가 듣는다.</summary>
        public event System.Action<Vector3> Dug;
        readonly Vector2[] _lastMark = new Vector2[2];
        readonly bool[] _hasMark = new bool[2];

        void OnDestroy()
        {
            if (Instance == this) Instance = null;
        }

        void Awake()
        {
            Instance = this;
            if (navSurfaces == null || navSurfaces.Length == 0)
                navSurfaces = FindObjectsByType<NavMeshSurface>(FindObjectsSortMode.None);
            _navOps = new AsyncOperation[navSurfaces.Length];

            _n = Mathf.RoundToInt(2f * terrainRadius / gridStep) + 1;
            _orig = new float[_n * _n];
            _cur = new float[_n * _n];

            Matrix4x4 rootFromWorld = terrainRoot.worldToLocalMatrix;
            foreach (MeshFilter mf in terrainRoot.GetComponentsInChildren<MeshFilter>(true))
            {
                if (!mf.name.StartsWith("Tile_")) continue;
                Tile t = new Tile();
                t.mesh = mf.mesh;                       // 이 타일 전용 복사본
                t.mesh.MarkDynamic();
                t.collider = mf.GetComponent<MeshCollider>();
                if (t.collider != null) _tileColliders.Add(t.collider);
                t.verts = t.mesh.vertices;
                int count = t.verts.Length;
                t.normals = new Vector3[count];
                t.px = new float[count]; t.pz = new float[count]; t.cell = new int[count];
                Matrix4x4 rootFromTile = rootFromWorld * mf.transform.localToWorldMatrix;
                t.tileFromRoot = rootFromTile.inverse;
                t.minX = t.minZ = float.MaxValue; t.maxX = t.maxZ = float.MinValue;
                for (int i = 0; i < count; i++)
                {
                    Vector3 p = rootFromTile.MultiplyPoint3x4(t.verts[i]);
                    t.px[i] = p.x; t.pz[i] = p.z;
                    int c = CellIndex(p.x, p.z);
                    t.cell[i] = c;
                    _orig[c] = p.y; _cur[c] = p.y;
                    t.minX = Mathf.Min(t.minX, p.x); t.maxX = Mathf.Max(t.maxX, p.x);
                    t.minZ = Mathf.Min(t.minZ, p.z); t.maxZ = Mathf.Max(t.maxZ, p.z);
                }
                _tiles.Add(t);
            }
            if (_tiles.Count == 0) Debug.LogWarning("TerrainDigger: Tile_ 타일을 찾지 못했다", this);
            _base = (float[])_orig.Clone();   // 처음 지형 (마을 밑 평평하게 한 것을 되돌릴 때 씀)

            // 처음부터 높이 격자로 법선을 계산해서, 울퉁불퉁한 곳의 각진 면과 타일 경계를 매끈하게 한다
            for (int t = 0; t < _tiles.Count; t++) _tiles[t].dirty = true;
            RefreshDirtyTiles(false);
            BlockAroundParts(rootFromWorld);

            if (digLoop != null)
            {
                _loopSource = gameObject.AddComponent<AudioSource>();
                _loopSource.clip = digLoop;
                _loopSource.loop = true;
                _loopSource.playOnAwake = false;
                _loopSource.spatialBlend = audioSource != null ? audioSource.spatialBlend : 0f;
                _loopSource.volume = audioSource != null ? audioSource.volume : 1f;
            }
        }

        void Update()
        {
            HandRigInput rig = input != null ? input : HandRigInput.Current;
            for (int s = 0; s < 2; s++)
            {
                if (rig == null || !rig.TryGetJoint(Sides[s], HandJoint.IndexTip, out Vector3 tracked))
                {
                    EndDig(s);
                    _armed[s] = false; _hasPrev[s] = false;
                    continue;
                }
                Vector3 world = rig.TrackingSpace.TransformPoint(tracked);
                Vector3 p = terrainRoot.InverseTransformPoint(world);
                TrackVelocity(s, p);
                if (!CanDig(p, world))
                {
                    // 파는 중에 못 파는 칸(산 주변, 마을, 가장자리)에 잠깐 걸리면 그 칸만 건너뛰고 계속 판다. 손을 들면 끝.
                    if (_digging[s] && p.y <= Sample(_cur, p.x, p.z) + releaseHeight) continue;
                    EndDig(s);
                    _armed[s] = false;
                    continue;
                }

                float surface = Sample(_cur, p.x, p.z);
                if (!_digging[s])
                {
                    if (p.y > surface) { _armed[s] = true; continue; }   // 파는 범위 위에 떠 있다: 눌러 들어갈 준비
                    if (!_armed[s]) continue;                            // 옆이나 아래에서 땅으로 들어왔다: 안 판다 (손은 땅 위에 붙어 있다)
                    if (p.y > surface - startDepth) continue;            // 아직 땅에 충분히 안 들어갔다
                    if (!PressedDown(s)) { _armed[s] = false; continue; } // 비스듬히 미끄러져 들어왔다
                    StartDig(s, world);
                }
                else if (p.y > surface + releaseHeight)
                {
                    EndDig(s);
                    continue;
                }

                float orig = Sample(_orig, p.x, p.z);
                if (p.y < orig - maxDepth - passDepth)
                {
                    // 팔 수 있는 깊이보다 더 내려갔다 (땅을 뚫고 지나감): 그만 판다. 손은 땅 위로 밀려 올라가고,
                    // 땅 위로 다시 올렸다가 눌러야 다시 판다.
                    EndDig(s);
                    _armed[s] = false;
                    continue;
                }
                float depth = Mathf.Min(orig - p.y, maxDepth);
                if (depth > 0f && Carve(p.x, p.z, depth))
                {
                    _lastCarveTime = Time.time;
                    if (Time.time >= _nextDust[s]) { SpawnDust(world); _nextDust[s] = Time.time + dustInterval; }
                    RemoveProps(p.x, p.z);
                    CatchAliens(p.x, p.z);
                    _navRequested = true;
                    var here = new Vector2(p.x, p.z);
                    if (!_hasMark[s] || (here - _lastMark[s]).sqrMagnitude >= digRadius * digRadius)
                    {
                        _lastMark[s] = here;
                        _hasMark[s] = true;
                        Dug?.Invoke(world);
                    }
                }
            }

            UpdateLoopSound();
            RefreshDirtyTiles(true);
            UpdateColliderBakes();
            UpdateNavMesh();
        }

        /// <summary>
        /// 판 땅을 전부 원래 높이로 되돌린다 (웨이브가 끝나 새 판이 될 때).
        /// 메시는 바로, 콜라이더와 NavMesh는 판 때와 같은 방식으로 이어서 다시 굽는다. 되돌린 게 있으면 true.
        /// </summary>
        public bool RestoreAll()
        {
            if (_cur == null) return false;
            bool any = false;
            for (int c = 0; c < _cur.Length; c++)
                if (_cur[c] != _orig[c]) { _cur[c] = _orig[c]; any = true; }
            if (!any) return false;
            for (int t = 0; t < _tiles.Count; t++) _tiles[t].dirty = true;
            for (int s = 0; s < 2; s++) EndDig(s);
            RefreshDirtyTiles(true);
            _lastCarveTime = Time.time;
            _navRequested = true;
            return true;
        }

        /// <summary>
        /// (A 추가) 구조물 밑 지형을 평평하게: 각 자리(월드 위치, 반지름 m) 안은 그 위치 높이로 맞추고,
        /// 바깥 blend(m) 폭은 원래 지형과 부드럽게 이음. 마을이 바뀔 때마다 부르고, 전에 평평하게 한 건 먼저 되돌림.
        /// 이 높이가 새 "원래 높이"가 됨 (웨이브 끝 RestoreAll도 여기로 돌아옴). 판 깊이는 그대로 유지. 바뀐 게 있으면 true.
        /// </summary>
        public bool FlattenPads(List<(Vector3 at, float radius, int priority)> pads, float blend)
        {
            if (_orig == null || _base == null) return false;
            var next = (float[])_base.Clone();
            var weight = new float[next.Length];
            float s = Mathf.Max(0.0001f, terrainRoot.lossyScale.x);
            float bl = Mathf.Max(0.01f, blend / s);
            foreach (var (at, radius, priority) in pads)
            {
                Vector3 p = terrainRoot.InverseTransformPoint(at);
                float r = radius / s, reach = r + bl;
                int x0 = Mathf.Max(0, Mathf.FloorToInt((p.x - reach + terrainRadius) / gridStep));
                int x1 = Mathf.Min(_n - 1, Mathf.CeilToInt((p.x + reach + terrainRadius) / gridStep));
                int z0 = Mathf.Max(0, Mathf.FloorToInt((p.z - reach + terrainRadius) / gridStep));
                int z1 = Mathf.Min(_n - 1, Mathf.CeilToInt((p.z + reach + terrainRadius) / gridStep));
                // 평평한 높이는 그 자리 원래 지형보다 낮게 하지 않음 (구조물이 땅보다 낮게 놓여 있어도 구덩이가 되지 않게):
                // 안쪽 원래 높이 중 가장 높은 곳. 구조물은 VillageLayouts가 이 높이로 올림
                float padY = p.y;
                for (int z = z0; z <= z1; z++)
                    for (int x = x0; x <= x1; x++)
                    {
                        float dx = x * gridStep - terrainRadius - p.x, dz = z * gridStep - terrainRadius - p.z;
                        if (dx * dx + dz * dz <= r * r) padY = Mathf.Max(padY, _base[z * _n + x]);
                    }
                p.y = padY;
                for (int z = z0; z <= z1; z++)
                    for (int x = x0; x <= x1; x++)
                    {
                        float dx = x * gridStep - terrainRadius - p.x, dz = z * gridStep - terrainRadius - p.z;
                        float d = Mathf.Sqrt(dx * dx + dz * dz);
                        if (d >= reach) continue;
                        float w = d <= r ? 1f : Mathf.SmoothStep(0f, 1f, 1f - (d - r) / bl);
                        int c = z * _n + x;
                        float key = w + (w >= 1f ? priority * 2f : 0f);   // 평평한 안쪽끼리 겹치면 우선순위 높은 쪽 (집 > 나무)
                        if (key <= weight[c]) continue;   // 겹치면 더 가까운 구조물 쪽
                        weight[c] = key;
                        next[c] = Mathf.Lerp(_base[c], p.y, w);
                    }
            }

            bool any = false;
            for (int c = 0; c < next.Length; c++)
            {
                if (Mathf.Approximately(next[c], _orig[c])) continue;
                float dug = Mathf.Max(0f, _orig[c] - _cur[c]);
                _orig[c] = next[c];
                _cur[c] = next[c] - dug;
                any = true;
            }
            if (!any) return false;

            for (int t = 0; t < _tiles.Count; t++) _tiles[t].dirty = true;
            RefreshDirtyTiles(false);
            // 콜라이더는 바로 갈아 끼움 (마을이 바뀌는 순간이라 잠깐 멈춰도 됨): 땅 높이 레이캐스트·NavMesh가 바로 맞게
            for (int t = 0; t < _tiles.Count; t++)
            {
                Tile tile = _tiles[t];
                if (tile.collider == null) continue;
                if (tile.baking) { tile.bakeHandle.Complete(); tile.baking = false; }
                tile.collider.sharedMesh = null;
                tile.collider.sharedMesh = tile.mesh;
                tile.needsBake = false;
            }
            // NavMesh는 부르는 쪽(VillageLayouts)이 바뀐 칸만 다시 구움
            return true;
        }

        /// <summary>이 콜라이더가 파이는 지형 타일인지.</summary>
        public bool IsTile(Collider c) => c != null && _tileColliders.Contains(c);

        /// <summary>이 손이 지금 땅을 파는 중인지. 파는 손은 땅 위로 밀어 올리지 않게 할 때 쓴다.</summary>
        public bool IsDigging(HandSide side) => _digging[(int)side];

        /// <summary>길(NavMesh)이 지금 땅 모양까지 다시 구워졌는지. 판 뒤나 채운 뒤 굽기 전·굽는 중이면 false.</summary>
        public bool NavUpToDate
        {
            get
            {
                if (_navRequested) return false;
                for (int i = 0; i < _navOps.Length; i++)
                    if (_navOps[i] != null && !_navOps[i].isDone) return false;
                return true;
            }
        }

        /// <summary>판 자리까지 반영한 땅 높이(월드 y). 지형 밖이면 false.</summary>
        public bool TryGetSurface(Vector3 world, out float y)
        {
            y = world.y;
            if (_cur == null) return false;
            Vector3 p = terrainRoot.InverseTransformPoint(world);
            if (p.x * p.x + p.z * p.z > terrainRadius * terrainRadius) return false;
            y = terrainRoot.TransformPoint(new Vector3(p.x, Sample(_cur, p.x, p.z), p.z)).y;
            return true;
        }

        // 파는 원 안에서 발밑이 꺼진 외계인을 떨어뜨린다
        void CatchAliens(float cx, float cz)
        {
            List<EnemyAI> all = EnemyAI.All;
            for (int i = 0; i < all.Count; i++)
            {
                EnemyAI ai = all[i];
                if (ai == null || ai.Paused || ai.Health == null || ai.Health.IsDead) continue;   // 손에 잡혔거나 이미 떨어지는 중
                Vector3 pos = ai.transform.position;
                Vector3 local = terrainRoot.InverseTransformPoint(pos);
                float dx = local.x - cx, dz = local.z - cz;
                if (dx * dx + dz * dz > digRadius * digRadius) continue;
                if (!TryGetSurface(pos, out float ground) || ground > pos.y - catchGap) continue;
                if (!ai.TryGetComponent(out PitTrap fall)) fall = ai.gameObject.AddComponent<PitTrap>();
                fall.Begin(this);
            }
        }

        // 마지막으로 판 뒤 잠깐 지나면 NavMesh를 백그라운드로 다시 구워서, 구덩이 바닥도 걸을 수 있게 한다
        void UpdateNavMesh()
        {
            if (!_navRequested || Time.time - Mathf.Max(_lastCarveTime, _lastFillTime) < navDelay) return;
            for (int i = 0; i < _navOps.Length; i++)
                if (_navOps[i] != null && !_navOps[i].isDone) return;   // 아직 굽는 중이면 끝난 뒤에 다시
            _navRequested = false;
            for (int i = 0; i < navSurfaces.Length; i++)
            {
                NavMeshSurface surface = navSurfaces[i];
                if (surface != null && surface.navMeshData != null)
                    _navOps[i] = surface.UpdateNavMesh(surface.navMeshData);
            }
        }

        // 손끝 속도를 부드럽게 따라간다 (손 떨림에 흔들리지 않게)
        void TrackVelocity(int s, Vector3 p)
        {
            float dt = Time.deltaTime;
            if (_hasPrev[s] && dt > 0f) _vel[s] = Vector3.Lerp(_vel[s], (p - _prev[s]) / dt, 0.3f);
            else _vel[s] = Vector3.zero;
            _prev[s] = p;
            _hasPrev[s] = true;
        }

        // 위에서 아래로 눌렀나: 내려가는 중이고, 옆 움직임이 수직에서 pressAngle 안 (+ 떨림 허용)
        bool PressedDown(int s)
        {
            Vector3 v = _vel[s];
            float down = -v.y;
            float side = new Vector2(v.x, v.z).magnitude;
            return down > 0f && side <= down * Mathf.Tan(pressAngle * Mathf.Deg2Rad) + pressSlack;
        }

        void StartDig(int s, Vector3 world)
        {
            _digging[s] = true;
            _hasMark[s] = false;   // 새로 찌르면 그 자리부터 다시 알린다
            if (audioSource != null && digSounds != null)
                for (int i = 0; i < digSounds.Length; i++)
                    if (digSounds[i] != null) audioSource.PlayOneShot(digSounds[i]);
            if (audioSource != null && strokeSounds != null && strokeSounds.Length > 0)
            {
                // 서로 다른 두 개를 골라 겹쳐 재생
                int a = Random.Range(0, strokeSounds.Length);
                int b = strokeSounds.Length > 1 ? (a + Random.Range(1, strokeSounds.Length)) % strokeSounds.Length : a;
                if (strokeSounds[a] != null) audioSource.PlayOneShot(strokeSounds[a]);
                if (b != a && strokeSounds[b] != null) audioSource.PlayOneShot(strokeSounds[b]);
            }
            SpawnDust(world);
            _nextDust[s] = Time.time + dustInterval;
        }

        void EndDig(int s)
        {
            _digging[s] = false;
        }

        void UpdateLoopSound()
        {
            if (_loopSource == null) return;
            bool carving = Time.time - _lastCarveTime < LoopHold;
            if (carving && !_loopSource.isPlaying) _loopSource.Play();
            else if (!carving && _loopSource.isPlaying) _loopSource.Stop();
        }

        // 손끝 아래 원 안의 격자를 판다. 이미 더 깊은 곳은 그대로 둔다. 실제로 파였으면 true.
        bool Carve(float cx, float cz, float depth)
        {
            int x0 = Mathf.Max(0, Mathf.FloorToInt((cx - digRadius + terrainRadius) / gridStep));
            int x1 = Mathf.Min(_n - 1, Mathf.CeilToInt((cx + digRadius + terrainRadius) / gridStep));
            int z0 = Mathf.Max(0, Mathf.FloorToInt((cz - digRadius + terrainRadius) / gridStep));
            int z1 = Mathf.Min(_n - 1, Mathf.CeilToInt((cz + digRadius + terrainRadius) / gridStep));
            bool changed = false;
            for (int z = z0; z <= z1; z++)
            {
                float wz = z * gridStep - terrainRadius;
                for (int x = x0; x <= x1; x++)
                {
                    float wx = x * gridStep - terrainRadius;
                    float d = Mathf.Sqrt((wx - cx) * (wx - cx) + (wz - cz) * (wz - cz));
                    if (d >= digRadius) continue;
                    float fall = 0.5f + 0.5f * Mathf.Cos(Mathf.PI * d / digRadius);   // 가운데 1, 가장자리 0
                    int c = z * _n + x;
                    float target = _orig[c] - depth * fall;
                    if (target < _cur[c] - 0.001f) { _cur[c] = target; changed = true; }
                }
            }
            if (!changed) return false;
            MarkTilesDirty(cx, cz, digRadius);
            return true;
        }

        // (cx, cz) 둘레 radius 안이 바뀌었을 때 닿는 타일을 다시 그리게 한다
        void MarkTilesDirty(float cx, float cz, float radius)
        {
            float reach = radius + gridStep;   // 법선은 이웃 칸도 쓰니까 한 칸 더 넓게
            for (int t = 0; t < _tiles.Count; t++)
            {
                Tile tile = _tiles[t];
                if (cx + reach < tile.minX || cx - reach > tile.maxX) continue;
                if (cz + reach < tile.minZ || cz - reach > tile.maxZ) continue;
                tile.dirty = true;
            }
        }

        /// <summary>
        /// world 둘레 worldRadius(월드 m) 안의 판 땅을 amount(월드 m)만큼 원래 높이 쪽으로 올린다 (공사 UFO).
        /// 원래 높이보다 높이 올리지는 않는다. 구덩이에 빠진 외계인은 PitTrap이 땅 높이에 붙여 두므로 같이 밀려 올라온다.
        /// 이 범위에 아직 덜 찬 곳이 남았으면 true.
        /// </summary>
        public bool Fill(Vector3 world, float worldRadius, float amount)
        {
            if (_cur == null) return false;
            float s = Mathf.Max(0.0001f, terrainRoot.lossyScale.x);
            Vector3 p = terrainRoot.InverseTransformPoint(world);
            float r = worldRadius / s, a = amount / s;
            int x0 = Mathf.Max(0, Mathf.FloorToInt((p.x - r + terrainRadius) / gridStep));
            int x1 = Mathf.Min(_n - 1, Mathf.CeilToInt((p.x + r + terrainRadius) / gridStep));
            int z0 = Mathf.Max(0, Mathf.FloorToInt((p.z - r + terrainRadius) / gridStep));
            int z1 = Mathf.Min(_n - 1, Mathf.CeilToInt((p.z + r + terrainRadius) / gridStep));
            bool changed = false, left = false;
            for (int z = z0; z <= z1; z++)
            {
                float wz = z * gridStep - terrainRadius;
                for (int x = x0; x <= x1; x++)
                {
                    float wx = x * gridStep - terrainRadius;
                    if ((wx - p.x) * (wx - p.x) + (wz - p.z) * (wz - p.z) >= r * r) continue;
                    int c = z * _n + x;
                    if (_cur[c] >= _orig[c]) continue;
                    _cur[c] = Mathf.Min(_orig[c], _cur[c] + a);
                    changed = true;
                    if (_cur[c] < _orig[c]) left = true;
                }
            }
            if (changed)
            {
                MarkTilesDirty(p.x, p.z, r);
                _lastFillTime = Time.time;
                _navRequested = true;
                LiftAliens(p.x, p.z, r + gridStep);
            }
            return left;
        }

        // 채운 땅보다 발이 낮아진(묻힌) 외계인을 땅을 따라 올라오게 한다. 걷던 외계인은 길찾기가 옛 바닥에 붙잡고 있어서
        // PitTrap의 올라오기 상태로 몸을 넘겨받는다. 이미 PitTrap에 있거나 손에 잡힌 외계인(Paused)은 그대로 둔다.
        void LiftAliens(float cx, float cz, float radius)
        {
            List<EnemyAI> all = EnemyAI.All;
            for (int i = 0; i < all.Count; i++)
            {
                EnemyAI ai = all[i];
                if (ai == null || ai.Paused || ai.Health == null || ai.Health.IsDead) continue;
                Vector3 pos = ai.transform.position;
                Vector3 local = terrainRoot.InverseTransformPoint(pos);
                float dx = local.x - cx, dz = local.z - cz;
                if (dx * dx + dz * dz > radius * radius) continue;
                if (!TryGetSurface(pos, out float ground) || ground <= pos.y + 0.05f) continue;
                if (!ai.TryGetComponent(out PitTrap trap)) trap = ai.gameObject.AddComponent<PitTrap>();
                trap.BeginLift(this);
            }
        }

        void RefreshDirtyTiles(bool markBake)
        {
            for (int t = 0; t < _tiles.Count; t++)
            {
                Tile tile = _tiles[t];
                if (!tile.dirty) continue;
                tile.dirty = false;
                if (tile.baking) { tile.bakeHandle.Complete(); tile.baking = false; }   // 굽는 중인 메시는 건드리기 전에 끝낸다

                for (int i = 0; i < tile.verts.Length; i++)
                {
                    int c = tile.cell[i];
                    tile.verts[i] = tile.tileFromRoot.MultiplyPoint3x4(new Vector3(tile.px[i], _cur[c], tile.pz[i]));
                    tile.normals[i] = tile.tileFromRoot.MultiplyVector(GridNormal(c)).normalized;
                }
                tile.mesh.SetVertices(tile.verts);
                tile.mesh.SetNormals(tile.normals);
                tile.mesh.RecalculateBounds();

                if (!markBake) continue;
                tile.version++;
                tile.needsBake = true;
                tile.lastEdit = Time.time;
            }
        }

        // 높이 격자에서 바로 구한 법선. 타일 경계에서도 같은 값이라 이음새가 안 보인다.
        Vector3 GridNormal(int c)
        {
            int x = c % _n, z = c / _n;
            float l = _cur[z * _n + Mathf.Max(0, x - 1)];
            float r = _cur[z * _n + Mathf.Min(_n - 1, x + 1)];
            float d = _cur[Mathf.Max(0, z - 1) * _n + x];
            float u = _cur[Mathf.Min(_n - 1, z + 1) * _n + x];
            return new Vector3(l - r, 2f * gridStep, d - u);
        }

        // 손을 뗀 타일은 백그라운드에서 콜라이더를 굽고, 끝나면 갈아 끼운다
        void UpdateColliderBakes()
        {
            for (int t = 0; t < _tiles.Count; t++)
            {
                Tile tile = _tiles[t];
                if (tile.collider == null) continue;

                if (tile.baking && tile.bakeHandle.IsCompleted)
                {
                    tile.bakeHandle.Complete();
                    tile.baking = false;
                    if (tile.bakingVersion == tile.version)
                    {
                        tile.collider.sharedMesh = null;
                        tile.collider.sharedMesh = tile.mesh;   // 미리 구운 데이터를 써서 멈추지 않는다
                        tile.needsBake = false;
                    }
                }

                if (tile.needsBake && !tile.baking && Time.time - tile.lastEdit > BakeDelay)
                {
                    tile.bakingVersion = tile.version;
                    tile.bakeHandle = new BakeJob { meshId = tile.mesh.GetInstanceID() }.Schedule();
                    tile.baking = true;
                }
            }
        }

        // 파는 자리(구덩이 반지름 안)에 있는 물건을 먼지와 함께 없앤다
        void RemoveProps(float cx, float cz)
        {
            if (propGroups == null) return;
            float r2 = digRadius * digRadius;
            for (int g = 0; g < propGroups.Length; g++)
            {
                Transform group = propGroups[g];
                if (group == null) continue;
                for (int i = 0; i < group.childCount; i++)
                {
                    Transform prop = group.GetChild(i);
                    if (!prop.gameObject.activeSelf) continue;
                    Vector3 local = terrainRoot.InverseTransformPoint(prop.position);
                    float dx = local.x - cx, dz = local.z - cz;
                    if (dx * dx + dz * dz > r2) continue;
                    SpawnDust(prop.position);
                    prop.gameObject.SetActive(false);   // 지우지 않고 꺼 둔다 (나중에 UFO가 되돌릴 때 다시 켤 수 있게)
                }
            }
        }

        void SpawnDust(Vector3 world)
        {
            if (TryGetSurface(world, out float y)) world.y = y;   // 손끝은 땅속: 먼지는 땅 표면에서
            DustEffects.Spawn(world, digRadius * terrainRoot.lossyScale.x);   // 설치 먼지와 같은 흙먼지
        }

        // 산 정점 둘레(구덩이 반지름 + 여유)를 못 파는 칸으로 표시한다. 구덩이가 산 밑동을 깎지 않게.
        void BlockAroundParts(Matrix4x4 rootFromWorld)
        {
            _blocked = new bool[_n * _n];
            if (string.IsNullOrEmpty(blockedPartPrefix)) return;
            float reach = digRadius + blockedMargin;
            foreach (MeshFilter mf in terrainRoot.GetComponentsInChildren<MeshFilter>(true))
            {
                if (!mf.name.StartsWith(blockedPartPrefix) || mf.sharedMesh == null) continue;
                Matrix4x4 rootFromPart = rootFromWorld * mf.transform.localToWorldMatrix;
                Vector3[] verts = mf.sharedMesh.vertices;
                for (int i = 0; i < verts.Length; i++)
                {
                    Vector3 p = rootFromPart.MultiplyPoint3x4(verts[i]);
                    MarkBlocked(p.x, p.z, reach, true);
                }
            }
        }

        void MarkBlocked(float cx, float cz, float radius, bool value)
        {
            int x0 = Mathf.Max(0, Mathf.FloorToInt((cx - radius + terrainRadius) / gridStep));
            int x1 = Mathf.Min(_n - 1, Mathf.CeilToInt((cx + radius + terrainRadius) / gridStep));
            int z0 = Mathf.Max(0, Mathf.FloorToInt((cz - radius + terrainRadius) / gridStep));
            int z1 = Mathf.Min(_n - 1, Mathf.CeilToInt((cz + radius + terrainRadius) / gridStep));
            for (int z = z0; z <= z1; z++)
                for (int x = x0; x <= x1; x++)
                {
                    float dx = x * gridStep - terrainRadius - cx, dz = z * gridStep - terrainRadius - cz;
                    if (dx * dx + dz * dz <= radius * radius) _blocked[z * _n + x] = value;
                }
        }

        /// <summary>못 파게 막아 둔 곳을 푼다 (예: 도구로 산을 부쉈을 때). 반지름은 월드 m.</summary>
        public void Unblock(Vector3 world, float worldRadius)
        {
            if (_blocked == null) return;
            Vector3 p = terrainRoot.InverseTransformPoint(world);
            MarkBlocked(p.x, p.z, worldRadius / Mathf.Max(0.0001f, terrainRoot.lossyScale.x), false);
        }

        bool CanDig(Vector3 local, Vector3 world)
        {
            float r = Mathf.Sqrt(local.x * local.x + local.z * local.z);
            if (r > terrainRadius - digRadius - 3.5f) return false;   // 가장자리(테두리가 안쪽으로 2.5m까지 들어감)는 파지 않는다
            if (_blocked != null && _blocked[CellIndex(local.x, local.z)]) return false;   // 산 주변
            // 초록 땅(마을)은 못 판다: 구덩이가 초록에 닿으면 안 됨. 주황(외계인에게 뺏긴 곳 포함)은 어디든 판다.
            if (GameWorld.InVillage(world, digRadius * terrainRoot.lossyScale.x)) return false;
            return true;
        }

        int CellIndex(float x, float z)
        {
            int ix = Mathf.Clamp(Mathf.RoundToInt((x + terrainRadius) / gridStep), 0, _n - 1);
            int iz = Mathf.Clamp(Mathf.RoundToInt((z + terrainRadius) / gridStep), 0, _n - 1);
            return iz * _n + ix;
        }

        float Sample(float[] g, float x, float z)
        {
            float fx = (x + terrainRadius) / gridStep, fz = (z + terrainRadius) / gridStep;
            int x0 = Mathf.Clamp(Mathf.FloorToInt(fx), 0, _n - 2);
            int z0 = Mathf.Clamp(Mathf.FloorToInt(fz), 0, _n - 2);
            float tx = Mathf.Clamp01(fx - x0), tz = Mathf.Clamp01(fz - z0);
            float a = Mathf.Lerp(g[z0 * _n + x0], g[z0 * _n + x0 + 1], tx);
            float b = Mathf.Lerp(g[(z0 + 1) * _n + x0], g[(z0 + 1) * _n + x0 + 1], tx);
            return Mathf.Lerp(a, b, tz);
        }
    }
}
