// AI 작성 (Claude) — UFO 이동 모션: 덜컹거림 + 연기 퐁퐁
// 루트(이 스크립트)는 움직이지 않는다. 이동은 다른 코드가 루트를 옮기고,
// 이 스크립트는 자식 Visual만 흔들고 연기를 뿜는다.
using UnityEngine;

public class UfoMotion : MonoBehaviour
{
    [Header("연결")]
    [Tooltip("흔들 모델 (프리팹 자식 Visual)")]
    public Transform visual;
    [Tooltip("연기 Particle System (프리팹 자식 Smoke)")]
    public ParticleSystem smoke;
    [Tooltip("연기 모양 (Assets/Art/UFO/SmokePuff.fbx 안의 메시). 비우면 Smoke 설정 그대로")]
    public Mesh puffMesh;
    [Tooltip("연기 재질 (URP Particles/Simple Lit, Transparent). 비우면 Smoke 설정 그대로")]
    public Material puffMaterial;

    [Header("켜기")]
    public bool active = true;

    [Header("기본 흔들림 (계속)")]
    [Tooltip("위아래 둥실 높이 (m, UFO 로컬)")]
    public float bobHeight = 0.15f;
    [Tooltip("둥실 속도 (초당 회)")]
    public float bobSpeed = 0.8f;
    [Tooltip("자잘한 기울어짐 (도)")]
    public float wobbleAngle = 2f;
    public float wobbleSpeed = 1.5f;

    [Header("덜컹 (가끔)")]
    [Tooltip("덜컹 사이 간격 (초, 최소~최대 랜덤)")]
    public Vector2 joltInterval = new Vector2(0.4f, 1.4f);
    [Tooltip("덜컹 세기: 아래로 툭 떨어지는 속도 (m/s)")]
    public float joltDrop = 2.5f;
    [Tooltip("덜컹 세기: 기울어지는 각속도 (도/s)")]
    public float joltTilt = 60f;
    [Tooltip("제자리로 돌아오는 힘 (클수록 빨리, 짧게 덜컹)")]
    public float springStiffness = 120f;
    [Tooltip("출렁임 줄어드는 정도 (작을수록 오래 출렁)")]
    public float springDamping = 9f;

    [Header("연기")]
    [Tooltip("덜컹할 때 연기 낼 확률 (0~1)")]
    [Range(0f, 1f)] public float puffChance = 0.6f;
    [Tooltip("한 번에 나오는 연기 개수 (최소~최대)")]
    public Vector2Int puffCount = new Vector2Int(1, 3);
    [Tooltip("연기 처음 크기 (m, UFO 로컬)")]
    public Vector2 puffSize = new Vector2(0.9f, 1.5f);
    [Tooltip("사라질 때 처음 크기의 몇 배")]
    public float puffGrow = 2.6f;
    [Tooltip("연기 남아 있는 시간 (초)")]
    public Vector2 puffLife = new Vector2(1.6f, 2.4f);
    [Tooltip("UFO에서 멀어지는 속도 (m/s)")]
    public Vector2 puffSpeed = new Vector2(0.6f, 1.4f);
    [Tooltip("연기가 나오는 둘레 반지름 (m, UFO 로컬). 기본 UFO 몸체 가장자리 ≈ 8")]
    public float puffRadius = 6f;
    [Tooltip("연기가 나오는 높이 (m, UFO 로컬). 밑면 ≈ -1.6")]
    public float puffHeight = -1.2f;
    public Color puffColor = new Color(0.85f, 0.85f, 0.85f, 0.9f);

    [Header("소리")]
    [Tooltip("날아다니는 동안 반복할 소리 (ufo_move_cut). 비우면 소리 없음")]
    public AudioClip moveSound;
    [Range(0f, 1f)] public float moveVolume = 0.7f;
    [Tooltip("이 거리(m)까지는 최대 크기, 그 뒤로 maxDistance까지 줄어든다. 플레이어 눈은 맵에서 수십 m 떨어져 있다")]
    public float minDistance = 50f;
    public float maxDistance = 400f;

    AudioSource _audio;
    Vector3 _basePos;
    Quaternion _baseRot;
    float _seed;
    float _nextJolt;
    // 덜컹 스프링 상태: 높이 오프셋, 기울기(x, z)
    float _dropPos, _dropVel;
    Vector2 _tiltPos, _tiltVel;

    void Awake()
    {
        if (visual != null)
        {
            _basePos = visual.localPosition;
            _baseRot = visual.localRotation;
        }
        _seed = Random.value * 100f;            // UFO마다 다르게 흔들리도록
        _nextJolt = Time.time + Random.Range(joltInterval.x, joltInterval.y);
        SetupSmoke();
        SetupSound();
    }

    void SetupSound()
    {
        if (moveSound == null) return;
        // 루트는 소환 자리 땅에 가만히 있으니, 실제로 날아다니는 모델 쪽에 붙인다
        _audio = (visual != null ? visual.gameObject : gameObject).AddComponent<AudioSource>();
        _audio.clip = moveSound;
        _audio.loop = true;
        _audio.playOnAwake = false;
        _audio.volume = moveVolume;
        _audio.spatialBlend = 1f;                          // UFO 쪽에서 들리게 (좌우 위치감)
        _audio.rolloffMode = AudioRolloffMode.Linear;
        _audio.minDistance = minDistance;
        _audio.maxDistance = maxDistance;
        _audio.time = Random.Range(0f, moveSound.length);  // 여러 대가 같은 박자로 겹치지 않게
        if (active) _audio.Play();
    }

