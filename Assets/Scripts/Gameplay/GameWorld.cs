using System.Collections.Generic;
using UnityEngine;

namespace HandsOffMyPlanet.Gameplay
{
    /// <summary>
    /// Finds shared scene objects (ground, village circle) by their path in the map scenes.
    /// Ground = the terrain model under Map/Terrain (top tiles, rim, mountains).
    /// Scenes that don't have it yet fall back to the old flat Map/Ground.
    /// </summary>
    public static class GameWorld
    {
        static readonly HashSet<Collider> _ground = new HashSet<Collider>();
        static Collider _probe;            // any ground collider: null again after a scene change -> rebuild
        static Vector3 _center;
        static float _radius, _topMax;
        static readonly RaycastHit[] _hits = new RaycastHit[32];

        /// <summary>Terrain children that count as walkable / placeable ground (the rest is decoration below the disc).</summary>
        static bool IsGroundPart(string name) =>
            name.StartsWith("Tile") || name.StartsWith("Rim") || name.StartsWith("Mountain");

        static bool Ensure()
        {
            if (_probe) return true;
            _ground.Clear();
            Bounds top = default;
            bool anyTop = false;

            var terrain = GameObject.Find("Map/Terrain");
            if (terrain)
            {
                foreach (var c in terrain.GetComponentsInChildren<Collider>())
                {
                    if (!c.enabled || !IsGroundPart(c.name)) continue;
                    _ground.Add(c);
                    if (!c.name.StartsWith("Tile")) continue;   // the round top = the map circle
                    if (anyTop) top.Encapsulate(c.bounds); else { top = c.bounds; anyTop = true; }
                }
            }
            if (_ground.Count == 0)
            {
                var g = GameObject.Find("Map/Ground");
                var c = g ? g.GetComponent<Collider>() : null;
                if (c) { _ground.Add(c); top = c.bounds; anyTop = true; }
            }
            if (!anyTop) return false;

            foreach (var c in _ground) { _probe = c; break; }
            _topMax = float.MinValue;
            foreach (var c in _ground) _topMax = Mathf.Max(_topMax, c.bounds.max.y);
            _radius = Mathf.Max(top.extents.x, top.extents.z);
            _center = new Vector3(top.center.x, top.center.y, top.center.z);
            // the flat middle is the height of the board
            _center.y = Raycast(_center, out var h) ? h.y : top.max.y;
            return true;
        }

        public static bool HasMap => Ensure();
        /// <summary>Middle of the round map, at ground height.</summary>
        public static Vector3 MapCenter => Ensure() ? _center : Vector3.zero;
        /// <summary>Radius of the round top of the map.</summary>
        public static float MapRadius => Ensure() ? _radius : 0f;
        /// <summary>Highest point of any ground piece (mountain tops).</summary>
        public static float GroundTopMax => Ensure() ? _topMax : 0f;

        public static bool IsGround(Collider c) => c && Ensure() && _ground.Contains(c);


        /// <summary>Ground point straight below/above p. False when p is off the map.</summary>
        public static bool TryGroundPoint(Vector3 p, out Vector3 point)
        {
            point = p;
            if (!Ensure()) return false;
            if (!Raycast(p, out var g)) return false;
            point = g;
            return true;
        }

        static bool Raycast(Vector3 p, out Vector3 point)
        {
            point = p;
            float from = Mathf.Max(_topMax, p.y) + 50f;
            var ray = new Ray(new Vector3(p.x, from, p.z), Vector3.down);
            int n = Physics.RaycastNonAlloc(ray, _hits, from - p.y + 5000f, ~0, QueryTriggerInteraction.Ignore);
            float best = float.MaxValue;
            int bestIndex = -1;
            for (int i = 0; i < n; i++)
            {
                if (!_ground.Contains(_hits[i].collider)) continue;
                if (_hits[i].distance < best) { best = _hits[i].distance; point = _hits[i].point; bestIndex = i; }
            }
            // 판 자리는 콜라이더가 늦게 갱신되니, 지형 타일이면 땅 파기 높이를 바로 쓴다 (B 추가)
            var digger = HandsOffMyPlanet.Dig.TerrainDigger.Instance;
            if (bestIndex >= 0 && digger != null && digger.IsTile(_hits[bestIndex].collider)
                && digger.TryGetSurface(point, out float dugY))
                point.y = dugY;
            return best < float.MaxValue;
        }

        /// <summary>
        /// True when p (or anything within margin m of it) is on the village's green ground.
        /// The green is Terraform's: it changes per wave and shrinks where aliens attack (that ground opens up).
        /// </summary>
        public static bool InVillage(Vector3 p, float margin = 0f)
        {
            var t = Terraform.Instance;
            return t && t.HasGreenMap && t.IsGreenNear(p, margin);
        }
    }
}
