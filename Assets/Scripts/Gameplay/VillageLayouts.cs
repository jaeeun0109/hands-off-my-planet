using System.Collections.Generic;
using Unity.AI.Navigation;
using UnityEngine;

namespace HandsOffMyPlanet.Gameplay
{
    /// <summary>
    /// 웨이브별 마을 배치 (Map_Wave1~5 도안): 웨이브마다 다른 판이라고 생각하면 됨.
    /// Apply(웨이브)를 부르면
    ///   - 남은 외계인, 설치해 둔 포탑·울타리를 치우고
    ///   - Map/Village를 그 웨이브 도안의 마을(프리팹)로 통째로 바꾸고
    ///   - 적 길찾기(NavMesh)를 새 배치로 다시 굽고, 초록 땅(Terraform)도 새 마을 원으로 다시 그림.
    /// villages[0]이 비어 있으면 웨이브 1은 씬에 있는 마을을 그대로 씀.
    /// </summary>
    public class VillageLayouts : MonoBehaviour
    {
        [Tooltip("웨이브 1~5 마을 (Map_Wave1~5 씬의 Map/Village를 프리팹으로). 비어 있는 칸은 그 전 마을을 그대로 씀")]
        public GameObject[] villages = new GameObject[5];
        [Tooltip("엔딩 마을 (마지막 웨이브를 막은 뒤). 맵 전체가 초록이 되고 이 마을로 바뀜")]
        public GameObject endingVillage;

        /// <summary>엔딩은 웨이브 6번으로 다룸 (초록 계산).</summary>
        public const int EndingWave = 6;
        [Header("주황 구역 (외계인이 나오는 곳), 웨이브 1~5")]
        [Tooltip("주황 구역 개수. 0 = 마을 원만 초록 (밖이 전부 주황, 사방에서 나옴). >0 = 맵 끝까지 초록, 가장자리 이 개수만큼 고르게 주황")]
        public int[] zoneCount = { 0, 0, 0, 2, 3 };
        [Tooltip("주황 구역 폭: 가장자리를 따라 반지름 (m)")]
        public float[] zoneRadius = { 0f, 0f, 0f, 48f, 38f };
        [Tooltip("주황 구역 깊이: 맵 가장자리에서 안쪽으로 (m). 땅 파고 포탑·울타리 놓고 적이 다가올 공간")]
        public float[] zoneDepth = { 0f, 0f, 0f, 34f, 30f };
        [Tooltip("주황 구역 방향 (도, 맵 가운데 기준 첫 구역). -1 = 집이 적은 쪽으로 자동")]
        public float[] zoneAngle = { -1f, -1f, -1f, -1f, -1f };
        [Tooltip("추가 주황 구역 하나 (방향 도, -1 = 없음). 고르게 놓인 구역과 따로, 초록의 한쪽 팔을 떼어낼 때 씀")]
        public float[] extraZoneAngle = { -1f, -1f, -1f, -1f, -1f };
        public float[] extraZoneRadius = { 0f, 0f, 0f, 0f, 0f };
        public float[] extraZoneDepth = { 0f, 0f, 0f, 0f, 0f };
        [Tooltip("켜면 그 웨이브 초록 = 전 웨이브 초록 + 이 웨이브 초록 (초록이 웨이브마다 넓어지기만 함)")]
        public bool[] keepPreviousGreen = { false, false, false, false, false };
        [Tooltip("켜면 게임 시작 때 마을을 자동 정리 (주황 안의 집 옮기기, 나무 빼기). 끄면 프리팹·씬에 놓인 그대로")]
        public bool autoArrange = true;
        [Tooltip("웨이브 1~5 마을을 가운데로 모으는 비율 (1 = 도안 그대로). 건물 크기는 그대로, 사이 간격과 초록 원만 줄어듦")]
        public float[] villageScale = { 0.6f, 0.62f, 0.66f, 0.66f, 0.6f };
        [Tooltip("마을을 모은 뒤 건물끼리 띄울 최소 간격 (m)")]
        public static float houseGap = 2.5f;
        [Tooltip("나무·덤불끼리, 나무와 건물 사이 최소 간격 (m)")]
        public static float smallGap = 1f;
        [Tooltip("도안에 깔린 울타리를 치움 (울타리는 플레이어가 웨이브마다 직접 설치)")]
        public bool removeDesignFences = true;

