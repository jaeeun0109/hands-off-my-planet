using UnityEngine;

namespace HandsOffMyPlanet.Gameplay
{
    /// <summary>
    /// 구조물 길막기 관리 (씬에 따로 둘 필요 없음, 플레이하면 저절로 생김).
    /// 집·텐트·나무·울타리·포탑마다 NavBlock을 붙이고 켜고 끔:
    ///   - 서 있으면 켬 (외계인이 돌아감), 부서지면 끔 (바로 지나감), 재건되면 다시 켬
    ///   - 설치물은 미리보기·들고 있는 동안 끔, 핀치로 고정하면 켬
    /// 그래서 NavMesh는 지형이 바뀐 칸만 다시 구우면 됨 (땅 파기, 웨이브 마을 교체).
    /// 소품(Prop)은 그대로 NavMesh에 구워 둠.
    /// </summary>
    [DefaultExecutionOrder(-50)]
    public class NavBlockers : MonoBehaviour
    {
        static NavBlockers _instance;
        const float Interval = 0.2f;
        float _next;

        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.AfterSceneLoad)]
        static void Boot() => Ensure();

        public static void Ensure()
        {
            if (_instance) return;
            _instance = new GameObject("NavBlockers").AddComponent<NavBlockers>();
        }

        void Update()
        {
            if (Time.time < _next) return;
            _next = Time.time + Interval;
            foreach (var d in Destructible.All) Sync(d);
        }

        /// <summary>Right now, for every structure in the scene (call before collecting NavMesh sources).</summary>
        public static void SyncNow()
        {
            Ensure();
            foreach (var d in FindObjectsByType<Destructible>(FindObjectsSortMode.None)) Sync(d);
        }

        static void Sync(Destructible d)
        {
            if (!d || d.kind == TargetKind.Prop) return;
            if (!d.TryGetComponent(out NavBlock block)) block = d.gameObject.AddComponent<NavBlock>();
            block.SetOn(d.IsTargetable);
        }
    }
}
