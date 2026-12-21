using System;
using System.Collections;
using System.Collections.Generic;
using UnityEngine;
using UnityEngine.AI;

namespace HandsOffMyPlanet.Gameplay
{
    /// <summary>
    /// Brings enemies in from every side of the map: each one appears at a random spot on the map rim,
    /// and successive spawns jump around the circle (golden-angle steps), so no side stays quiet.
    /// They pop up from the ground and then walk in (EnemyAI).
    ///
    /// 웨이브: WaveSettings가 있으면 StartWave(번호)로 그 웨이브의 적 수·보스 수·간격·강화를 쓰고,
    /// 서랍장 포탑 개수(ItemStock)도 그 웨이브 값으로 채운다. 다 나오고 다 죽으면 WaveCleared.
    /// 웨이브 연결(다음 웨이브 시작, 테라포밍)은 WaveCleared를 듣고 StartWave(다음)를 부르면 됨.
    /// </summary>
    public class EnemySpawner : MonoBehaviour
    {
        [Header("적 프리팹")]
        public GameObject alienPrefab;
        public GameObject bossPrefab;
        [Tooltip("적 크기 (프리팹 크기에 곱하는 배율, 1 = 프리팹 그대로)")]
        public float alienScale = 1f;
        public float bossScale = 1f;

        [Header("웨이브")]
        [Tooltip("웨이브 1~5 설정 (Assets/Settings/WaveSettings). 비우면 아래 '나오는 양' 값을 씀")]
        public WaveSettings waveSettings;
        [Tooltip("플레이 시작하면 바로 이 웨이브를 시작 (0 = 자동 시작 안 함, StartWave로 직접)")]
        public int startWave = 1;

        [Header("나오는 양 (웨이브 설정이 없을 때)")]
        [Tooltip("이번 웨이브에 나오는 일반 적 수 (0 = 끝없이)")]
        public int alienCount = 20;
        [Tooltip("일반 적 이만큼마다 보스 1마리 (0 = 보스 없음)")]
        public int bossEvery = 10;
        [Tooltip("나오는 간격 (초)")]
        public float interval = 2.5f;
        [Tooltip("시작하고 첫 적이 나오기까지 (초)")]
        public float startDelay = 2f;
        [Tooltip("한 번에 맵에 있을 수 있는 최대 수")]
        public int maxAlive = 12;

        [Header("나오는 곳")]
        [Tooltip("맵 가장자리에서 이만큼(m) 안쪽에서만 나옴 (너무 끝에서 안 나오게)")]
        public float edgeInset = 8f;
        [Tooltip("초록 땅에서 최소 이만큼(m)은 꼭 떨어져서 나옴 (모든 웨이브 공통 바닥값. 웨이브 설정의 소환 최소m가 더 크면 그 값)")]
        public float greenGap = 8f;
        [Tooltip("초록 땅에서 최대 이만큼(m) 안에서 나옴 (너무 멀리서 안 나오게). 그런 자리가 없으면 거리 제한을 풀고 찾음")]
        public float greenGapMax = 14f;
        [Tooltip("땅에서 솟아오르는 시간 (초)")]
        public float popTime = 0.4f;
        [Tooltip("NavMesh 위 가장 가까운 걸을 수 있는 곳을 찾는 거리")]
        public float navSearch = 30f;
        // (B 추가) 산 근처에는 소환하지 않는다. 산 뒤에 나오면 가려서 안 보인다
        [Tooltip("이름이 이걸로 시작하는 지형 조각(산) 근처에는 소환하지 않음. 비우면 검사 안 함")]
        public string mountainPrefix = "Mountain";
        [Tooltip("산에서 이만큼(m) 떨어진 곳에만 소환")]
        public float mountainClearance = 5f;

        [Header("Debug (read-only)")]
        [SerializeField] int currentWave;
        [SerializeField] int spawned;
        [SerializeField] int alive;

        /// <summary>웨이브 시작됨 (번호, 1부터).</summary>
        public event Action<int> WaveStarted;
        /// <summary>그 웨이브의 적이 다 나왔고 다 죽음 (번호).</summary>
        public event Action<int> WaveCleared;

