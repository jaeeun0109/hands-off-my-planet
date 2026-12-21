using UnityEngine;
using UnityEngine.AI;
using Unity.AI.Navigation;

namespace HandsOffMyPlanet.Gameplay
{
    /// <summary>
    /// 구조물 하나의 길막기 (NavBlockers가 플레이 중에 붙임, 직접 붙일 필요 없음).
    ///   - NavMesh 굽기에서는 빠짐 (NavMeshModifier: 굽기 제외) → 지형만 구워짐
    ///   - 대신 콜라이더 크기의 NavMeshObstacle로 구멍을 뚫음 → 켜고 끄면 바로 길이 막히고 열림
    /// </summary>
    [DisallowMultipleComponent]
    public class NavBlock : MonoBehaviour
    {
        NavMeshObstacle _obstacle;

        public bool On => _obstacle && _obstacle.enabled;

        void Awake()
        {
            var mod = GetComponent<NavMeshModifier>();
            if (!mod) mod = gameObject.AddComponent<NavMeshModifier>();
            mod.ignoreFromBuild = true;   // children too (applyToChildren)

            var holder = new GameObject("NavBlock");
            holder.transform.SetParent(transform, false);
            _obstacle = holder.AddComponent<NavMeshObstacle>();
            _obstacle.shape = NavMeshObstacleShape.Box;
            _obstacle.carving = true;
            // (A 수정) keep the hole while it moves: a house tilted by the hand dropped its hole and aliens walked inside
            _obstacle.carveOnlyStationary = false;
            _obstacle.enabled = false;
            Fit();
        }

        /// <summary>Box around all solid colliders, in this object's own space (so a turned house keeps a tight box).</summary>
        void Fit()
        {
            bool any = false;
            var b = new Bounds();
            foreach (var c in GetComponentsInChildren<Collider>(true))
            {
                if (c.isTrigger) continue;
                Bounds lb; Transform space = c.transform;
                switch (c)
                {
                    case BoxCollider bc: lb = new Bounds(bc.center, bc.size); break;
                    case SphereCollider sc: lb = new Bounds(sc.center, Vector3.one * sc.radius * 2f); break;
                    case CapsuleCollider cc:
                        var s = Vector3.one * cc.radius * 2f; s[cc.direction] = Mathf.Max(cc.height, cc.radius * 2f);
                        lb = new Bounds(cc.center, s); break;
                    case MeshCollider mc when mc.sharedMesh: lb = mc.sharedMesh.bounds; break;
                    default: lb = c.bounds; space = null; break;   // world box
                }
                for (int i = 0; i < 8; i++)
                {
                    var corner = lb.center + Vector3.Scale(lb.extents, new Vector3((i & 1) == 0 ? -1 : 1, (i & 2) == 0 ? -1 : 1, (i & 4) == 0 ? -1 : 1));
                    var world = space ? space.TransformPoint(corner) : corner;
                    var local = transform.InverseTransformPoint(world);
                    if (!any) { b = new Bounds(local, Vector3.zero); any = true; } else b.Encapsulate(local);
                }
            }
            if (!any) b = new Bounds(Vector3.zero, Vector3.one);
            // reach a little below the pivot so the box always meets the ground it stands on
            float down = Mathf.Max(0.1f, b.size.y * 0.1f);
            b.min = new Vector3(b.min.x, b.min.y - down, b.min.z);
            _obstacle.center = b.center;
            _obstacle.size = b.size;
        }

        public void SetOn(bool on)
        {
            if (_obstacle && _obstacle.enabled != on) _obstacle.enabled = on;
        }
    }
}