        void Awake()
        {
            // wave 1 = the village already in the scene: pulled in before anything reads it (Terraform, NavMesh, houses)
            var v = GameObject.Find("Map/Village");
            if (!v) return;
            bool changed = removeDesignFences && StripFences(v.transform);
            if (ScaleFor(1) != 1f) { Gather(v.transform, ScaleFor(1)); changed = true; }
            if (changed) RebuildNavMesh();
        }

        void Start()
        {
            // the ground digger is set up by now: level the ground under the wave-1 village
            var v = GameObject.Find("Map/Village");
            if (v) FlattenUnder(v.transform);
            RebuildNavMesh();   // always: the baked NavMesh still has the village cut in; structures are NavBlock obstacles now
        }

        [Header("구조물 밑 지형 평평하게")]
        [Tooltip("구조물 둘레 이만큼(m)에 걸쳐 평평한 곳과 원래 지형을 부드럽게 이음")]
        public float flattenBlend = 2.5f;
        [Tooltip("나무 밑 평평한 반지름 (m). 집·텐트는 크기대로")]
        public float treeFlatRadius = 1f;

        /// <summary>
        /// The ground under every house / tent / tree of this village is levelled to the height it stands at
        /// (TerrainDigger's height grid: drawn ground, colliders and NavMesh follow). Done each time the village changes;
        /// the previous village's levelling is undone first. True if the ground changed.
        /// </summary>
        bool FlattenUnder(Transform village)
        {
            var digger = HandsOffMyPlanet.Dig.TerrainDigger.Instance;
            if (!digger) return false;
            var pads = new List<(Vector3 at, float radius, int priority)>();
            var things = new List<Destructible>();
            foreach (var d in village.GetComponentsInChildren<Destructible>())
            {
                if (d.kind == TargetKind.Prop) continue;
                float r = treeFlatRadius;
                if (d.kind != TargetKind.Tree)
                {
                    var rs = d.GetComponentsInChildren<Renderer>();
                    if (rs.Length == 0) continue;
                    var b = rs[0].bounds;
                    foreach (var x in rs) b.Encapsulate(x.bounds);
                    // a round pad over a box: out to its corners
                    r = new Vector2(b.extents.x, b.extents.z).magnitude * 0.9f;
                }
                pads.Add((d.transform.position, r, d.kind == TargetKind.House ? 2 : d.kind == TargetKind.Tree ? 0 : 1));
                things.Add(d);
            }
            // (A 수정) the ground each thing was placed on, before levelling: the previous village's levelling undone first
            // (an empty pad list puts the ground back to the start; nothing happens if it already is)
            bool changed = digger.FlattenPads(new List<(Vector3, float, int)>(), flattenBlend);
            var before = new float[things.Count];
            for (int i = 0; i < things.Count; i++)
                before[i] = digger.TryGetSurface(things[i].transform.position, out float y0) ? y0 : float.NaN;

            changed |= digger.FlattenPads(pads, flattenBlend);

            // the ground under it moved (levelled up a slope, or onto a house's pad): it moves the same amount.
            // Its height above / into the ground stays as placed (a stilt house keeps its legs in the ground)
            for (int i = 0; i < things.Count; i++)
            {
                var d = things[i];
                if (!d || float.IsNaN(before[i]) || !digger.TryGetSurface(d.transform.position, out float y)) continue;
                float rise = y - before[i];
                if (Mathf.Abs(rise) > 0.05f)
                    d.transform.position += Vector3.up * rise;
            }
            return changed;
        }

        [Tooltip("마을에서 이름에 이 글자가 들어간 물체는 뺌 (예: 가운데 모닥불)")]
        public string[] removeObjects = { "HearthFire" };

