// AI 작성 (Claude) — 공사용 UFO가 판 땅을 채운다.
// TerrainDigger.Dug(판 자리)를 판 순서대로 받는다. 바로 앞에 판 자리와 가까우면(followRadius) 그 자리를 맡은 UFO가
// 이어서 맡아 조금씩 옮겨 가며 채우고, 멀면 다른 UFO가 온다. 동시에 떠 있는 UFO는 웨이브마다 상한이 있고,
// 상한이 차면 그 자리는 기다렸다가 일을 마친 UFO가 가까운 것부터 맡는다.
// 채우는 건 TerrainDigger.Fill. 구덩이에 빠진 외계인은 땅을 따라 밀려 올라온다 (PitTrap).
using System.Collections.Generic;
using HandsOffMyPlanet.Dig;
using HandsOffMyPlanet.Gameplay;
using UnityEngine;

public class RepairUfos : MonoBehaviour
{
    [Tooltip("공사용 UFO 프리팹 (UFO_Construction)")]
    public GameObject ufoPrefab;
    [Tooltip("웨이브별 동시에 떠 있는 UFO 상한 (웨이브 1부터). 넘는 웨이브는 마지막 값")]
    public int[] maxPerWave = { 2, 3, 4, 5, 6 };

    [Header("일 나누기 (월드 m)")]
    [Tooltip("바로 앞에 판 자리에서 이 안이면 같은 UFO가 이어서 맡는다")]
    public float followRadius = 8f;
    [Tooltip("한 자리에서 채우는 반경")]
    public float fillRadius = 3.5f;
    [Tooltip("판 뒤 이만큼(초) 지나야 UFO가 출발한다")]
    public float startDelay = 2f;

    [Header("채우기")]
    [Tooltip("초당 올리는 높이 (월드 m)")]
    public float fillSpeed = 1.5f;

    [Header("비행")]
    [Tooltip("일할 때 맵 높이 위로 떠 있는 높이 (월드 m)")]
    public float hoverHeight = 4f;
    [Tooltip("다음 자리로 옮길 때 속도 (m/s)")]
    public float workSpeed = 5f;
    [Tooltip("들어오고 나갈 때 속도 (m/s)")]
    public float flySpeed = 35f;
    [Tooltip("맵 가운데에서 이만큼 바깥, 이만큼 위에서 들어오고 그쪽으로 나간다")]
    public float entryDistance = 140f, entryHeight = 70f;
    [Tooltip("할 일 없이 이만큼(초) 지나면 떠난다")]
    public float idleLeave = 3f;

    enum State { In, Work, Out }

    class Worker
    {
        public Transform t;
        public ConstructionUfo ufo;
        public State state;
        public readonly List<Vector3> todo = new List<Vector3>();
        public Vector3 exit;
        public float idle;
    }

    readonly List<Worker> _workers = new List<Worker>();
    readonly List<(Vector3 p, float t)> _incoming = new List<(Vector3, float)>();
    readonly List<Vector3> _waiting = new List<Vector3>();
    Worker _last;          // 바로 앞에 판 자리를 맡은 UFO
    Vector3 _lastPoint;
    TerrainDigger _digger;
    EnemySpawner _spawner;

    void OnEnable()
    {
        _digger = TerrainDigger.Instance ? TerrainDigger.Instance : FindFirstObjectByType<TerrainDigger>();
        _spawner = FindFirstObjectByType<EnemySpawner>();
        if (_digger) _digger.Dug += OnDug;
    }

    void OnDisable()
    {
        if (_digger) _digger.Dug -= OnDug;
    }

    void OnDug(Vector3 world) => _incoming.Add((world, Time.time));

    int Cap()
    {
        if (maxPerWave == null || maxPerWave.Length == 0) return 1;
        int w = _spawner ? Mathf.Max(1, _spawner.CurrentWave) : 1;
        return maxPerWave[Mathf.Min(w, maxPerWave.Length) - 1];
    }

    int Busy()
    {
        int n = 0;
        foreach (var w in _workers) if (w.state != State.Out) n++;
        return n;
    }

    void Update()
    {
        // 판 지 startDelay 지난 자리부터 판 순서대로 나눠 준다
        while (_incoming.Count > 0 && Time.time - _incoming[0].t >= startDelay)
        {
            Assign(_incoming[0].p);
            _incoming.RemoveAt(0);
        }
        // 기다리는 자리가 있는데 자리가 비었으면 (UFO가 떠났으면) 새로 부른다
        while (_waiting.Count > 0 && Busy() < Cap() && ufoPrefab)
        {
            Spawn(_waiting[0]);
            _waiting.RemoveAt(0);
        }

        for (int i = _workers.Count - 1; i >= 0; i--)
        {
            var w = _workers[i];
            if (!w.t) { _workers.RemoveAt(i); continue; }
            if (Step(w)) { Destroy(w.t.gameObject); _workers.RemoveAt(i); }
        }
    }

