using HandsOffMyPlanet.Gameplay;
using UnityEngine;

namespace HandsOffMyPlanet.VR
{
    /// <summary>
    /// 손 충돌: 손바닥(HandBodies)이 이 구조물에 닿으면 밀린 쪽으로 기울었다가 스프링처럼 출렁이며 제자리로 돌아옴.
    /// 세게 칠수록 많이 기울고, 누르고 있는 동안은 기운 채로 버팀. 부서지지는 않음.
    /// 집·나무·텐트·울타리·포탑에 붙임 (콜라이더가 있어야 닿음). 놓기 전(들고 있을 때, 미리보기)에는 반응 안 함.
    /// </summary>
    [DisallowMultipleComponent]
    public class HandCollidable : MonoBehaviour
    {
        [Tooltip("가장 많이 기우는 각도 (도)")]
        [Range(1f, 45f)] public float maxTilt = 12f;
        [Tooltip("손으로 누르고 있는 동안 기울어 있는 각도 (도)")]
        [Range(0f, 30f)] public float pressTilt = 5f;
        [Tooltip("칠 때 손 속도(실제 m/s) 1당 더해지는 기울기 속도 (도/초)")]
        public float hitKick = 60f;
        [Tooltip("제자리로 돌아오는 힘. 클수록 빨리 출렁임")]
        public float stiffness = 90f;
        [Tooltip("출렁임이 잦아드는 정도. 클수록 빨리 멈춤")]
        public float damping = 7f;

        Quaternion _base;
        Vector3 _tilt, _tiltVel;   // rotation vector (axis * degrees), its speed
        Vector3 _pressAxis;
        float _lastTouch = -10f;
        bool _active;
        Health _health;
        Placeable _placeable;

        void Awake()
        {
            _health = GetComponent<Health>();
            _placeable = GetComponent<Placeable>();
            HandBodies.Ensure();   // the palms that touch it
        }

        [Tooltip("(A 추가) 켜면 손에 닿을 때 기울어짐. 끄면 손에 반응 없음 (기울면 길막기 영역이 넓어져 외계인이 집 안에 갇히던 문제)")]
        public bool tiltOnTouch = false;

        bool Reacts => tiltOnTouch && !(_health && _health.IsDead) && !(_placeable && !_placeable.IsPlaced);

        /// <summary>Palm touching it (HandBodies). hitSpeed = real m/s, only on first contact.</summary>
        public void Touch(Vector3 handPos, Vector3 handVel, float realSpeed, bool first)
        {
            if (!Reacts) return;
            var push = transform.position - handPos;
            if (handVel.sqrMagnitude > 1e-6f) push = Vector3.Lerp(push.normalized, handVel.normalized, 0.6f);
            push.y = 0f;
            if (push.sqrMagnitude < 1e-6f) return;
            var axis = Vector3.Cross(Vector3.up, push.normalized);   // tips over away from the hand
            if (!_active) { _base = transform.rotation; _tilt = _tiltVel = Vector3.zero; _active = true; }
            if (first) _tiltVel += axis * (hitKick * Mathf.Max(0.3f, realSpeed));
            _pressAxis = axis;
            _lastTouch = Time.time;
        }

        void Update()
        {
            if (!_active) return;
            if (!Reacts) { Settle(); return; }
            float dt = Mathf.Min(Time.deltaTime, 0.05f);
            var target = Time.time - _lastTouch < 0.1f ? _pressAxis * pressTilt : Vector3.zero;
            _tiltVel += (-(_tilt - target) * stiffness - _tiltVel * damping) * dt;
            _tilt += _tiltVel * dt;
            if (_tilt.magnitude > maxTilt) { _tilt = _tilt.normalized * maxTilt; _tiltVel *= 0.5f; }
            if (target == Vector3.zero && _tilt.magnitude < 0.05f && _tiltVel.magnitude < 0.5f) { Settle(); return; }
            float deg = _tilt.magnitude;
            transform.rotation = deg > 1e-4f ? Quaternion.AngleAxis(deg, _tilt / deg) * _base : _base;
        }

        void Settle()
        {
            transform.rotation = _base;
            _active = false;
        }
    }
}
