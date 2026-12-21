using System;
using System.Collections;
using System.Collections.Generic;
using UnityEngine;
using UnityEngine.SceneManagement;

namespace HandsOffMyPlanet.Gameplay
{
    /// <summary>
    /// 웨이브 디펜스 진행 (한 씬에서 웨이브 1 → 5). 웨이브마다 다른 판: 난이도와 주변 환경(마을)만 바뀜.
    ///
    ///   준비   : 웨이브 1 마을, 서랍장에 웨이브 1 포탑. introTime 동안 미리 설치.
    ///   전투   : 외계인이 나옴 (WaveSettings: 웨이브마다 더 많고 강하게). 맞은 초록 땅은 주황으로 벗겨짐.
    ///            집이 전부 부서지면 패배.
    ///   클리어 : clearShow 동안 "웨이브 n 클리어!" → 다음 웨이브 도안 마을로 새로 배치(VillageLayouts),
    ///            설치했던 포탑은 치우고 서랍장을 다음 웨이브 포탑으로 채움 → restTime 동안 준비 → 다음 웨이브.
    ///   마지막 웨이브를 막으면 엔딩: 엔딩 마을(VillageLayouts.endingVillage)로 바뀌고 맵 전체가 초록 → 승리.
    ///
    /// UI(WaveHUD)는 이 컴포넌트의 상태를 읽어서 보여 줌.
    /// </summary>
    public class WaveDirector : MonoBehaviour
    {
        public enum Phase { Intro, Fight, Rest, Victory, Defeat }

        public static WaveDirector Instance { get; private set; }

        [Header("연결 (비우면 씬에서 찾음)")]
        public EnemySpawner spawner;
        public Terraform terraform;
        public VillageLayouts layouts;

        [Header("시간 (초)")]
        [Tooltip("처음 웨이브 1 전에 준비하는 시간")]
        public float introTime = 15f;
        /// <summary>(B 추가) true인 동안 웨이브 1 준비를 시작하지 않는다 (타이틀 화면에서 게임 시작을 누를 때까지).</summary>
        public static bool HoldStart;
        [Tooltip("웨이브를 막고 '클리어' 알림을 보여 주는 시간 (그다음 새 마을로 바뀜)")]
        public float clearShow = 4f;
        [Tooltip("새 마을로 바뀐 뒤 다음 웨이브 전에 준비하는 시간")]
        public float restTime = 20f;
        [Tooltip("승리·패배 뒤 다시 시작하기까지 (0 = 자동으로 안 함)")]
        public float restartAfter = 0f;

        [Header("Debug (read-only)")]
        [SerializeField] Phase phase;
        [SerializeField] int wave;
        [SerializeField] float countdown;

        public Phase CurrentPhase => phase;
        public int Wave => wave;
        public int TotalWaves => spawner && spawner.WaveCount > 0 ? spawner.WaveCount : 5;
        /// <summary>준비·쉬는 시간에 남은 초 (그 외 0).</summary>
        public float Countdown => countdown;
        /// <summary>쉬는 시간 중 아직 새 마을로 안 바뀜 (클리어 알림 중).</summary>
        public bool ShowingClear { get; private set; }
        public int EnemiesLeft => spawner ? spawner.Remaining : 0;
        public int EnemiesTotal => spawner ? spawner.WaveTotal : 0;
        public float GreenPercent => terraform ? terraform.GreenPercent : 0f;
        /// <summary>이번 판 초록 땅 중 남은 비율 (0..1).</summary>
        public float GreenKept => terraform ? terraform.GreenKept : 1f;
        public int HousesTotal => _houses.Count;
        public int HousesAlive { get { int n = 0; foreach (var h in _houses) if (h && !h.IsDead) n++; return n; } }
        /// <summary>집 체력 합 / 최대 합 (0..1).</summary>
        public float VillageHealth
        {
            get
            {
                float cur = 0f, max = 0f;
                foreach (var h in _houses) { max += h ? h.Max : _houseMax; if (h && !h.IsDead) cur += h.Current; }
                return max > 0f ? cur / max : 0f;
            }
        }

        /// <summary>단계가 바뀜 (새 단계, 웨이브 번호).</summary>
        public event Action<Phase, int> PhaseChanged;
        /// <summary>새 마을로 배치됨 (웨이브 번호).</summary>
        public event Action<int> LayoutChanged;
        /// <summary>집이 맞음 (UI 깜빡임).</summary>
        public event Action HouseHit;

