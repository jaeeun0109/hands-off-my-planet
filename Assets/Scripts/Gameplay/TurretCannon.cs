using UnityEngine;

namespace HandsOffMyPlanet.Gameplay
{
    /// <summary>
    /// Turret that turns its weapon toward the nearest enemy in range and fires spheres at it.
    /// Stays quiet while the god is holding it.
    /// </summary>
    public class TurretCannon : MonoBehaviour
    {
        [Header("Fire")]
        public float range = 40f;
        [Tooltip("Seconds between shots.")]
        public float fireInterval = 1.2f;
        public float damage = 20f;
        public float projectileSpeed = 45f;
        public float projectileRadius = 0.45f;
        public Material projectileMaterial;

        [Header("Aim")]
        [Tooltip("Part that turns to face the enemy. Empty = the child whose name contains \"Weapon\".")]
        public Transform weapon;
        [Tooltip("Where the sphere comes out. Empty = front-top of the weapon mesh.")]
        public Transform muzzle;
        public float turnSpeed = 300f;
        [Tooltip("Barrel direction in the weapon's local space (auto-detected from the mesh when zero).")]
        public Vector3 barrelLocalDir;

        HandsOffMyPlanet.VR.Placeable _placeable;
        Quaternion _weaponBaseLocal;
        float _next;
        Vector3 _muzzleLocal;

        void Awake()
        {
            _placeable = GetComponent<HandsOffMyPlanet.VR.Placeable>();
            if (!weapon)
                foreach (var t in GetComponentsInChildren<Transform>())
                    if (t != transform && t.name.Contains("Weapon")) { weapon = t; break; }
            if (weapon) _weaponBaseLocal = weapon.localRotation;

            // Guess the barrel from the weapon mesh: the side its bounds stick out to.
            var mf = weapon ? weapon.GetComponent<MeshFilter>() : null;
            var mb = mf && mf.sharedMesh ? mf.sharedMesh.bounds : new Bounds(Vector3.up, Vector3.one);
            if (barrelLocalDir == Vector3.zero)
            {
                var c = mb.center; c.y = 0f;
                barrelLocalDir = c.sqrMagnitude > 1e-4f ? c.normalized : Vector3.forward;
            }
            barrelLocalDir.Normalize();
            float reach = Mathf.Abs(Vector3.Dot(mb.extents, new Vector3(Mathf.Abs(barrelLocalDir.x), 0f, Mathf.Abs(barrelLocalDir.z))));
            _muzzleLocal = new Vector3(mb.center.x, mb.center.y, mb.center.z) + barrelLocalDir * reach;
        }

        void Update()
        {
            if (_placeable && !_placeable.IsPlaced) return;
            var target = FindTarget();
            if (!target) return;

            var targetPos = AimPoint(target);
            bool aimed = true;
            if (weapon)
            {
                var to = targetPos - weapon.position; to.y = 0f;
                if (to.sqrMagnitude > 1e-4f)
                {
                    // rotate around world up so the barrel faces the enemy
                    var barrelNow = weapon.rotation * barrelLocalDir; barrelNow.y = 0f;
                    float angle = Vector3.SignedAngle(barrelNow, to, Vector3.up);
                    float stepAngle = Mathf.Clamp(angle, -turnSpeed * Time.deltaTime, turnSpeed * Time.deltaTime);
                    weapon.rotation = Quaternion.AngleAxis(stepAngle, Vector3.up) * weapon.rotation;
                    aimed = Mathf.Abs(angle) < 12f;
                }
            }

            if (aimed && Time.time >= _next)
            {
                _next = Time.time + fireInterval;
                Fire(target, targetPos);
            }
        }

        void Fire(EnemyAI target, Vector3 targetPos)
        {
            var from = muzzle ? muzzle.position : (weapon ? weapon.TransformPoint(_muzzleLocal) : transform.position + Vector3.up * 2f);
            // lead the target a little so slow walkers get hit
            float t = Vector3.Distance(from, targetPos) / projectileSpeed;
            var lead = targetPos + target.transform.forward * target.moveSpeed * t;
            var dir = (lead - from).normalized;
            CannonBall.Spawn(from, dir * projectileSpeed, damage, projectileRadius, projectileMaterial, transform);
        }

        static Vector3 AimPoint(EnemyAI e)
        {
            var c = e.GetComponentInChildren<Collider>();
            return c ? c.bounds.center : e.transform.position + Vector3.up;
        }

        EnemyAI FindTarget()
        {
            EnemyAI best = null;
            float bestD = range * range;
            var p = transform.position;
            foreach (var e in EnemyAI.All)
            {
                if (!e || e.Health.IsDead) continue;
                float d = (e.transform.position - p).sqrMagnitude;
                if (d < bestD) { bestD = d; best = e; }
            }
            return best;
        }

        void OnDrawGizmosSelected()
        {
            Gizmos.color = new Color(1f, 0.5f, 0.1f, 0.5f);
            Gizmos.DrawWireSphere(transform.position, range);
        }
    }
}
