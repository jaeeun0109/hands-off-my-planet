using HandsOffMyPlanet.Gameplay;
using HandsOffMyPlanet.VR;
using UnityEngine;
using UnityEngine.AI;

namespace HandsOffMyPlanet.Dig
{
    // 발밑을 판 외계인에게 TerrainDigger가 붙인다. (AI 작성)
    // 떨어지는 동안 버둥대고 → 판 바닥에 닿으면 넘어졌다 일어나고 → 발밑에 길(NavMesh)이 있으면 다시 걷는다.
    // 길이 없으면(구덩이 안이 좁으면) 그 자리에 서 있다가, 길이 생기면 걷는다.
    // 움직이는 동안은 팀원의 EnemyAI.Paused를 켜서 AI와 길찾기가 몸을 놓게 한다.
    [DisallowMultipleComponent]
    public class PitTrap : MonoBehaviour
    {
        const float Gravity = 9.81f;
        const float FallSeconds = 6.2f;     // FallGetUp 길이 (148프레임 / 24fps)
        const float RegrabGap = 0.3f;       // 서 있는 동안 발밑이 이만큼 더 꺼지면 다시 떨어진다
        const float RetryInterval = 0.5f;   // 길이 없을 때 다시 볼 간격
        const float WalkSearch = 1.5f;      // 이 거리 안에 길이 있어야 걷는다
        const float WalkHeightGap = 1f;     // 그 길이 발 높이와 이만큼 안에 있어야 한다 (옛 땅 높이 길 말고)

        static readonly int FallHash = Animator.StringToHash("Fall");
        static readonly int GrabbedHash = Animator.StringToHash("IsGrabbed");

        enum State { Falling, Down, Waiting }

        TerrainDigger _digger;
        EnemyAI _ai;
        EnemyGrab _grab;
        NavMeshAgent _agent;
        Animator _anim;
        State _state;
        float _vy, _timer;

        public void Begin(TerrainDigger digger)
        {
            Init(digger);
            StartFalling();
        }

        // 공사 UFO가 땅을 채울 때: 넘어지지 않고 선 채로 땅을 따라 올라오다가, 길이 새 땅 높이로 구워지면 다시 걷는다.
        // 이미 떨어지는 중이거나 누워 있으면 그대로 둔다 (그 상태도 땅 높이를 따라간다).
        public void BeginLift(TerrainDigger digger)
        {
            bool busy = _digger != null;
            Init(digger);
            if (busy) return;
            _state = State.Waiting;
            _timer = RetryInterval;
        }

        void Init(TerrainDigger digger)
        {
            _digger = digger;
            _ai = GetComponent<EnemyAI>();
            _grab = GetComponent<EnemyGrab>();
            _agent = GetComponent<NavMeshAgent>();
            _anim = GetComponentInChildren<Animator>();
            if (_ai != null) _ai.Paused = true;
        }

        void StartFalling()
        {
            _state = State.Falling;
            _vy = 0f;
            if (_anim != null) _anim.SetBool(GrabbedHash, true);   // 떨어지는 동안 버둥대기
        }

        void Update()
        {
            if (_ai == null || _digger == null || (_ai.Health != null && _ai.Health.IsDead)) { Destroy(this); return; }
            if (_grab != null && (_grab.IsHeld || _grab.IsAirborne)) { Destroy(this); return; }   // 손에 잡히면 손이 맡는다

            Vector3 p = transform.position;
            if (!_digger.TryGetSurface(p, out float ground)) ground = p.y;

            if (_state == State.Falling)
            {
                _vy += Gravity * Time.deltaTime;
                p.y -= _vy * Time.deltaTime;
                if (p.y <= ground)
                {
                    p.y = ground;
                    _state = State.Down;
                    _timer = FallSeconds;
                    if (_anim != null) { _anim.SetBool(GrabbedHash, false); _anim.SetTrigger(FallHash); }   // 바닥에 닿으면 넘어지기
                }
                transform.position = p;
                return;
            }

            if (ground < p.y - RegrabGap) { StartFalling(); return; }   // 누워 있는 동안 더 파였다
            p.y = ground;
            transform.position = p;

            _timer -= Time.deltaTime;
            if (_timer > 0f) return;
            if (TryWalk(p)) { Destroy(this); return; }
            _state = State.Waiting;        // 걸을 곳이 없으면 서 있다가 다시 본다
            _timer = RetryInterval;
        }

        bool TryWalk(Vector3 p)
        {
            if (!_digger.NavUpToDate) return false;   // 길이 아직 옛 땅 높이면 (판 뒤, 채운 뒤 굽기 전) 기다린다
            if (_agent == null) { _ai.Paused = false; return true; }
            NavMeshQueryFilter filter = new NavMeshQueryFilter { agentTypeID = _agent.agentTypeID, areaMask = NavMesh.AllAreas };
            if (!NavMesh.SamplePosition(p, out NavMeshHit hit, WalkSearch, filter)) return false;
            if (Mathf.Abs(hit.position.y - p.y) > WalkHeightGap) return false;
            _ai.Paused = false;            // EnemyAI가 가장 가까운 길에 올려서 다시 걷게 한다
            return true;
        }
    }
}
