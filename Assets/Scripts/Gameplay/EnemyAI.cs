using System.Collections;   // (B 추가)
using System.Collections.Generic;
using UnityEngine;
using UnityEngine.AI;

namespace HandsOffMyPlanet.Gameplay
{
    /// <summary>
    /// Walks to a village object and hits it until it breaks.
    ///   Alien : attacks everything except houses (nearest first).
    ///   Boss  : attacks houses first (nearest first); when no house is left, everything else.
    ///   Props (TargetKind.Prop) are ignored by both.
    /// Walks on the baked NavMesh when it has a NavMeshAgent (around houses and rocks);
    /// without one it steers in a straight line over the ground.
    /// </summary>
    [RequireComponent(typeof(Health))]
    [SelectionBase]   // clicking the model in the Scene view selects this object (where the stats are)
    public class EnemyAI : MonoBehaviour
    {
        public enum Role { Alien, Boss }

        [Header("적 종류 (체력은 위의 Health 컴포넌트에서)")]
        [Tooltip("Alien: 집 빼고 공격 (다른 게 다 부서지면 집) / Boss: 집 먼저, 집이 없으면 나머지")]
        public Role role = Role.Alien;

        [Header("공격")]
        [Tooltip("한 번 때릴 때 주는 피해")]
        public float attackDamage = 10f;
        [Tooltip("때리는 간격 (초)")]
        public float attackInterval = 1.2f;
        [Tooltip("목표 표면까지 이 거리 안이면 때림")]
        public float attackRange = 1.5f;
        [Tooltip("공격이 나가는 곳 (루트 기준, 스케일 곱하기 전). 가슴 높이. 사이에 막힌 물체를 찾을 때, 보스 레이저 시작점")]   // (B 추가)
        public Vector3 attackOrigin = new Vector3(0f, 0.454f, 0.14f);

        [Header("이동")]
        [Tooltip("걷는 속도 (초당 거리)")]
        public float moveSpeed = 4f;
        [Tooltip("도는 속도 (초당 각도)")]
        public float turnSpeed = 360f;
        [Tooltip("걷는 동안 더 가까운 목표를 다시 찾는 간격 (초)")]
        public float retargetInterval = 0.5f;
        [Tooltip("부수려는 목표 둘레 이 거리(m) 안에 포탑이 있으면 포탑부터 부숨 (0 = 끔)")]
        public float turretGuardRadius = 8f;

        [Header("목표 고르기 (반경 안 우선순위)")]
        [Tooltip("이 반경(m) 안에 있는 것 중에서 아래 우선순위대로 부술 것을 고름. 반경 안에 아무것도 없으면 가장 가까운 것으로 걸어감")]
        public float senseRadius = 15f;
        [Tooltip("부수는 순서 (위가 먼저). 같은 순위면 가까운 것부터. 비우면 종류별 기본값\n" +
                 "일반: 포탑 > 울타리 > 나무 > 텐트 > 집 / 보스: 집 > 포탑 > 울타리 > 나무 > 텐트")]
        public TargetKind[] priority = new TargetKind[0];

        [Header("몰리지 않기")]
        [Tooltip("이 거리(m) 안을 한 자리로 봄: 다른 외계인들이 이미 노리는 목표가 이 안에 있으면 그 자리는 붐비는 곳")]
        public float crowdRadius = 6f;
        [Tooltip("한 자리를 노리는 외계인이 이만큼이면 꽉 참: 다른 자리를 고름 (보스는 2마리로 셈)")]
        public int crowdLimit = 3;
        [Tooltip("붐비는 자리 감점: 노리는 외계인 1마리당 이만큼(m) 더 먼 것처럼 침")]
        public float crowdPenalty = 8f;

        public static readonly List<EnemyAI> All = new List<EnemyAI>();

        static readonly int IsAttackingId = Animator.StringToHash("IsAttacking");
        static readonly int LaserId = Animator.StringToHash("Laser");
        static readonly int IsGrabbedId = Animator.StringToHash("IsGrabbed");

        Health _health;
        Animator _anim;
        Destructible _target;
        float _nextAttack, _nextRetarget, _nextPath;
        bool _attacking;
        bool _hasAttackParam, _hasLaserParam, _hasGrabParam;

