using UnityEngine;

namespace HandsOffMyPlanet.Gameplay
{
    /// <summary>Sphere fired by a turret. Flies straight, damages the first enemy it touches.</summary>
    public class CannonBall : MonoBehaviour
    {
        Vector3 _velocity;
        float _damage, _radius, _dieAt;
        Transform _owner;

        public static CannonBall Spawn(Vector3 pos, Vector3 velocity, float damage, float radius, Material mat, Transform owner, float lifetime = 4f)
        {
            var go = GameObject.CreatePrimitive(PrimitiveType.Sphere);
            go.name = "CannonBall";
            Destroy(go.GetComponent<Collider>());
            go.transform.position = pos;
            go.transform.localScale = Vector3.one * radius * 2f;
            if (mat) go.GetComponent<Renderer>().sharedMaterial = mat;
            var b = go.AddComponent<CannonBall>();
            b._velocity = velocity;
            b._damage = damage;
            b._radius = radius;
            b._owner = owner;
            b._dieAt = Time.time + lifetime;
            return b;
        }

        void Update()
        {
            if (Time.time >= _dieAt) { Destroy(gameObject); return; }

            var pos = transform.position;
            var step = _velocity * Time.deltaTime;
            float len = step.magnitude;
            if (len > 0f)
            {
                var hits = Physics.SphereCastAll(pos, _radius, step / len, len, ~0, QueryTriggerInteraction.Ignore);
                System.Array.Sort(hits, (a, b) => a.distance.CompareTo(b.distance));
                foreach (var h in hits)
                {
                    if (_owner && h.collider.transform.IsChildOf(_owner)) continue;
                    if (HandsOffMyPlanet.VR.HandBodies.IsHand(h.collider)) continue;   // flies through the player's palm
                    var enemy = h.collider.GetComponentInParent<EnemyAI>();
                    if (enemy)
                    {
                        enemy.Health.TakeDamage(_damage, _owner ? _owner.gameObject : null);
                        Destroy(gameObject);
                        return;
                    }
                    if (h.collider.GetComponentInParent<Destructible>()) continue;   // no friendly fire, fly through
                    Destroy(gameObject);   // ground, rocks...
                    return;
                }
            }
            transform.position = pos + step;
        }
    }
}