        readonly List<Destructible> _houses = new List<Destructible>();
        float _houseMax = 300f;

        void Awake()
        {
            Instance = this;
            if (!spawner) spawner = FindFirstObjectByType<EnemySpawner>();
            if (spawner) spawner.startWave = 0;   // before the spawner's Start: the director starts the waves
        }
        void OnDestroy()
        {
            if (Instance == this) Instance = null;
            if (spawner) spawner.WaveCleared -= OnWaveCleared;
        }

        IEnumerator Start()
        {
            if (!spawner) spawner = FindFirstObjectByType<EnemySpawner>();
            if (!terraform) terraform = FindFirstObjectByType<Terraform>();
            if (!layouts) layouts = FindFirstObjectByType<VillageLayouts>();
            if (!spawner) { Debug.LogWarning("WaveDirector: no EnemySpawner"); yield break; }
            spawner.WaveCleared += OnWaveCleared;

            wave = 1;
            CollectHouses();
            FillStock(1);
            while (HoldStart) yield return null;   // (B 추가) 타이틀 화면이 끝날 때까지
            yield return Count(Phase.Intro, introTime);
            BeginWave(1);
        }

        /// <summary>지금 마을의 집을 다시 찾음 (새 배치 뒤).</summary>
        void CollectHouses()
        {
            foreach (var h in _houses) if (h) { h.Damaged -= OnHouseDamaged; h.Died -= OnHouseDied; }
            _houses.Clear();
            foreach (var d in FindObjectsByType<Destructible>(FindObjectsSortMode.None))
                if (d.kind == TargetKind.House && d.isActiveAndEnabled)
                {
                    _houses.Add(d);
                    _houseMax = d.Max;
                    d.Damaged += OnHouseDamaged;
                    d.Died += OnHouseDied;
                }
        }

        /// <summary>A destroyed house was rebuilt (VillageRebuilder): the new one takes the old one's place.</summary>
        public void ReplaceHouse(Destructible old, Destructible fresh)
        {
            if (!fresh || fresh.kind != TargetKind.House) return;
            int i = _houses.IndexOf(old);
            if (i >= 0) _houses[i] = fresh; else _houses.Add(fresh);
            fresh.Damaged += OnHouseDamaged;
            fresh.Died += OnHouseDied;
        }

        void OnHouseDamaged(Health h, float a, GameObject by) => HouseHit?.Invoke();
        void OnHouseDied(Health h) => CheckDefeat();

        void FillStock(int w)
        {
            if (spawner && spawner.waveSettings) ItemStock.Fill(spawner.waveSettings.Get(w));
        }

        IEnumerator Count(Phase p, float seconds)
        {
            SetPhase(p);
            countdown = seconds;
            while (countdown > 0f && phase == p)
            {
                countdown -= Time.deltaTime;
                yield return null;
            }
            countdown = 0f;
        }

        void BeginWave(int w)
        {
            if (phase == Phase.Defeat || phase == Phase.Victory) return;
            wave = w;
            spawner.StartWave(w, fillStock: false);
            SetPhase(Phase.Fight);
        }

        void OnWaveCleared(int w)
        {
            if (phase != Phase.Fight) return;
            if (w >= TotalWaves) { StartCoroutine(Win()); return; }
            StartCoroutine(Rest(w));
        }

        IEnumerator Rest(int cleared)
        {
            // 1) "웨이브 n 클리어!" on the old board
            ShowingClear = true;
            SetPhase(Phase.Rest);
            countdown = clearShow + restTime;
            float until = Time.time + clearShow;
            while (Time.time < until && phase == Phase.Rest && countdown > restTime)
            {
                countdown -= Time.deltaTime;
                yield return null;
            }
            if (phase != Phase.Rest) yield break;

            // 2) new game board: next wave's village, turrets cleared, next wave's stock
            wave = cleared + 1;
            ShowingClear = false;
            RestoreDugGround();
            if (layouts) layouts.Apply(wave);
            else if (terraform) terraform.ResetGreen();
            yield return null;   // old village destroyed at end of frame
            CollectHouses();
            FillStock(wave);
            LayoutChanged?.Invoke(wave);

            // 3) get ready
            countdown = Mathf.Min(countdown, restTime);
            SetPhase(Phase.Rest);
            while (countdown > 0f && phase == Phase.Rest)
            {
                countdown -= Time.deltaTime;
                yield return null;
            }
            countdown = 0f;
            if (phase == Phase.Rest) BeginWave(wave);
        }