        NavMeshAgent _agent;
        bool _paused;

        public Health Health => _health;
        public Destructible Target => _target;
        /// <summary>(B 추가) World point the attack comes from (chest).</summary>
        public Vector3 AttackOrigin => transform.TransformPoint(attackOrigin);
        /// <summary>Set while the god holds or has thrown it (it doesn't walk or attack; the NavMesh lets go of it).</summary>
        public bool Paused
        {
            get => _paused;
            set
            {
                if (_paused == value) return;
                _paused = value;
                _offMesh = false; _stuckSince = -1f;
                if (!_agent) return;
                if (value) _agent.enabled = false;   // the hand / physics moves it now
                else ResumeAgent();
            }
        }

        void Awake()
        {
            _health = GetComponent<Health>();
            _agent = GetComponent<NavMeshAgent>();
            if (_agent)
            {
                _agent.stoppingDistance = attackRange * 0.9f;
                _agent.autoBraking = true;
                _navGap = NavMesh.GetSettingsByID(_agent.agentTypeID).agentRadius + 0.4f;
            }
            if (priority == null || priority.Length == 0)
                priority = role == Role.Boss
                    ? new[] { TargetKind.House, TargetKind.Turret, TargetKind.Fence, TargetKind.Tree, TargetKind.Tent }
                    : new[] { TargetKind.Turret, TargetKind.Fence, TargetKind.Tree, TargetKind.Tent, TargetKind.House };
            _rank = new int[System.Enum.GetValues(typeof(TargetKind)).Length];
            for (int k = 0; k < _rank.Length; k++) _rank[k] = int.MaxValue;   // not in the list = never picked
            for (int k = 0; k < priority.Length; k++)
                if (_rank[(int)priority[k]] == int.MaxValue) _rank[(int)priority[k]] = k;

            _anim = GetComponentInChildren<Animator>();
            if (_anim)
            {
                _anim.applyRootMotion = false;   // this script moves the body
                foreach (var p in _anim.parameters)
                {
                    if (p.nameHash == IsAttackingId) _hasAttackParam = true;
                    if (p.nameHash == LaserId) _hasLaserParam = true;
                    if (p.nameHash == IsGrabbedId) _hasGrabParam = true;
                }
            }
        }

        void OnEnable() => All.Add(this);
        void OnDisable() => All.Remove(this);

