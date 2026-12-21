using UnityEngine;

namespace HandsOffMyPlanet.Gameplay
{
    /// <summary>
    /// 마을 가운데 표시 (Map/Village/VillageCenter). 웨이브 1~3 초록이 이 점을 기준으로 건물을 감싸며 그려지고,
    /// 마을을 모을 때(마을 모으기 &lt; 1)도 이 점으로 모임. 게임 화면에는 안 보이고 씬 뷰에만 작은 표시가 나옴.
    /// </summary>
    public class VillageCenter : MonoBehaviour
    {
        /// <summary>The village's centre: its marker, else the middle of its houses, else the village object.</summary>
        public static Vector3 Of(Transform village)
        {
            if (!village) return GameWorld.HasMap ? GameWorld.MapCenter : Vector3.zero;
            var m = village.GetComponentInChildren<VillageCenter>(true);
            if (m) return m.transform.position;
            var sum = Vector3.zero;
            int n = 0;
            foreach (var d in village.GetComponentsInChildren<Destructible>())
                if (d.kind == TargetKind.House) { sum += d.transform.position; n++; }
            return n > 0 ? sum / n : village.position;
        }

        void OnDrawGizmos()
        {
            var p = transform.position;
            Gizmos.color = new Color(1f, 0.85f, 0.1f);
            Gizmos.DrawSphere(p + Vector3.up * 0.3f, 0.6f);
            Gizmos.DrawLine(p + Vector3.left * 2f, p + Vector3.right * 2f);
            Gizmos.DrawLine(p + Vector3.back * 2f, p + Vector3.forward * 2f);
            Gizmos.DrawLine(p, p + Vector3.up * 3f);
        }
    }
}
