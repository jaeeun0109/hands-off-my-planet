// AI 작성 (Claude) — 공사용 UFO의 경광등 불빛, 띠 불빛, 수리 빛기둥. UFO_Construction 프리팹 루트에 붙는다.
//   경광등 불빛: 모자 위 경광등(Beacon_Build)에서 양옆으로 뻗는 주황 날개 두 장. 경광등에 붙어서 모자와 같이 움직이고 돈다.
//   띠: 몸통 테두리의 노랑·검정 줄무늬 띠(Band_Build)가 모양 그대로 돈다. 노란 줄무늬(10개)마다 약한 빛이
//       바깥으로 짧게 나와 끝으로 갈수록 넓고 흐려지고, 띠에 붙어 있어서 같이 돈다.
//   수리 빛기둥: RepairUfos가 SetBeam으로 켜고 끈다. 켜지면 바닥(판 구덩이 바닥)까지 늘어나고, 끄면 줄어든다.
//   팔 애니메이션: Visual에 Animator를 붙이고 UFO_Construction.controller(4초 반복)를 넣는다.
using System.Collections.Generic;
using UnityEngine;
using UnityEngine.Rendering;

public class ConstructionUfo : MonoBehaviour
{
    [Header("팔 애니메이션")]
    [Tooltip("모델 오브젝트 경로 (루트 기준). 여기에 Animator를 붙이고 아래 컨트롤러를 넣는다")]
    public string visualPath = "Flight/Visual";
    [Tooltip("팔 애니메이션 컨트롤러 (UFO_Construction.controller, 4초 반복)")]
    public RuntimeAnimatorController armAnimation;
    [Tooltip("일하는 동안 팔 쪽으로 기울이는 각도 (팔을 쓰는 느낌)")]
    public float workTilt = 15f;
    [Tooltip("기울이고 펴는 데 걸리는 시간 (초)")]
    public float tiltTime = 0.5f;
    [Tooltip("기울일 오브젝트 경로 (루트 기준)")]
    public string flightPath = "Flight";

    [Tooltip("경광등 불빛의 초당 회전 각도")]
    public float spinSpeed = 540f;

    [Header("경광등 불빛")]
    [Tooltip("모델 안 경광등 오브젝트 이름")]
    public string beaconName = "Beacon_Build";
    [Tooltip("경광등 불빛 재질 (Additive)")]
    public Material beaconMaterial;
    [Tooltip("경광등에서 뻗는 길이 (월드 m)")]
    public float beaconLength = 0.8f;
    [Tooltip("날개 벌어진 각도")]
    public float beaconAngle = 22f;

    [Header("띠 불빛 (노란 줄무늬마다)")]
    [Tooltip("줄무늬 띠 오브젝트 이름 (몸통 테두리, Blender에서 따로 떼어 낸 것)")]
    public string bandName = "Band_Build";
    [Tooltip("띠의 초당 회전 각도")]
    public float bandSpinSpeed = 90f;
    [Tooltip("띠 불빛 재질 (Additive, 노란 줄무늬 색)")]
    public Material bandMaterial;
    [Tooltip("노란 줄무늬 개수, 첫 줄무늬 가운데 각도, 줄무늬 간격, 줄무늬 폭 (Blender 각도)")]
    public int stripeCount = 10;
    public float firstStripe = 9f, stripeSpacing = 36f, stripeWidth = 18f;
    [Tooltip("각도 기준으로 쓰는 두 팔과 그 Blender 각도 (Unity 축 방향을 여기서 맞춘다)")]
    public string rightArm = "RobotArm_R", leftArm = "RobotArm_L";
    public float rightArmAngle = -60f, leftArmAngle = -120f;
    [Tooltip("줄무늬에서 바깥으로 뻗는 길이 (월드 m)")]
    public float bandLength = 0.4f;
    [Tooltip("끝으로 갈수록 양옆으로 더 벌어지는 각도")]
    public float bandSpread = 5f;

    [Header("수리 빛기둥")]
    [Tooltip("빛기둥 오브젝트 경로 (루트 기준)")]
    public string beamPath = "Flight/Beam";
    [Tooltip("켜지고 꺼지는 시간 (초)")]
    public float beamFade = 0.4f;

    Transform _beaconGlow, _beam, _band;
    Quaternion _beaconBase, _bandBase;
    Vector3 _bandAxis = Vector3.up;
    Animator _anim;
    Transform _flight;
    Quaternion _flightBase = Quaternion.identity;
    Vector3 _tiltAxis = Vector3.zero;
    bool _working;
    float _tiltK;
    float _angle, _bandAngle;
    Renderer _beamRenderer;
    bool _beamOn;
    float _beamGround, _beamK;

    /// <summary>도착해서 일하는 중인지. 일하는 동안만 팔 애니메이션이 돌고 팔 쪽으로 기운다. RepairUfos가 부른다.</summary>
    public void SetWorking(bool on) => _working = on;