        void Update()
        {
            if (_health.IsDead) { SetAttacking(false); if (_agent) _agent.enabled = false; enabled = false; return; }
            if (Paused || (_hasGrabParam && _anim.GetBool(IsGrabbedId))) { SetAttacking(false); return; }   // held / thrown by the god

            // (A 추가) safety net: under the ground / inside a structure / off the map → back onto open ground (or out of the wave)
            if (Time.time >= _nextInsideCheck)
            {
                _nextInsideCheck = Time.time + watchdogInterval;
                Watchdog();
                if (_health.IsDead) return;
            }

            bool lost = !_target || !_target.IsTargetable;
            if (lost || Time.time >= _nextRetarget)
            {
                if (lost || !_attacking) _target = PickTarget();
                else
                {
                    // already hitting something: something higher on the list that came within reach now comes first
                    var better = BestInRange();
                    if (better && _rank[(int)better.kind] < _rank[(int)_target.kind]) { _target = better; SetAttacking(false); }
                }
                _nextRetarget = Time.time + retargetInterval;
            }
            bool nav = _agent && _agent.enabled && _agent.isOnNavMesh;
            if (!_target) { SetAttacking(false); if (nav) _agent.isStopped = true; return; }

            var pos = transform.position;
            var aim = _target.ClosestPoint(pos);
            var to = aim - pos; to.y = 0f;
            float dist = to.magnitude;
            // the NavMesh stops short of what it attacks (its colliders are cut out by the agent radius):
            // standing at the end of the mesh next to it counts as in reach
            float reach = attackRange + (nav ? _navGap : 0f);
            if (_agent && StrandedCheck(nav, dist, reach, aim)) { nav = false; reach = attackRange; }   // cut off from the target on the NavMesh: straight at it

            // walking: the NavMesh agent turns the body; standing to attack: face the target here
            if (dist > 0.01f && (!nav || dist <= reach))
            {
                var look = Quaternion.LookRotation(to / dist, Vector3.up);
                transform.rotation = Quaternion.RotateTowards(transform.rotation, look, turnSpeed * Time.deltaTime);
            }

            if (dist > reach)
            {
                if (_attacking) SetAttacking(false);
                if (nav)
                {
                    // walk around houses / rocks on the baked NavMesh (speed = the agent's, matched to the walk animation)
                    _agent.isStopped = false;
                    _agent.updateRotation = true;
                    // new path now and then, or when the target point moved (not every frame: the agent's own
                    // destination is snapped onto the mesh, away from the aim, and a path asked every frame never finishes)
                    if (Time.time >= _nextPath || (_pathAim - aim).sqrMagnitude > 1f)
                    {
                        _agent.SetDestination(aim);
                        _pathAim = aim;
                        _nextPath = Time.time + retargetInterval;
                    }
                }
                else
                {
                    var step = Mathf.Min(moveSpeed * Time.deltaTime, dist - attackRange * 0.9f);
                    var dir = to / Mathf.Max(dist, 0.0001f);
                    var next = pos + dir * step;
                    if (GameWorld.TryGroundPoint(next, out var g))
                    {
                        // (A 추가) walking straight never climbs steep ground (mountains, map rim): give up this target, back to the NavMesh
                        if (step > 1e-4f && (g.y - pos.y) / step > maxStraightSlope) { LeaveStraightWalk(); return; }
                        next.y = g.y;
                    }
                    // (A 추가) walking straight never goes through a house / tree / fence in the way: it hits that instead
                    if (step > 0f && StructureAhead(pos, dir, step) is Destructible blocker && blocker != _target)
                    {
                        _target = blocker;
                        _nextRetarget = Time.time + retargetInterval;
                        return;
                    }
                    transform.position = next;
                }
            }
            else
            {
                if (nav) { _agent.isStopped = true; _agent.updateRotation = false; }
                RetargetIfBlocked();   // (B 추가)
                if (!_attacking)
                {
                    SetAttacking(true);
                    _nextAttack = Time.time + attackInterval * 0.5f;   // first hit lands mid-swing
                }
                if (Time.time >= _nextAttack)
                {
                    _nextAttack = Time.time + attackInterval;
                    _target.TakeDamage(attackDamage, gameObject);
                }
            }
        }

        /// <summary>A full NavMesh path from a to (near) b exists.</summary>
        public static bool Reaches(Vector3 a, Vector3 b, NavMeshQueryFilter filter)
        {
            if (NavMesh.SamplePosition(b, out var hb, 6f, filter)) b = hb.position;
            var path = new NavMeshPath();
            return NavMesh.CalculatePath(a, b, filter, path) && path.status == NavMeshPathStatus.PathComplete;
        }

        // targets this alien couldn't walk up to, skipped until then (Time.time)
        readonly Dictionary<Destructible, float> _unreachable = new Dictionary<Destructible, float>();

        bool Skipped(Destructible d) => _unreachable.Count > 0 && _unreachable.TryGetValue(d, out var until) && Time.time < until;

        // stuck on a NavMesh patch not joined to the target: walk straight at it until back on the joined mesh
        float _stuckSince = -1f, _nextRejoin;
        bool _offMesh;
        Vector3 _pathAim = new Vector3(1e9f, 0f, 0f);
        float _navGap;   // how far short of an obstacle the NavMesh ends (baked agent radius + a little)