        public int CurrentWave => currentWave;
        public int WaveCount => waveSettings ? waveSettings.Count : 0;
        public bool IsWaveRunning { get; private set; }
        /// <summary>이번 웨이브에 나올 적 전체 수 (일반 + 보스).</summary>
        public int WaveTotal { get; private set; }
        /// <summary>이번 웨이브에서 아직 안 나온 적 + 살아 있는 적.</summary>
        public int Remaining => IsWaveRunning ? Mathf.Max(0, WaveTotal - spawned) + CountAlive() : 0;

        float _angle;
        Coroutine _run;
        // (B 추가) 산 정점 (산 오브젝트 기준). 산 세 덩어리가 한 오브젝트라 범위 상자 대신 정점으로 본다
        Transform _mountain;
        Vector3[] _mountainVerts;

        void Start()
        {
            _angle = UnityEngine.Random.value * 360f;
            FindMountain();   // (B 추가)
            if (startWave > 0) StartWave(startWave);
        }

        // (B 추가)
        void FindMountain()
        {
            if (string.IsNullOrEmpty(mountainPrefix)) return;
            foreach (var mf in FindObjectsByType<MeshFilter>(FindObjectsSortMode.None))
            {
                if (!mf.name.StartsWith(mountainPrefix) || !mf.sharedMesh || !mf.sharedMesh.isReadable) continue;
                _mountain = mf.transform;
                _mountainVerts = mf.sharedMesh.vertices;
                return;
            }
        }

        [Tooltip("이 이름의 Map 아래 묶음(바위·죽은 나무 등) 위나 옆에서는 안 나옴. 지형 위에서만 나옴")]
        public string[] obstacleGroups = { "Rocks", "DeadTrees" };
        [Tooltip("장애물 둘레 이만큼(m)도 피함")]
        public float obstacleClearance = 1.5f;

        Renderer[] _obstacles;

        /// <summary>
        /// The final spot stands on the terrain itself (not on a rock, a tree or anything on top of it)
        /// and is still gap m away from the green.
        /// </summary>
        bool OnTerrain(Vector3 pos, float gap)
        {
            if (!GameWorld.TryGroundPoint(pos, out var g) || Mathf.Abs(g.y - pos.y) > 0.6f) return false;   // on top of something
            if (OnObstacle(pos)) return false;
            var tf = Terraform.Instance;
            return !(tf && tf.HasGreenMap && tf.IsGreenNear(pos, gap));   // never right next to the green
        }

        /// <summary>On a rock / dead tree (or right next to one): their meshes, most have no collider.</summary>
        bool OnObstacle(Vector3 p)
        {
            if (_obstacles == null)
            {
                var list = new List<Renderer>();
                var map = GameObject.Find("Map");
                if (map)
                    foreach (var g in obstacleGroups)
                    {
                        var t = map.transform.Find(g);
                        if (t) list.AddRange(t.GetComponentsInChildren<Renderer>());
                    }
                _obstacles = list.ToArray();
            }
            foreach (var r in _obstacles)
            {
                if (!r || !r.enabled || !r.gameObject.activeInHierarchy) continue;
                var b = r.bounds;
                b.Expand(new Vector3(obstacleClearance * 2f, 0f, obstacleClearance * 2f));
                if (p.x > b.min.x && p.x < b.max.x && p.z > b.min.z && p.z < b.max.z) return true;
            }
            return false;
        }

        // (B 추가) 맵을 돌리거나 옮겨도 맞게, 그 순간의 산 위치 기준으로 비교한다 (소환할 때만 불림)
        bool NearMountain(Vector3 p)
        {
            if (!_mountain || _mountainVerts == null) return false;
            Vector3 q = _mountain.InverseTransformPoint(p);
            float s = _mountain.lossyScale.x;
            float r = s > 0f ? mountainClearance / s : mountainClearance;
            float r2 = r * r;
            for (int i = 0; i < _mountainVerts.Length; i++)
            {
                float dx = q.x - _mountainVerts[i].x, dz = q.z - _mountainVerts[i].z;
                if (dx * dx + dz * dz < r2) return true;
            }
            return false;
        }

