using UnityEngine;

namespace HandsOffMyPlanet.Gameplay
{
    /// <summary>
    /// Alien sounds (AI 작성). Sits on the Animator's object (Visual).
    ///   Footstep / AttackHit : called by animation events in the FBX clips (Walk / Attack).
    ///   Laser                : loops while the Animator's "Laser" bool is on (boss).
    /// All sounds are 3D (heard from the alien's position).
    /// </summary>
    [RequireComponent(typeof(Animator))]
    public class AlienSound : MonoBehaviour
    {
        [Header("발소리 (Walk 클립 이벤트, 랜덤 하나씩, 같은 소리 연속 없음)")]
        public AudioClip[] footsteps;
        [Range(0f, 1f)] public float footstepVolume = 0.5f;

        [Header("공격 (Attack 클립 이벤트)")]
        public AudioClip attack;
        [Range(0f, 1f)] public float attackVolume = 0.8f;

        [Header("말소리 (손에 잡혀 있는 동안 반복)")]
        public AudioClip talk;
        [Range(0f, 1f)] public float talkVolume = 0.2f;

        [Header("레이저 (Laser 켜진 동안 반복)")]
        public AudioClip laser;
        [Range(0f, 1f)] public float laserVolume = 0.6f;

        [Header("들리는 거리 (m)")]
        public float minDistance = 20f;
        public float maxDistance = 300f;

        static readonly int LaserId = Animator.StringToHash("Laser");

        Animator _anim;
        EnemyAI _ai;
        HandsOffMyPlanet.VR.EnemyGrab _grab;
        AudioSource _talkSource;
        AudioSource _oneShot, _loop;
        bool _hasLaser;
        Vector3 _lastStepPos;
        int _lastStep = -1;

        void Awake()
        {
            _anim = GetComponent<Animator>();
            _ai = GetComponentInParent<EnemyAI>();
            _grab = GetComponentInParent<HandsOffMyPlanet.VR.EnemyGrab>();
            foreach (var p in _anim.parameters)
                if (p.nameHash == LaserId) _hasLaser = true;

            _oneShot = MakeSource(false);
            if (talk) { _talkSource = MakeSource(true); _talkSource.clip = talk; _talkSource.volume = talkVolume; }
            if (_hasLaser && laser) { _loop = MakeSource(true); _loop.clip = laser; _loop.volume = laserVolume; }
            _lastStepPos = transform.position;
        }

        AudioSource MakeSource(bool loop)
        {
            var s = gameObject.AddComponent<AudioSource>();
            s.playOnAwake = false;
            s.loop = loop;
            s.spatialBlend = 1f;
            s.rolloffMode = AudioRolloffMode.Linear;
            s.minDistance = minDistance;
            s.maxDistance = maxDistance;
            return s;
        }

        void Update()
        {
            if (_talkSource)
            {
                bool held = _grab && _grab.IsHeld;
                if (held && !_talkSource.isPlaying) { _talkSource.time = Random.Range(0f, talk.length); _talkSource.Play(); }
                else if (!held && _talkSource.isPlaying) _talkSource.Stop();
            }
            if (!_loop) return;
            bool on = _anim.GetBool(LaserId) && !(_ai && _ai.Paused);
            if (on && !_loop.isPlaying) { _loop.time = Random.Range(0f, laser.length); _loop.Play(); }
            else if (!on && _loop.isPlaying) _loop.Stop();
        }

        // ---- animation events ----

        /// <summary>Walk clip: each foot landing. Silent unless the body actually moved (standing still / held / summoned).</summary>
        public void Footstep()
        {
            var p = transform.position;
            bool moved = (p - _lastStepPos).sqrMagnitude > 0.0025f;   // 5 cm since the last step
            _lastStepPos = p;
            int n = footsteps != null ? footsteps.Length : 0;
            if (!moved || n == 0 || (_ai && _ai.Paused)) return;
            int i = Random.Range(0, n);
            if (n > 1 && i == _lastStep) i = (i + 1 + Random.Range(0, n - 1)) % n;   // never the same one twice in a row
            _lastStep = i;
            if (footsteps[i]) _oneShot.PlayOneShot(footsteps[i], footstepVolume);
        }

        /// <summary>Attack clip: the moment the arms hit.</summary>
        public void AttackHit()
        {
            if (!attack || (_ai && _ai.Paused)) return;
            _oneShot.PlayOneShot(attack, attackVolume);
        }
    }
}