        /// <summary>True while it walks straight (off the NavMesh) out of a cut-off patch.</summary>
        bool StrandedCheck(bool nav, float dist, float reach, Vector3 aim)
        {
            if (_offMesh)
            {
                if (Time.time < _nextRejoin) return true;
                _nextRejoin = Time.time + 0.5f;
                if (InsideStructure()) { LeaveStraightWalk(); return _offMesh; }   // (A 추가) got inside a house: out onto the NavMesh
                var filter = new NavMeshQueryFilter { agentTypeID = _agent.agentTypeID, areaMask = NavMesh.AllAreas };
                if (NavMesh.SamplePosition(transform.position, out var hit, 1.5f, filter) && _target && Reaches(hit.position, _target.ClosestPoint(hit.position), filter))
                {
                    _offMesh = false;
                    _agent.enabled = true;
                    _agent.Warp(hit.position);
                    _nextPath = 0f;
                    return false;
                }
                return true;
            }
            if (!nav || dist <= reach) { _stuckSince = -1f; return false; }
            // standing still short of the target...
            bool still = !_agent.pathPending && _agent.velocity.sqrMagnitude < 0.04f;
            if (!still) { _stuckSince = -1f; return false; }
            if (_stuckSince < 0f) { _stuckSince = Time.time; return false; }
            if (Time.time - _stuckSince < 1.5f) return false;
            _stuckSince = -1f;
            // ...because its target stands where the path can't get to (boxed in between houses): leave it, take another
            if (_agent.pathStatus == NavMeshPathStatus.PathPartial && _target)
            {
                _unreachable[_target] = Time.time + 10f;
                _target = null;
                _nextRetarget = 0f;
                return false;
            }
            // ...because the NavMesh here is not joined to it (not just waiting behind other aliens)
            var f = new NavMeshQueryFilter { agentTypeID = _agent.agentTypeID, areaMask = NavMesh.AllAreas };
            if (Reaches(transform.position, aim, f)) return false;
            _offMesh = true;
            _nextRejoin = Time.time + 0.5f;
            _agent.enabled = false;
            return true;
        }

        [Tooltip("(A 추가) 길이 끊겨 똑바로 걸을 때 오를 수 있는 최대 경사 (높이/거리). 넘으면 그 목표를 포기하고 길로 돌아감")]
        public float maxStraightSlope = 0.7f;

        static readonly Collider[] s_hits = new Collider[16];
        float _nextInsideCheck;

        [Header("(A 추가) 안전장치: 땅 밑·구조물 안·맵 밖")]
        [Tooltip("확인 간격 (초)")]
        public float watchdogInterval = 1f;
        [Tooltip("땅 표면보다 이만큼(m) 아래면 땅 밑에 묻힌 것으로 봄")]
        public float buriedDepth = 0.5f;
        [Tooltip("옮겨도 계속 이상하면 이 횟수 뒤 죽은 것으로 처리 (웨이브가 끝나도록)")]
        public int watchdogStrikes = 3;
        int _strikes;

        /// <summary>
        /// (A 추가) Not held / thrown: under the ground surface, inside a house / tree / fence, or off the map
        /// → moved onto the nearest open NavMesh spot. Still wrong after a few tries (or nowhere to go): dies,
        /// so the wave can end.
        /// </summary>
        void Watchdog()
        {
            var pos = transform.position;
            float ground;
            var digger = HandsOffMyPlanet.Dig.TerrainDigger.Instance;
            bool hasGround = digger && digger.TryGetSurface(pos, out ground) ? true : TryGround(pos, out ground);
            bool offMap = !hasGround || Flat(pos, GameWorld.MapCenter) > GameWorld.MapRadius + 5f;
            bool buried = !offMap && ground - pos.y > buriedDepth;
            bool inside = !offMap && !buried && InsideStructure();
            if (!offMap && !buried && !inside) { _strikes = 0; return; }

            if (digger && buried)
            {
                // a filled pit over it (walked in on the NavMesh before it was rebaked to the new ground):
                // stands up on the filled ground and waits for the new NavMesh, like when the pit is filled on it
                if (!TryGetComponent(out HandsOffMyPlanet.Dig.PitTrap trap)) trap = gameObject.AddComponent<HandsOffMyPlanet.Dig.PitTrap>();
                _offMesh = false; _stuckSince = -1f;
                trap.BeginLift(digger);
                _strikes = 0;
                return;
            }

            _strikes++;
            if (_strikes <= watchdogStrikes && TryOpenSpot(pos, out var spot))
            {
                _offMesh = false; _stuckSince = -1f;
                if (_target && inside) _unreachable[_target] = Time.time + 10f;
                _target = null; _nextRetarget = 0f;
                transform.SetPositionAndRotation(spot, Quaternion.Euler(0f, transform.eulerAngles.y, 0f));
                if (_agent) { _agent.enabled = true; _agent.Warp(spot); }
                _nextPath = 0f;
                return;
            }
            _health.TakeDamage(_health.Max * 100f + 1f, null);
        }