    /// <summary>수리 빛기둥을 켜고 끈다. groundY = 빛기둥이 닿을 바닥 높이 (월드).</summary>
    public void SetBeam(bool on, float groundY)
    {
        _beamOn = on;
        if (on) _beamGround = groundY;
    }

    void Awake()
    {
        var visual = transform.Find(visualPath);
        if (visual && armAnimation)
        {
            var anim = visual.GetComponent<Animator>();
            if (!anim) anim = visual.gameObject.AddComponent<Animator>();   // FBX가 Animator를 안 만들었을 때
            anim.applyRootMotion = false;
            anim.runtimeAnimatorController = armAnimation;
            anim.speed = 0f;   // 도착해서 일을 시작할 때까지 멈춰 있다
            _anim = anim;
        }

        // 팔 쪽으로 기울일 축: 두 팔 가운데 방향(수평)이 아래로 내려가게 도는 축
        _flight = transform.Find(flightPath);
        var ra = FindDeep(transform, rightArm);
        var la = FindDeep(transform, leftArm);
        if (_flight && ra && la)
        {
            var dir = Vector3.ProjectOnPlane((ra.position + la.position) * 0.5f - transform.position, transform.up);
            if (dir.sqrMagnitude > 1e-6f) _tiltAxis = _flight.parent.InverseTransformDirection(Vector3.Cross(transform.up, dir.normalized));
            _flightBase = _flight.localRotation;
        }

        var beacon = FindDeep(transform, beaconName);
        if (beacon && beaconMaterial) BuildBeacon(beacon);

        var band = FindDeep(transform, bandName);
        var bandRenderer = band ? band.GetComponent<Renderer>() : null;
        if (band && bandRenderer) BuildBand(band, bandRenderer.bounds);

        _beam = transform.Find(beamPath);
        if (_beam) _beamRenderer = _beam.GetComponentInChildren<Renderer>();
        if (_beamRenderer) _beamRenderer.enabled = false;
    }

    // 경광등 축 = 경광등의 로컬 축 중 위를 가장 많이 향한 것. 날개는 그 축에 수직인 면에서 서로 반대로 뻗는다.
    void BuildBeacon(Transform beacon)
    {
        Vector3 best = Vector3.up;
        float bd = -1f;
        foreach (var a in new[] { Vector3.right, Vector3.up, Vector3.forward })
        {
            float d = Vector3.Dot(beacon.TransformDirection(a), Vector3.up);
            if (Mathf.Abs(d) > bd) { bd = Mathf.Abs(d); best = a * Mathf.Sign(d); }
        }
        _beaconGlow = MakeGlow("BeaconGlow", beacon, beaconMaterial);
        _beaconGlow.localRotation = _beaconBase = Quaternion.FromToRotation(Vector3.up, best);
        float s = Mathf.Max(0.0001f, _beaconGlow.lossyScale.x);
        _beaconGlow.GetComponent<MeshFilter>().sharedMesh = GlowMesh(new[] { 0f, 180f }, 0f, beaconLength / s, 0f, beaconAngle, true);
    }

    // 띠의 세로축을 찾아 두고(돌릴 축), 띠 가운데에 붙인 기준점에서 노란 줄무늬마다 바깥으로 짧은 빛을 만든다.
    void BuildBand(Transform band, Bounds bounds)
    {
        Vector3 best = Vector3.up;
        float bd = -1f;
        foreach (var a in new[] { Vector3.right, Vector3.up, Vector3.forward })
        {
            float d = Vector3.Dot(band.TransformDirection(a), transform.up);
            if (Mathf.Abs(d) > bd) { bd = Mathf.Abs(d); best = a * Mathf.Sign(d); }
        }
        _band = band;
        _bandBase = band.localRotation;
        _bandAxis = best;
        if (!bandMaterial) return;
        var glow = MakeGlow("BandGlow", band, bandMaterial);
        glow.localRotation = Quaternion.FromToRotation(Vector3.up, best);
        glow.position = bounds.center;

        // Blender 각도 → 이 기준점의 각도: 두 팔의 실제 위치로 방향(부호)과 기준(더하는 값)을 맞춘다
        float sign = 1f, offset = 0f;
        var r = FindDeep(transform, rightArm);
        var l = FindDeep(transform, leftArm);
        if (r && l)
        {
            float ar = Azimuth(glow.InverseTransformPoint(r.position));
            float al = Azimuth(glow.InverseTransformPoint(l.position));
            sign = Mathf.Sign(Mathf.DeltaAngle(ar, al)) * Mathf.Sign(leftArmAngle - rightArmAngle);
            offset = ar - sign * rightArmAngle;
        }
        var centers = new float[Mathf.Max(0, stripeCount)];
        for (int k = 0; k < centers.Length; k++) centers[k] = sign * (firstStripe + k * stripeSpacing) + offset;

        float s = Mathf.Max(0.0001f, glow.lossyScale.x);
        float r0 = Mathf.Max(bounds.extents.x, bounds.extents.z);   // 띠 바깥 가장자리
        glow.GetComponent<MeshFilter>().sharedMesh = GlowMesh(centers, r0 / s, (r0 + bandLength) / s,
            stripeWidth, stripeWidth + 2f * bandSpread, true);
    }