        /// <summary>웨이브 시작 (1부터). 진행 중인 웨이브가 있으면 멈추고 새로 시작.
        /// fillStock = 서랍장 개수를 이 웨이브 값으로 채움 (쉬는 시간에 미리 채웠으면 false).</summary>
        public void StartWave(int wave, bool fillStock = true)
        {
            currentWave = Mathf.Max(1, wave);
            var w = waveSettings ? waveSettings.Get(currentWave) : null;
            if (waveSettings && fillStock) ItemStock.Fill(w);
            if (_run != null) StopCoroutine(_run);
            WaveTotal = w != null ? w.aliens + w.bosses : alienCount;
            spawned = 0;
            IsWaveRunning = true;
            _run = StartCoroutine(Run(w));
            WaveStarted?.Invoke(currentWave);
        }

        /// <summary>웨이브를 멈춤 (더 안 나옴, 클리어 신호도 없음). 패배 때.</summary>
        public void StopWave()
        {
            if (_run != null) StopCoroutine(_run);
            _run = null;
            IsWaveRunning = false;
        }

        IEnumerator Run(WaveSettings.Wave w)
        {
            IsWaveRunning = true;
            spawned = 0;
            yield return new WaitForSeconds(startDelay);

            int aliens = w != null ? w.aliens : alienCount;
            int bosses = w != null ? w.bosses : (bossEvery > 0 && alienCount > 0 ? alienCount / bossEvery : 0);
            float gap = w != null ? w.interval : interval;
            int cap = w != null ? w.maxAlive : maxAlive;
            bool endless = w == null && alienCount <= 0;

            int a = 0, b = 0;
            while (endless || a < aliens || b < bosses)
            {
                while (CountAlive() >= cap) yield return new WaitForSeconds(0.5f);
                // bosses spread evenly among the aliens: boss k comes after (k+1)/(bosses+1) of them
                bool bossTurn = bossPrefab && b < bosses && (a >= aliens || a >= Mathf.CeilToInt(aliens * (b + 1f) / (bosses + 1f)));
                if (bossTurn) { Spawn(bossPrefab, bossScale, w); b++; }
                else if (endless || a < aliens) { Spawn(alienPrefab, alienScale, w); a++; }
                else b = bosses;   // no boss prefab: skip them
                yield return new WaitForSeconds(gap);
            }

            // all out: wait until all are dead
            while (CountAlive() > 0) yield return new WaitForSeconds(0.5f);
            IsWaveRunning = false;
            _run = null;
            WaveCleared?.Invoke(currentWave);
        }

        int CountAlive()
        {
            int n = 0;
            foreach (var e in EnemyAI.All) if (e && !e.Health.IsDead) n++;
            alive = n;
            return n;
        }

        void Spawn(GameObject prefab, float scale, WaveSettings.Wave w)
        {
            if (!prefab || !GameWorld.HasMap) return;
            var center = GameWorld.MapCenter;
            float radius = GameWorld.MapRadius - edgeInset;
            var agentPrefab = prefab.GetComponent<NavMeshAgent>();
            var filter = agentPrefab ? new NavMeshQueryFilter { agentTypeID = agentPrefab.agentTypeID, areaMask = NavMesh.AllAreas } : default;
            var village = GameObject.Find("Map/Village");
            var villagePos = village ? VillageCenter.Of(village.transform) : center;

            // how far from the green: per wave (closer = harder), else this spawner's values
            float gapMin = Mathf.Max(greenGap, w != null ? w.spawnGapMin : 0f);   // greenGap = the floor for every wave
            float gapMax = w != null && w.spawnGapMax > 0f ? w.spawnGapMax : greenGapMax;

            Vector3 pos = center;
            bool found = false;
            for (int tryNo = 0; tryNo < 24 && !found; tryNo++)
            {
                // anywhere on the orange, well away from the green and from the rim (half the gap if nothing fits)
                // first in the band near the green, then anywhere on the orange away from it
                if (!TryOrangePoint(center, radius, gapMin, tryNo < 16 ? gapMax : 0f, out pos)) continue;
                if (GameWorld.TryGroundPoint(pos, out var g)) pos = g;
                // walking enemies (NavMeshAgent) must start on their NavMesh, close to the spot picked,
                // and joined to the village (small cut-off patches by mountains would strand them)
                if (agentPrefab)
                {
                    if (!NavMesh.SamplePosition(pos, out var hit, 4f, filter)) continue;
                    pos = hit.position;
                }
                if (NearMountain(pos)) continue;   // (B 추가) 산 근처면 다른 자리
                if (!OnTerrain(pos, gapMin)) continue;
                if (!agentPrefab || EnemyAI.Reaches(pos, villagePos, filter)) found = true;
            }
            for (int tryNo = 0; tryNo < 12 && !found; tryNo++)
            {
                // no such spot (orange nearly gone): the old way, around the rim
                _angle = (_angle + 137.5f + UnityEngine.Random.Range(-15f, 15f)) % 360f;
                float ang = _angle * Mathf.Deg2Rad;
                pos = center + new Vector3(Mathf.Sin(ang), 0f, Mathf.Cos(ang)) * radius;
                if (GameWorld.TryGroundPoint(pos, out var g)) pos = g;
                if (agentPrefab && NavMesh.SamplePosition(pos, out var hit, navSearch, filter)) pos = hit.position;
                if (NearMountain(pos)) continue;
                if (!OnTerrain(pos, gapMin)) continue;
                if (!agentPrefab || EnemyAI.Reaches(pos, villagePos, filter)) found = true;
            }
            var face = Quaternion.LookRotation(new Vector3(center.x - pos.x, 0f, center.z - pos.z), Vector3.up);

            var go = Instantiate(prefab, pos, face, transform);
            spawned++;
            if (w != null) Strengthen(go, w);
            // (B 추가) UFO 소환기가 씬에 있으면 UFO가 빔으로 내려 준다. 없으면 원래대로 땅에서 뿅
            if (UfoSummoner.Instance != null) UfoSummoner.Instance.Summon(go, prefab == bossPrefab, prefab.transform.localScale * scale);
            else StartCoroutine(PopUp(go.transform, prefab.transform.localScale * scale));
        }