        /// <summary>Takes the design's own fences (and removeObjects) out of a village. True if there were any.</summary>
        bool StripFences(Transform village)
        {
            bool any = false;
            var gone = new List<GameObject>();
            foreach (var d in village.GetComponentsInChildren<Destructible>(true))
                if (d && removeDesignFences && d.kind == TargetKind.Fence) gone.Add(d.gameObject);
            if (removeObjects != null)
                foreach (var t in village.GetComponentsInChildren<Transform>(true))
                    foreach (var n in removeObjects)
                        if (!string.IsNullOrEmpty(n) && t.name.Contains(n) && !gone.Contains(t.gameObject)) gone.Add(t.gameObject);
            foreach (var g in gone)
            {
                if (!g) continue;
                g.SetActive(false);   // gone now for Find / NavMesh, destroyed at end of frame
                Destroy(g);
                any = true;
            }
            return any;
        }

        public float ScaleFor(int wave) => villageScale != null && wave >= 1 && wave <= villageScale.Length && villageScale[wave - 1] > 0f ? villageScale[wave - 1] : 1f;

        /// <summary>
        /// Pulls everything in the village toward its centre by k (houses, trees, grass... keep their size);
        /// the flat green discs shrink by k.
        /// </summary>
        static void Gather(Transform village, float k)
        {
            var c = VillageCenter.Of(village);

            // every thing in the village moves as one piece: the children of its groups
            // (Houses/…, Fences/…, PlazaProps/…, Greenery/Trees/…, Greenery/Bushes/…, Greenery/Grass/…)
            var units = new List<(Transform t, float radius, int weight)>();
            foreach (Transform group in village)
            {
                if (group.name == "Greenery")
                {
                    foreach (Transform sub in group)
                    {
                        if (sub.name == "VillageGrassGround" || sub.name == "VillageGrassEdge")
                        {
                            var s = sub.localScale;
                            var p0 = sub.position;
                            sub.localScale = new Vector3(s.x * k, s.y, s.z * k);
                            sub.position = new Vector3(c.x + (p0.x - c.x) * k, p0.y, c.z + (p0.z - c.z) * k);
                            continue;
                        }
                        bool solid = sub.name == "Trees" || sub.name == "Bushes";
                        foreach (Transform t in sub) units.Add((t, solid ? Footprint(t) : 0f, solid ? 1 : 0));
                    }
                }
                else
                    foreach (Transform t in group)
                        units.Add((t, Footprint(t) * (group.name == "Houses" ? 1.15f : 1f), group.name == "Houses" ? 3 : group.name == "Fences" ? 0 : 2));
            }

            var pos = new Vector3[units.Count];
            for (int i = 0; i < units.Count; i++)
            {
                var p = units[i].t.position;
                pos[i] = new Vector3(c.x + (p.x - c.x) * k, p.y, c.z + (p.z - c.z) * k);
            }

            // pulled closer, things may now overlap: push them apart a little (houses barely move, trees step aside)
            for (int it = 0; it < 120; it++)
            {
                bool moved = false;
                for (int a = 0; a < units.Count; a++)
                {
                    if (units[a].weight == 0) continue;
                    for (int b = a + 1; b < units.Count; b++)
                    {
                        if (units[b].weight == 0) continue;
                        // keep some room between things: a walkway between houses, a step between trees
                        float gap = units[a].weight >= 2 && units[b].weight >= 2 ? houseGap : smallGap;
                        float need = units[a].radius + units[b].radius + gap;
                        var d = pos[b] - pos[a]; d.y = 0f;
                        float m = d.magnitude;
                        if (m >= need) continue;
                        var dir = m > 0.01f ? d / m : new Vector3(Mathf.Sin(a + b), 0f, Mathf.Cos(a + b));
                        float push = need - m;
                        float wa = units[a].weight, wb = units[b].weight;
                        // the heavier one moves less
                        pos[a] -= dir * push * wb / (wa + wb);
                        pos[b] += dir * push * wa / (wa + wb);
                        moved = true;
                    }
                }
                if (!moved) break;
            }

            for (int i = 0; i < units.Count; i++)
            {
                var t = units[i].t;
                var p = t.position;
                var to = pos[i];
                // keep the same height above the ground
                if (GameWorld.HasMap && GameWorld.TryGroundPoint(p, out var g0) && GameWorld.TryGroundPoint(to, out var g1))
                    to.y = p.y - g0.y + g1.y;
                t.position = to;
            }
        }

