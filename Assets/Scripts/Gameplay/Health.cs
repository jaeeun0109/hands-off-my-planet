using System;
using UnityEngine;

namespace HandsOffMyPlanet.Gameplay
{
    /// <summary>Hit points for anything that can be hurt. Flashes red when hit and is destroyed at 0.</summary>
    public class Health : MonoBehaviour
    {
        [Header("체력")]
        [Tooltip("최대 체력. 시작할 때 이 값으로 채워짐")]
        [SerializeField] protected float maxHealth = 100f;
        [Tooltip("체력이 0이 된 뒤 사라지기까지 걸리는 시간 (초)")]
        [SerializeField] float destroyDelay = 0.25f;
        [Tooltip("플레이 중 확인용: 지금 남은 체력 (바꿔도 적용 안 됨)")]
        [SerializeField] float currentHealthView;

        public float Max => maxHealth;
        public float Current
        {
            get => _current;
            private set { _current = value; currentHealthView = value; }
        }
        float _current;
        public bool IsDead => Current <= 0f;

        /// <summary>(health, damage, attacker)</summary>
        public event Action<Health, float, GameObject> Damaged;
        public event Action<Health> Died;
        /// <summary>Any Health anywhere was hurt (health, damage, attacker) - e.g. terraforming marks attacked ground.</summary>
        public static event Action<Health, float, GameObject> AnyDamaged;

        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
        static void ResetStatics() => AnyDamaged = null;

        HitFlash _flash;

        protected virtual void Awake()
        {
            Current = maxHealth;
            _flash = GetComponent<HitFlash>();
            if (!_flash) _flash = gameObject.AddComponent<HitFlash>();
        }

        public void SetMax(float value, bool refill = true)
        {
            maxHealth = Mathf.Max(1f, value);
            if (refill || Current > maxHealth) Current = maxHealth;
        }

        public void TakeDamage(float amount, GameObject attacker = null)
        {
            if (IsDead || amount <= 0f) return;
            Current = Mathf.Max(0f, Current - amount);
            if (_flash) _flash.Flash();
            Damaged?.Invoke(this, amount, attacker);
            AnyDamaged?.Invoke(this, amount, attacker);
            if (Current <= 0f) Die();
        }

        protected virtual void Die()
        {
            Died?.Invoke(this);
            Destroy(gameObject, destroyDelay);
        }
    }
}