        static float Flat(Vector3 a, Vector3 b) { a.y = b.y = 0f; return Vector3.Distance(a, b); }

        static bool TryGround(Vector3 p, out float y)
        {
            y = p.y;
            if (!GameWorld.TryGroundPoint(new Vector3(p.x, GameWorld.GroundTopMax + 20f, p.z), out var g)) return false;
            y = g.y;
            return true;
        }

        /// <summary>Nearest NavMesh spot that is on the drawn ground and not inside a structure.</summary>
        bool TryOpenSpot(Vector3 from, out Vector3 spot)
        {
            spot = from;
            if (!_agent) return false;
            var filter = new NavMeshQueryFilter { agentTypeID = _agent.agentTypeID, areaMask = NavMesh.AllAreas };
            var digger = HandsOffMyPlanet.Dig.TerrainDigger.Instance;
            foreach (float r in new[] { 2f, 5f, 12f, 30f })
                for (int k = 0; k < 8; k++)
                {
                    var probe = from + (k == 0 ? Vector3.zero : Quaternion.Euler(0f, k * 45f, 0f) * Vector3.forward * r * 0.6f);
                    if (!NavMesh.SamplePosition(probe, out var hit, r, filter)) continue;
                    var p = hit.position;
                    float g;
                    if (!(digger && digger.TryGetSurface(p, out g)) && !TryGround(p, out g)) continue;
                    if (g - p.y > buriedDepth) continue;   // the NavMesh here is still under newly filled ground
                    int n = Physics.OverlapSphereNonAlloc(p + Vector3.up * 0.5f, 0.3f, s_hits, ~0, QueryTriggerInteraction.Ignore);
                    bool blocked = false;
                    for (int i = 0; i < n && !blocked; i++)
                    {
                        var d = s_hits[i].GetComponentInParent<Destructible>();
                        blocked = d && d.kind != TargetKind.Prop && d.IsTargetable;
                    }
                    if (blocked) continue;
                    spot = p;
                    return true;
                }
            return false;
        }

        /// <summary>(A 추가) A standing structure (not a prop) right in front, within this step.</summary>
        Destructible StructureAhead(Vector3 pos, Vector3 dir, float step)
        {
            float r = _agent ? _agent.radius : 0.4f;
            var from = pos + Vector3.up * (r + 0.1f);
            foreach (var hit in Physics.SphereCastAll(from, r, dir, step + 0.05f, ~0, QueryTriggerInteraction.Ignore))
            {
                var d = hit.collider.GetComponentInParent<Destructible>();
                if (d && d.kind != TargetKind.Prop && d.IsTargetable) return d;
            }
            return null;
        }

        /// <summary>(A 추가) Standing inside a structure's collider (walked in while off the NavMesh).</summary>
        bool InsideStructure()
        {
            var p = transform.position + Vector3.up * 0.5f;
            int n = Physics.OverlapSphereNonAlloc(p, 0.05f, s_hits, ~0, QueryTriggerInteraction.Ignore);
            for (int i = 0; i < n; i++)
            {
                var d = s_hits[i].GetComponentInParent<Destructible>();
                if (d && d.kind != TargetKind.Prop && d.IsTargetable) return true;
            }
            return false;
        }

        /// <summary>(A 추가) Stop walking straight: this target is skipped a while, back on the nearest NavMesh spot.</summary>
        void LeaveStraightWalk()
        {
            if (_target) _unreachable[_target] = Time.time + 10f;
            _target = null;
            _nextRetarget = 0f;
            _offMesh = false;
            ResumeAgent();
            if (_agent && !_agent.enabled) _offMesh = true;   // no NavMesh near at all: stays off it
        }