        /// <summary>Ground footprint radius (m) from colliders, else renderers.</summary>
        static float Footprint(Transform t)
        {
            bool any = false;
            var b = new Bounds(t.position, Vector3.zero);
            foreach (var col in t.GetComponentsInChildren<Collider>())
            {
                if (col.isTrigger) continue;
                if (!any) { b = col.bounds; any = true; } else b.Encapsulate(col.bounds);
            }
            if (!any)
                foreach (var r in t.GetComponentsInChildren<Renderer>())
                {
                    if (!any) { b = r.bounds; any = true; } else b.Encapsulate(r.bounds);
                }
            if (!any) return 0.5f;
            // a rotated box's AABB is bigger than the box: take a bit less than the half diagonal
            return Mathf.Clamp(Mathf.Min(b.extents.x, b.extents.z) * 0.5f + Mathf.Max(b.extents.x, b.extents.z) * 0.5f, 0.3f, 8f);
        }

        [Header("Debug (read-only)")]
        [SerializeField] int appliedWave = 1;

        public int AppliedWave => appliedWave;

        /// <summary>이 웨이브 배치를 쓸 수 있나 (프리팹이 있나).</summary>
        public bool Has(int wave) => PrefabFor(wave);

        GameObject PrefabFor(int wave) =>
            wave == EndingWave ? endingVillage : wave >= 1 && wave <= villages.Length ? villages[wave - 1] : null;

        /// <summary>
        /// 엔딩: 엔딩 마을로 바꾸고, 초록이 지금 초록에서 맵 끝까지 퍼져 나감 (주황 없음).
        /// 엔딩 마을이 없으면 지금 마을 그대로 초록만 퍼짐.
        /// </summary>
        public void ApplyEnding(float spreadSeconds = 6f)
        {
            var t = Terraform.Instance;
            int from = appliedWave;
            if (Has(EndingWave) && Swap(EndingWave) && t)
            {
                // start from the green the last wave had (now drawn under the ending village), then grow it to the rim
                var (own, keep) = GreenSpecs(from);
                t.ResetGreen(own, keep, false);
            }
            RebuildNavMesh();
            if (t) t.GreenAll(spreadSeconds);
        }

        /// <summary>웨이브 배치로 바꿈. 바뀐 게 있으면 true.</summary>
        public bool Apply(int wave)
        {
            if (!Swap(wave)) return false;
            // no digging on the green: TerrainDigger asks GameWorld.InVillage (= Terraform's green), nothing to hand over
            if (Terraform.Instance) ResetGreen(Terraform.Instance, wave);   // first: it clears trees standing on the orange
            RebuildNavMesh();
            return true;
        }

        /// <summary>Map/Village becomes that wave's village (board cleared). False if there is none or it is already there.</summary>
        bool Swap(int wave)
        {
            if (!Has(wave) || wave == appliedWave) return false;
            var map = GameObject.Find("Map");
            if (!map) { Debug.LogWarning("VillageLayouts: no Map"); return false; }

            ClearBoard();

            // old village out now (Destroy is end of frame: rename + hide so Find() sees only the new one)
            var old = map.transform.Find("Village");
            int index = old ? old.GetSiblingIndex() : map.transform.childCount;
            if (old)
            {
                old.name = "Village (old)";
                old.gameObject.SetActive(false);
                Destroy(old.gameObject);
            }

            var prefab = PrefabFor(wave);
            var v = Instantiate(prefab, map.transform);
            v.name = "Village";
            v.transform.SetSiblingIndex(index);
            if (removeDesignFences) StripFences(v.transform);
            if (ScaleFor(wave) != 1f) Gather(v.transform, ScaleFor(wave));
            FlattenUnder(v.transform);
            appliedWave = wave;
            return true;
        }