    static float Azimuth(Vector3 local) => Mathf.Atan2(local.x, local.z) * Mathf.Rad2Deg;

    static Transform MakeGlow(string name, Transform parent, Material mat)
    {
        var go = new GameObject(name);
        go.transform.SetParent(parent, false);
        go.AddComponent<MeshFilter>();
        var mr = go.AddComponent<MeshRenderer>();
        mr.sharedMaterial = mat;
        mr.shadowCastingMode = ShadowCastingMode.Off;
        mr.receiveShadows = false;
        return go.transform;
    }

    // centers 각도마다 한 줄기 (수평 부채꼴). 안쪽(r0) → 바깥(r1)으로 흐려진다. 안쪽 폭 a0, 바깥 폭 a1 (각도).
    // 가로세로를 잘게 나눠 밝기를 정점마다 계산한다 (삼각형 경계가 줄무늬처럼 보이지 않게).
    // softSides면 양옆도 0으로 흐려진다 (가운데가 가장 밝다).
    static Mesh GlowMesh(float[] centers, float r0, float r1, float a0, float a1, bool softSides)
    {
        const int across = 12, rows = 6;
        var v = new List<Vector3>();
        var c = new List<Color>();
        var tri = new List<int>();
        foreach (float mid in centers)
        {
            int b = v.Count;
            for (int j = 0; j <= rows; j++)
            {
                float u = (float)j / rows;                 // 0 = 안쪽, 1 = 바깥 끝
                float r = Mathf.Lerp(r0, r1, u);
                float w = Mathf.Lerp(a0, a1, u);
                float fade = (1f - u) * (1f - u);          // 바깥으로 갈수록 부드럽게 0
                for (int i = 0; i <= across; i++)
                {
                    float t = (float)i / across - 0.5f;
                    float side = softSides ? Mathf.Cos(Mathf.PI * t) : 1f;
                    v.Add(Dir(mid + w * t) * r);
                    c.Add(new Color(1f, 1f, 1f, fade * side * side));
                }
            }
            for (int j = 0; j < rows; j++)
                for (int i = 0; i < across; i++)
                {
                    int k = b + j * (across + 1) + i, n = k + across + 1;
                    tri.Add(k); tri.Add(n); tri.Add(n + 1);
                    tri.Add(k); tri.Add(n + 1); tri.Add(k + 1);
                }
        }
        var m = new Mesh { name = "Glow" };
        m.SetVertices(v);
        m.SetColors(c);
        m.SetTriangles(tri, 0);
        m.RecalculateBounds();
        return m;
    }

    static Vector3 Dir(float deg)
    {
        float a = deg * Mathf.Deg2Rad;
        return new Vector3(Mathf.Sin(a), 0f, Mathf.Cos(a));
    }

    void LateUpdate()   // 팔 애니메이션(Animator)과 흔들림이 끝난 뒤
    {
        if (_anim) _anim.speed = _working ? 1f : 0f;
        _tiltK = Mathf.MoveTowards(_tiltK, _working ? 1f : 0f, Time.deltaTime / Mathf.Max(tiltTime, 0.001f));
        if (_flight && _tiltAxis != Vector3.zero)
            _flight.localRotation = Quaternion.AngleAxis(workTilt * Mathf.SmoothStep(0f, 1f, _tiltK), _tiltAxis) * _flightBase;

        _angle = (_angle + spinSpeed * Time.deltaTime) % 360f;
        var spin = Quaternion.AngleAxis(_angle, Vector3.up);
        if (_beaconGlow) _beaconGlow.localRotation = _beaconBase * spin;
        if (_band)
        {
            _bandAngle = (_bandAngle + bandSpinSpeed * Time.deltaTime) % 360f;
            _band.localRotation = _bandBase * Quaternion.AngleAxis(_bandAngle, _bandAxis);   // 불빛도 띠의 자식이라 같이 돈다
        }

        if (!_beam) return;
        _beamK = Mathf.MoveTowards(_beamK, _beamOn ? 1f : 0f, Time.deltaTime / Mathf.Max(beamFade, 0.001f));
        if (_beamRenderer) _beamRenderer.enabled = _beamK > 0f;
        if (_beamK <= 0f) return;
        // 빛기둥 모델은 높이 1, 위가 기준점: 바닥까지 거리만큼 세로로 늘린다
        float len = Mathf.Max(0f, _beam.position.y - _beamGround) * _beamK;
        float parentY = _beam.parent ? Mathf.Max(0.0001f, _beam.parent.lossyScale.y) : 1f;
        var sc = _beam.localScale;
        sc.y = len / parentY;
        _beam.localScale = sc;
    }

    static Transform FindDeep(Transform t, string name)
    {
        if (t.name == name) return t;
        for (int i = 0; i < t.childCount; i++)
        {
            var f = FindDeep(t.GetChild(i), name);
            if (f) return f;
        }
        return null;
    }
}