        /// <summary>Back on the NavMesh after being let go (nearest walkable spot).</summary>
        void ResumeAgent()
        {
            if (!_agent || _health.IsDead) return;
            var filter = new NavMeshQueryFilter { agentTypeID = _agent.agentTypeID, areaMask = NavMesh.AllAreas };
            if (!NavMesh.SamplePosition(transform.position, out var hit, 10f, filter)) return;   // no walkable spot near: stay off
            transform.position = hit.position;
            transform.rotation = Quaternion.Euler(0f, transform.eulerAngles.y, 0f);
            _agent.enabled = true;
            _agent.Warp(hit.position);
            _nextPath = 0f;
        }

        int[] _rank;   // TargetKind -> place in `priority` (lower = first)

        /// <summary>
        /// Within senseRadius of this alien: the highest-priority kind there, nearest of that kind.
        /// Distance to the object's surface (a big house counts from its wall, not its middle).
        /// </summary>
        Destructible BestInRange()
        {
            if (senseRadius <= 0f) return null;
            GatherOthers();
            Destructible best = null;
            int bestRank = int.MaxValue;
            float bestCost = float.MaxValue, r2 = senseRadius * senseRadius, far2 = (senseRadius + 15f) * (senseRadius + 15f);
            var p = transform.position;
            foreach (var d in Destructible.All)
            {
                if (!d || !d.IsTargetable || Skipped(d)) continue;
                int rank = _rank[(int)d.kind];
                if (rank == int.MaxValue || rank > bestRank) continue;
                var c = d.transform.position - p; c.y = 0f;
                if (c.sqrMagnitude > far2) continue;   // cheap first test on the centre
                var off = d.ClosestPoint(p) - p; off.y = 0f;
                float dist2 = off.sqrMagnitude;
                if (dist2 > r2) continue;
                int crowd = Crowd(d);
                if (crowd >= crowdLimit) continue;   // that spot is full: leave it to the others
                float cost = Mathf.Sqrt(dist2) + crowd * crowdPenalty;
                if (rank < bestRank || cost < bestCost) { bestRank = rank; bestCost = cost; best = d; }
            }
            return best;
        }

        // where the other aliens are going (taken once per pick: a few aliens, cheap)
        static readonly List<(Vector3 p, int weight)> s_others = new List<(Vector3, int)>();

        void GatherOthers()
        {
            s_others.Clear();
            foreach (var e in All)
                if (e && e != this && e._target && !e._health.IsDead)
                    s_others.Add((e._target.transform.position, e.role == Role.Boss ? 2 : 1));
        }

        /// <summary>How many other aliens are after something within crowdRadius of d.</summary>
        int Crowd(Destructible d)
        {
            if (crowdRadius <= 0f) return 0;
            int n = 0;
            float r2 = crowdRadius * crowdRadius;
            var q = d.transform.position;
            foreach (var (p, w) in s_others)
            {
                float dx = p.x - q.x, dz = p.z - q.z;
                if (dx * dx + dz * dz <= r2) n += w;
            }
            return n;
        }

        // ---------------- (B 추가) blocked attacks, things placed on top ----------------

        static readonly RaycastHit[] _hits = new RaycastHit[16];

        /// <summary>
        /// Nearest collider on the line from → to (not triggers, not aliens), up to a little past "to"
        /// so the target itself counts. False when nothing is there.
        /// </summary>
        public static bool FirstHit(Vector3 from, Vector3 to, out RaycastHit first)
        {
            first = default;
            var d = to - from;
            float len = d.magnitude;
            if (len < 0.001f) return false;
            int n = Physics.RaycastNonAlloc(from, d / len, _hits, len + 0.1f, ~0, QueryTriggerInteraction.Ignore);
            float best = float.MaxValue;
            for (int i = 0; i < n; i++)
            {
                var h = _hits[i];
                if (h.distance >= best || h.collider.GetComponentInParent<EnemyAI>()) continue;   // itself / other aliens
                best = h.distance;
                first = h;
            }
            return best < float.MaxValue;
        }

        /// <summary>Something attackable got between it and the target (a turret put down in front): attack that instead.</summary>
        void RetargetIfBlocked()
        {
            var from = AttackOrigin;
            if (!FirstHit(from, _target.Center, out var h)) return;   // 레이저와 같은 선 (물체 중심 쪽)
            var d = h.collider.GetComponentInParent<Destructible>();
            if (d && d != _target && CanAttack(d)) _target = d;
        }