        static T At<T>(T[] a, int wave) => a != null && wave >= 1 && wave <= a.Length ? a[wave - 1] : default;

        /// <summary>That wave's green: the village circle, or all green but its orange patches.</summary>
        public void ResetGreen(Terraform t, int wave)
        {
            var (own, keep) = GreenSpecs(wave);
            t.ResetGreen(own, keep, autoArrange);
        }

        /// <summary>That wave's own green, and the earlier waves' greens it keeps (keepPreviousGreen, going back as far as it is ticked).</summary>
        public (Terraform.GreenSpec own, List<Terraform.GreenSpec> keep) GreenSpecs(int wave)
        {
            var keep = new List<Terraform.GreenSpec>();
            for (int w = wave; w > 1 && At(keepPreviousGreen, w); w--)
                keep.Add(Spec(w - 1, VillageOf(w - 1)));
            return (Spec(wave, null), keep);
        }

        Terraform.GreenSpec Spec(int wave, GameObject village)
        {
            if (wave == EndingWave) return new Terraform.GreenSpec { all = true, extraAngle = -1f, village = village };
            var (z, r, d, a) = GreenParams(wave);
            bool hasExtra = extraZoneAngle != null && wave >= 1 && wave <= extraZoneAngle.Length;
            return new Terraform.GreenSpec
            {
                zones = z, radius = r, depth = d, angle = a,
                extraAngle = hasExtra ? extraZoneAngle[wave - 1] : -1f,
                extraRadius = At(extraZoneRadius, wave), extraDepth = At(extraZoneDepth, wave),
                village = village
            };
        }

        /// <summary>The village prefab of a wave (the latest one set at or before it).</summary>
        GameObject VillageOf(int wave)
        {
            for (int w = Mathf.Min(wave, villages != null ? villages.Length : 0); w >= 1; w--)
                if (villages[w - 1]) return villages[w - 1];
            return null;
        }

        /// <summary>That wave's orange patches: count, width, depth, direction (-1 = automatic).</summary>
        public (int zones, float radius, float depth, float angle) GreenParams(int wave)
        {
            float a = zoneAngle != null && wave >= 1 && wave <= zoneAngle.Length ? zoneAngle[wave - 1] : -1f;
            return (At(zoneCount, wave), At(zoneRadius, wave), At(zoneDepth, wave), a);
        }

        /// <summary>남은 적과 플레이어가 설치한 포탑·울타리를 치움 (새 판).</summary>
        static void ClearBoard()
        {
            foreach (var e in new List<EnemyAI>(EnemyAI.All))
                if (e) Destroy(e.gameObject);

            var village = GameObject.Find("Map/Village");
            foreach (var d in new List<Destructible>(Destructible.All))
            {
                if (!d || (d.kind != TargetKind.Turret && d.kind != TargetKind.Fence)) continue;
                if (village && d.transform.IsChildOf(village.transform)) continue;   // the design's own fences go with the village
                d.gameObject.SetActive(false);
                Destroy(d.gameObject);
            }
        }

        static void RebuildNavMesh()
        {
            // same settings as the baked NavMesh (TerrainDigger does the same): only the tiles whose sources changed are rebuilt.
            // structures are left out of the build and cut their own holes (NavBlock), so only changed ground counts
            NavBlockers.SyncNow();
            foreach (var s in FindObjectsByType<NavMeshSurface>(FindObjectsSortMode.None))
            {
                if (!s) continue;
                if (s.navMeshData) s.UpdateNavMesh(s.navMeshData);   // sources are collected right here, then it builds in the background
                else s.BuildNavMesh();
            }
        }
    }
}
