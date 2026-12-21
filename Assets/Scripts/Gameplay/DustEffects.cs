using UnityEngine;

namespace HandsOffMyPlanet.Gameplay
{
    /// <summary>
    /// 흙먼지 (AI 작성). 땅 파기(TerrainDigger)와 물건 설치(Placeable)가 같이 쓴다. 씬에 하나 (GameSystems).
    /// 파티클 시스템 하나를 월드 기준으로 두고, Spawn(위치, 크기)로 그 자리에 먼지 덩어리 몇 개를 뿜는다.
    /// 덩어리는 옆으로 퍼지며 조금 떠오르고, 커지면서 흐려진다.
    /// </summary>
    public class DustEffects : MonoBehaviour
    {
        public static DustEffects Instance { get; private set; }

        [Tooltip("먼지 덩어리 모양 (SmokePuff)")]
        public Mesh puffMesh;
        [Tooltip("먼지 재질 (흙색, 반투명)")]
        public Material dustMaterial;
        [Tooltip("한 번에 나오는 덩어리 수 (최소, 최대)")]
        public Vector2Int puffCount = new Vector2Int(5, 8);
        [Tooltip("덩어리가 사라지기까지 시간 (초, 최소~최대)")]
        public Vector2 lifetime = new Vector2(0.8f, 1.4f);

        ParticleSystem _ps;

        void Awake()
        {
            Instance = this;
            var go = new GameObject("Dust");
            go.transform.SetParent(transform, false);
            _ps = go.AddComponent<ParticleSystem>();
            _ps.Stop(true, ParticleSystemStopBehavior.StopEmittingAndClear);

            var main = _ps.main;
            main.loop = false;
            main.playOnAwake = false;
            main.simulationSpace = ParticleSystemSimulationSpace.World;
            main.scalingMode = ParticleSystemScalingMode.Hierarchy;
            main.startLifetime = new ParticleSystem.MinMaxCurve(lifetime.x, lifetime.y);
            main.startSpeed = 0f;
            main.gravityModifier = -0.02f;   // 아주 살짝 떠오른다
            main.maxParticles = 300;

            var emission = _ps.emission;
            emission.rateOverTime = 0f;
            var shape = _ps.shape;
            shape.enabled = false;

            var drag = _ps.limitVelocityOverLifetime;   // 퍼지다가 느려진다
            drag.enabled = true;
            drag.drag = 3f;

            var size = _ps.sizeOverLifetime;
            size.enabled = true;
            size.size = new ParticleSystem.MinMaxCurve(1f, new AnimationCurve(new Keyframe(0f, 0.4f), new Keyframe(0.3f, 1f), new Keyframe(1f, 1.8f)));

            var col = _ps.colorOverLifetime;
            col.enabled = true;
            var g = new Gradient();
            g.SetKeys(new[] { new GradientColorKey(Color.white, 0f), new GradientColorKey(Color.white, 1f) },
                      new[] { new GradientAlphaKey(0.9f, 0f), new GradientAlphaKey(0.6f, 0.4f), new GradientAlphaKey(0f, 1f) });
            col.color = g;

            var r = go.GetComponent<ParticleSystemRenderer>();
            r.renderMode = ParticleSystemRenderMode.Mesh;
            r.mesh = puffMesh;
            r.sharedMaterial = dustMaterial;
            r.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
            r.receiveShadows = false;
            _ps.Play();
        }

        void OnDestroy()
        {
            if (Instance == this) Instance = null;
        }

        /// <summary>at(바닥 위치, 월드)에 반지름 radius(월드 m)만 한 흙먼지를 뿜는다. 씬에 DustEffects가 없으면 아무 일도 없다.</summary>
        public static void Spawn(Vector3 at, float radius)
        {
            if (Instance) Instance.Emit(at, radius);
        }

        void Emit(Vector3 at, float radius)
        {
            if (!_ps || radius <= 0f) return;
            int n = Random.Range(puffCount.x, puffCount.y + 1);
            var p = new ParticleSystem.EmitParams();
            for (int i = 0; i < n; i++)
            {
                var flat = Random.insideUnitCircle;
                var dir = new Vector3(flat.x, 0f, flat.y);
                p.position = at + dir * radius * 0.4f + Vector3.up * radius * 0.1f;
                p.velocity = dir.normalized * radius * Random.Range(1.2f, 2.2f) + Vector3.up * radius * Random.Range(0.3f, 0.8f);
                p.startSize = radius * Random.Range(0.35f, 0.6f);
                p.rotation3D = new Vector3(Random.Range(0f, 360f), Random.Range(0f, 360f), Random.Range(0f, 360f));
                p.startLifetime = Random.Range(lifetime.x, lifetime.y);
                _ps.Emit(p, 1);
            }
        }
    }
}