        bool CanAttack(Destructible d) =>
            d.IsTargetable && d.kind != TargetKind.Prop && (role == Role.Boss || d.kind != TargetKind.House);

        /// <summary>
        /// Something was put down at center (footprint = its horizontal radius):
        /// aliens under it die, aliens within push meters of its edge are pushed out.
        /// </summary>
        public static void OnPlaced(Vector3 center, float footprint, float push)
        {
            for (int i = All.Count - 1; i >= 0; i--)   // backwards: a dying one leaves the list
            {
                var e = All[i];
                if (!e || e._health.IsDead || e.Paused) continue;   // held / thrown / being summoned: not on the ground
                var to = e.transform.position - center; to.y = 0f;
                float dist = to.magnitude;
                if (dist < footprint) e._health.TakeDamage(e._health.Max, null);
                else if (dist < footprint + push)
                {
                    var dir = dist > 0.001f ? to / dist : Vector3.forward;
                    e.StartCoroutine(e.PushTo(center + dir * (footprint + push)));
                }
            }
        }

        IEnumerator PushTo(Vector3 dest)
        {
            Paused = true;   // the NavMesh lets go while it slides
            var from = transform.position;
            if (GameWorld.TryGroundPoint(dest, out var g)) dest.y = g.y; else dest.y = from.y;
            const float time = 0.2f;
            for (float t = 0f; t < time; t += Time.deltaTime)
            {
                float k = 1f - (1f - t / time) * (1f - t / time);   // ease out
                transform.position = Vector3.Lerp(from, dest, k);
                yield return null;
            }
            transform.position = dest;
            Paused = false;   // back on the NavMesh at the nearest walkable spot
        }


        Destructible PickTarget()
        {
            // something within reach: by priority
            var near = BestInRange();
            if (near) return near;

            // nothing within reach: walk toward the nearest (by the old rules) until something comes in range
            Destructible t = null;
            if (role == Role.Boss) t = Nearest(true);
            // nothing else left to break (trees, fences, turrets all gone): go for the houses,
            // otherwise they would just stand there and the wave could never end
            if (!t) t = Nearest(false);
            if (!t) t = Nearest(true);
            // a turret guarding what it wants to break is taken out first
            var guard = t && t.kind != TargetKind.Turret ? TurretGuarding(t) : null;
            return guard ? guard : t;
        }

        /// <summary>The turret nearest to this alien among those within turretGuardRadius of the target.</summary>
        Destructible TurretGuarding(Destructible target)
        {
            if (turretGuardRadius <= 0f || !target) return null;
            Destructible best = null;
            float bestD = float.MaxValue, r2 = turretGuardRadius * turretGuardRadius;
            var tp = target.transform.position;
            var p = transform.position;
            foreach (var d in Destructible.All)
            {
                if (!d || d == target || d.kind != TargetKind.Turret || !d.IsTargetable) continue;
                var off = d.transform.position - tp; off.y = 0f;
                if (off.sqrMagnitude > r2) continue;
                float dist = (d.transform.position - p).sqrMagnitude;
                if (dist < bestD) { bestD = dist; best = d; }
            }
            return best;
        }

        /// <summary>Nearest house (houses = true) or nearest non-house object (houses = false).</summary>
        Destructible Nearest(bool houses)
        {
            GatherOthers();
            Destructible best = null;
            float bestCost = float.MaxValue;
            var p = transform.position;
            foreach (var d in Destructible.All)
            {
                if (!d || !d.IsTargetable || Skipped(d)) continue;
                if (d.kind == TargetKind.Prop) continue;   // small props are never targeted
                if ((d.kind == TargetKind.House) != houses) continue;
                // nearest, but busy spots count as further away (the aliens spread over the village)
                float cost = Vector3.Distance(d.transform.position, p) + Crowd(d) * crowdPenalty;
                if (cost < bestCost) { bestCost = cost; best = d; }
            }
            return best;
        }

        void SetAttacking(bool on)
        {
            _attacking = on;
            if (!_anim) return;
            if (_hasAttackParam) _anim.SetBool(IsAttackingId, on);
            if (_hasLaserParam) _anim.SetBool(LaserId, on);
        }
    }
}