    void Assign(Vector3 p)
    {
        if (_last != null && _last.t && _last.state != State.Out && Flat(p - _lastPoint) <= followRadius)
            _last.todo.Add(p);                          // 이어서 판 자리: 같은 UFO가 옮겨 가며
        else if (Busy() < Cap() && ufoPrefab)
            _last = Spawn(p);                           // 멀면 새 UFO
        else
        {
            _waiting.Add(p);                            // 상한이 찼으면 기다린다
            _last = null;
        }
        _lastPoint = p;
    }

    Worker Spawn(Vector3 p)
    {
        var center = GameWorld.MapCenter;
        var dir = p - center; dir.y = 0f;
        dir = dir.sqrMagnitude > 0.01f ? dir.normalized : Vector3.back;
        var start = center + dir * entryDistance + Vector3.up * entryHeight;
        var go = Instantiate(ufoPrefab, start, Quaternion.LookRotation(-dir, Vector3.up), transform);
        var w = new Worker { t = go.transform, ufo = go.GetComponent<ConstructionUfo>(), state = State.In, exit = start };
        w.todo.Add(p);
        _workers.Add(w);
        return w;
    }

    /// <summary>한 프레임 움직인다. 다 떠나서 지울 때가 되면 true.</summary>
    bool Step(Worker w)
    {
        float dt = Time.deltaTime;
        if (w.ufo) w.ufo.SetWorking(w.state == State.Work && w.todo.Count > 0);   // 도착해서 채우는 동안만 팔 애니메이션과 기울기
        if (w.state == State.Out)
        {
            Beam(w, false, Vector3.zero);
            w.t.position = Vector3.MoveTowards(w.t.position, w.exit, flySpeed * dt);
            return (w.t.position - w.exit).sqrMagnitude < 1f;
        }

        if (w.todo.Count == 0 && !TakeWaiting(w))
        {
            Beam(w, false, Vector3.zero);
            w.idle += dt;
            if (w.idle > idleLeave) Leave(w);
            return false;
        }
        w.idle = 0f;

        var target = w.todo[0];
        var hover = new Vector3(target.x, GameWorld.MapCenter.y + hoverHeight, target.z);
        float speed = w.state == State.In ? flySpeed : workSpeed;
        w.t.position = Vector3.MoveTowards(w.t.position, hover, speed * dt);
        if ((w.t.position - hover).sqrMagnitude > 0.25f) { Beam(w, w.state == State.Work, target); return false; }   // 일하다 옆 자리로 옮길 땐 빛기둥 유지

        w.state = State.Work;
        bool left = _digger && _digger.Fill(target, fillRadius, fillSpeed * dt);
        Beam(w, left, target);                          // 채우는 동안만 빛기둥
        if (!left) w.todo.RemoveAt(0);                  // 다 찼다: 다음 자리
        return false;
    }

    // 기다리는 자리 중 가장 가까운 것을 맡는다
    bool TakeWaiting(Worker w)
    {
        if (_waiting.Count == 0) return false;
        int best = 0;
        float bd = float.MaxValue;
        for (int i = 0; i < _waiting.Count; i++)
        {
            float d = Flat(_waiting[i] - w.t.position);
            if (d < bd) { bd = d; best = i; }
        }
        w.todo.Add(_waiting[best]);
        _waiting.RemoveAt(best);
        return true;
    }

    void Leave(Worker w)
    {
        w.state = State.Out;
        var center = GameWorld.MapCenter;
        var dir = w.t.position - center; dir.y = 0f;
        dir = dir.sqrMagnitude > 0.01f ? dir.normalized : Vector3.back;
        w.exit = center + dir * entryDistance + Vector3.up * entryHeight;
        if (_last == w) _last = null;
    }

    void Beam(Worker w, bool on, Vector3 at)
    {
        if (!w.ufo) return;
        float y = GameWorld.MapCenter.y;
        if (on && _digger) _digger.TryGetSurface(at, out y);
        w.ufo.SetBeam(on, y);
    }

    static float Flat(Vector3 v) { v.y = 0f; return v.magnitude; }
}
