using UnityEngine;
using UnityEngine.Rendering;

namespace HandsOffMyPlanet.Gameplay
{
    /// <summary>
    /// Boss laser beam (AI 작성). Sits on the boss root next to EnemyAI.
    /// While the Animator's "Laser" bool is on, draws a beam from EnemyAI's attack origin (chest core) to the target.
    /// The beam stops at the first thing in its way (EnemyAI.FirstHit, the same check EnemyAI uses to switch targets).
    /// </summary>
    [RequireComponent(typeof(EnemyAI))]
    public class BossLaser : MonoBehaviour
    {
        public Material material;
        [Tooltip("빔 굵기 (m)")]
        public float width = 0.5f;
        [Tooltip("굵기 떨림 (0~1)")]
        [Range(0f, 1f)] public float flicker = 0.3f;
        [Tooltip("켜지고 꺼지는 시간 (초)")]
        public float fade = 0.1f;
        [Tooltip("몸 정면에서 이 각도 안일 때만 쏜다")]
        public float maxAngle = 30f;

        static readonly int LaserId = Animator.StringToHash("Laser");

        EnemyAI _ai;
        Animator _anim;
        LineRenderer _line;
        Vector3 _end;
        float _k;   // 0 = off, 1 = full

        void Awake()
        {
            _ai = GetComponent<EnemyAI>();
            _anim = GetComponentInChildren<Animator>();

            var go = new GameObject("LaserBeam");
            go.transform.SetParent(transform, false);
            _line = go.AddComponent<LineRenderer>();
            _line.useWorldSpace = true;
            _line.positionCount = 2;
            _line.sharedMaterial = material;
            _line.numCapVertices = 4;
            _line.shadowCastingMode = ShadowCastingMode.Off;
            _line.receiveShadows = false;
            _line.enabled = false;
        }

        void LateUpdate()   // after EnemyAI turned the body this frame
        {
            var from = _ai.AttackOrigin;
            bool on = _anim && _anim.GetBool(LaserId) && !_ai.Paused && !_ai.Health.IsDead && _ai.Target;
            if (on)
            {
                var aim = _ai.Target.Center;   // 물체 중심을 겨누고, 가는 길에 처음 닿는 표면에서 멈춘다
                var flat = aim - from; flat.y = 0f;
                if (flat.sqrMagnitude < 0.0001f || Vector3.Angle(transform.forward, flat) > maxAngle) on = false;
                else _end = EnemyAI.FirstHit(from, aim, out var h) ? h.point : aim;
            }

            _k = Mathf.MoveTowards(_k, on ? 1f : 0f, Time.deltaTime / Mathf.Max(fade, 0.001f));
            _line.enabled = _k > 0f;
            if (!_line.enabled) return;

            _line.SetPosition(0, from);
            _line.SetPosition(1, _end);
            float n = Mathf.PerlinNoise(Time.time * 25f, GetInstanceID() * 0.01f) * 2f - 1f;
            _line.widthMultiplier = width * _k * (1f + flicker * n);
        }
    }
}