        /// <summary>
        /// A random spot spread evenly over the map (inside `radius`) on orange ground,
        /// with no green within `gap` m but some green within `maxGap` m (0 = no upper limit).
        /// </summary>
        static bool TryOrangePoint(Vector3 center, float radius, float gap, float maxGap, out Vector3 p)
        {
            p = center;
            var t = Terraform.Instance;
            for (int i = 0; i < 24; i++)
            {
                float a = UnityEngine.Random.value * Mathf.PI * 2f;
                float r = radius * Mathf.Sqrt(UnityEngine.Random.value);   // even over the area, not bunched in the middle
                var q = center + new Vector3(Mathf.Sin(a), 0f, Mathf.Cos(a)) * r;
                if (t && t.HasGreenMap)
                {
                    if (t.IsGreenNear(q, gap)) continue;                            // too close to the green
                    if (maxGap > gap && !t.IsGreenNear(q, maxGap)) continue;        // too far out
                }
                p = q;
                return true;
            }
            return false;
        }

        /// <summary>웨이브 강화: 체력·속도·공격력에 배율.</summary>
        static void Strengthen(GameObject go, WaveSettings.Wave w)
        {
            var h = go.GetComponent<Health>();
            if (h && !Mathf.Approximately(w.healthMultiplier, 1f)) h.SetMax(h.Max * w.healthMultiplier);
            var ai = go.GetComponent<EnemyAI>();
            if (ai)
            {
                ai.moveSpeed *= w.speedMultiplier;
                ai.attackDamage *= w.damageMultiplier;
            }
            var agent = go.GetComponent<NavMeshAgent>();
            if (agent) agent.speed *= w.speedMultiplier;
            // (A 추가) 잡기 버티기: 빨리 빠져나가고, 떨어져도 더 버팀
            var grab = go.GetComponent<HandsOffMyPlanet.VR.EnemyGrab>();
            if (grab)
            {
                if (w.escapeAfter > 0f) grab.escapeAfter = grab.escapeAfter > 0f ? Mathf.Min(grab.escapeAfter, w.escapeAfter) : w.escapeAfter;
                grab.fallsToKill += Mathf.Max(0, w.extraFalls);
            }
        }

        IEnumerator PopUp(Transform t, Vector3 full)
        {
            float start = Time.time;
            t.localScale = full * 0.01f;
            while (t && Time.time - start < popTime)
            {
                float k = (Time.time - start) / popTime;
                t.localScale = full * (1f + 0.15f * Mathf.Sin(k * Mathf.PI)) * Mathf.SmoothStep(0.01f, 1f, k);
                yield return null;
            }
            if (t) t.localScale = full;
        }
    }
}