        IEnumerator Win()
        {
            // ending: the ending village, and the green spreads over the whole map (no orange left)
            RestoreDugGround();
            if (layouts) layouts.ApplyEnding();
            else if (terraform) terraform.GreenAll();
            CollectHouses();
            SetPhase(Phase.Victory);
            if (restartAfter > 0f) { yield return new WaitForSeconds(restartAfter); Restart(); }
        }

        /// <summary>Ground dug during the wave goes back to how it was (new board).</summary>
        static void RestoreDugGround()
        {
            var digger = HandsOffMyPlanet.Dig.TerrainDigger.Instance;
            if (digger) digger.RestoreAll();
        }

        void CheckDefeat()
        {
            if (phase == Phase.Victory || phase == Phase.Defeat || _houses.Count == 0) return;
            // Died fires before the object is gone: count by health
            foreach (var h in _houses) if (h && !h.IsDead) return;
            spawner.StopWave();
            SetPhase(Phase.Defeat);
            StartCoroutine(ClearAfterDefeat());   // (A 추가)
            if (restartAfter > 0f) StartCoroutine(RestartLater());
        }

        /// <summary>(A 추가) 마을이 다 부서지면: 남은 구조물(나무·텐트·울타리·포탑·소품)과 초록 땅을 지우고 주황 땅만 남김.</summary>
        IEnumerator ClearAfterDefeat()
        {
            yield return new WaitForSeconds(1f);   // the last house breaks first
            if (terraform) terraform.ClearAll();
            foreach (var d in new List<Destructible>(Destructible.All))
            {
                if (!d) continue;
                d.gameObject.SetActive(false);
                Destroy(d.gameObject);
            }
        }

        IEnumerator RestartLater() { yield return new WaitForSeconds(restartAfter); Restart(); }

        /// <summary>처음부터 다시 (씬 다시 불러오기).</summary>
        public void Restart()
        {
            var s = SceneManager.GetActiveScene();
#if UNITY_EDITOR
            if (s.buildIndex < 0)   // not in Build Settings: editor-only way to reload it
            {
                UnityEditor.SceneManagement.EditorSceneManager.LoadSceneInPlayMode(s.path, new LoadSceneParameters(LoadSceneMode.Single));
                return;
            }
#endif
            SceneManager.LoadScene(s.buildIndex);
        }

        /// <summary>준비·쉬는 시간을 건너뛰고 바로 다음 단계.</summary>
        public void SkipWait()
        {
            if (phase == Phase.Intro) countdown = 0f;
            else if (phase == Phase.Rest) countdown = ShowingClear ? restTime : 0f;
        }

        /// <summary>
        /// 웨이브 건너뛰기 버튼: 지금 단계를 바로 끝내고 다음으로.
        ///   준비 → 웨이브 바로 시작 / 전투 → 남은 외계인 치우고 클리어 처리 (다음 마을로) / 쉬는 시간 → 다음 웨이브 바로 시작.
        /// </summary>
        public void SkipWave()
        {
            switch (phase)
            {
                case Phase.Intro: countdown = 0f; break;
                case Phase.Rest: countdown = 0f; break;   // still showing "cleared": swaps the village and starts at once
                case Phase.Fight:
                    spawner.StopWave();
                    foreach (var e in new List<EnemyAI>(EnemyAI.All)) if (e) Destroy(e.gameObject);
                    OnWaveCleared(wave);
                    break;
            }
        }

        void SetPhase(Phase p)
        {
            phase = p;
            PhaseChanged?.Invoke(p, wave);
        }

        void Update()
        {
#if UNITY_EDITOR
            // editor shortcuts for testing: N = skip (same as the board button), R = restart
            var kb = UnityEngine.InputSystem.Keyboard.current;
            if (kb == null) return;
            if (kb.nKey.wasPressedThisFrame) SkipWave();
            if (kb.rKey.wasPressedThisFrame) Restart();
#endif
        }
    }
}