    // 파티클 설정을 코드에서 한 번에 맞춘다 (Inspector에서 모듈을 하나씩 켤 필요 없음)
    void SetupSmoke()
    {
        if (smoke == null) return;
        var main = smoke.main;
        main.playOnAwake = false;
        main.loop = true;
        main.simulationSpace = ParticleSystemSimulationSpace.World;  // 연기는 그 자리에 남고 UFO만 떠난다
        main.scalingMode = ParticleSystemScalingMode.Hierarchy;      // UFO 크기에 맞춰 연기도 커지고 작아진다
        main.startLifetime = new ParticleSystem.MinMaxCurve(puffLife.x, puffLife.y);
        main.startSize = new ParticleSystem.MinMaxCurve(puffSize.x, puffSize.y);
        main.startSpeed = new ParticleSystem.MinMaxCurve(puffSpeed.x, puffSpeed.y);
        main.startRotation3D = true;
        main.startRotationX = new ParticleSystem.MinMaxCurve(0f, Mathf.PI * 2f);
        main.startRotationY = new ParticleSystem.MinMaxCurve(0f, Mathf.PI * 2f);
        main.startRotationZ = new ParticleSystem.MinMaxCurve(0f, Mathf.PI * 2f);
        main.startColor = puffColor;
        main.gravityModifier = -0.03f;          // 아주 살짝 떠오르기
        main.maxParticles = 64;

        var emission = smoke.emission;
        emission.rateOverTime = 0f;             // 자동으로 뿜지 않음. 덜컹할 때 Emit으로만

        var shape = smoke.shape;
        shape.enabled = true;
        shape.shapeType = ParticleSystemShapeType.Circle;
        shape.radius = puffRadius;
        shape.radiusThickness = 0f;             // 둘레에서만 나옴
        shape.position = new Vector3(0f, puffHeight, 0f);
        shape.rotation = new Vector3(90f, 0f, 0f); // 원을 바닥과 나란히 눕힘
        shape.randomDirectionAmount = 0.3f;

        var size = smoke.sizeOverLifetime;
        size.enabled = true;
        var curve = new AnimationCurve(
            new Keyframe(0f, 0.35f),
            new Keyframe(0.12f, 1f),            // 퐁! 하고 빨리 부풀고
            new Keyframe(1f, puffGrow));        // 천천히 더 커진다
        size.size = new ParticleSystem.MinMaxCurve(1f, curve);

        var color = smoke.colorOverLifetime;
        color.enabled = true;
        var g = new Gradient();
        g.SetKeys(
            new[] { new GradientColorKey(Color.white, 0f), new GradientColorKey(new Color(0.8f, 0.8f, 0.8f), 1f) },
            new[] { new GradientAlphaKey(1f, 0f), new GradientAlphaKey(0.7f, 0.35f), new GradientAlphaKey(0f, 1f) });
        color.color = g;                        // 점점 흐려진다

        var rot = smoke.rotationOverLifetime;
        rot.enabled = true;
        rot.z = new ParticleSystem.MinMaxCurve(-0.6f, 0.6f);

        var rend = smoke.GetComponent<ParticleSystemRenderer>();
        if (rend != null)
        {
            if (puffMesh != null) { rend.renderMode = ParticleSystemRenderMode.Mesh; rend.mesh = puffMesh; rend.alignment = ParticleSystemRenderSpace.World; }
            if (puffMaterial != null) rend.sharedMaterial = puffMaterial;
        }

        smoke.Stop(true, ParticleSystemStopBehavior.StopEmitting);
        smoke.Play();                           // 시뮬레이션은 돌리되 rate가 0이라 Emit할 때만 나온다
    }

    void LateUpdate()   // 공사용 UFO의 Animator(팔 애니메이션)가 Visual을 쓴 뒤에 흔들림을 얹는다
    {
        if (visual == null) return;
        float t = Time.time;
        float dt = Mathf.Min(Time.deltaTime, 0.05f);   // 프레임이 튀어도 스프링이 폭주하지 않게

        if (_audio != null && _audio.isPlaying != active)
        {
            if (active) _audio.Play(); else _audio.Stop();
        }

        if (active && t >= _nextJolt)
        {
            Jolt();
            _nextJolt = t + Random.Range(joltInterval.x, joltInterval.y);
        }

        // 스프링: 덜컹으로 받은 속도가 출렁이다 제자리로
        _dropVel += (-springStiffness * _dropPos - springDamping * _dropVel) * dt;
        _dropPos += _dropVel * dt;
        _tiltVel += (-springStiffness * _tiltPos - springDamping * _tiltVel) * dt;
        _tiltPos += _tiltVel * dt;

        float k = active ? 1f : 0f;
        float bob = Mathf.Sin((t + _seed) * bobSpeed * Mathf.PI * 2f) * bobHeight * k;
        float wx = (Mathf.PerlinNoise(_seed, t * wobbleSpeed) - 0.5f) * 2f * wobbleAngle * k;
        float wz = (Mathf.PerlinNoise(t * wobbleSpeed, _seed) - 0.5f) * 2f * wobbleAngle * k;

        visual.localPosition = _basePos + new Vector3(0f, bob + _dropPos, 0f);
        visual.localRotation = Quaternion.Euler(wx + _tiltPos.x, 0f, wz + _tiltPos.y) * _baseRot;   // 부모 기준으로 기울인다 (모델 자체 회전이 있어도)
    }

    void Jolt()
    {
        _dropVel -= joltDrop * Random.Range(0.6f, 1f);
        _tiltVel += Random.insideUnitCircle * joltTilt;

        if (smoke != null && Random.value < puffChance)
            smoke.Emit(Random.Range(puffCount.x, puffCount.y + 1));
    }
}
