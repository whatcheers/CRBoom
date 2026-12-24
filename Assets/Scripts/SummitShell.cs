using AlliantTower;
using UnityEngine;

namespace CedarRally
{
    public sealed class SummitShell : MonoBehaviour
    {
        public const float Speed = 300, Gravity = 16;
        const float Step = .1f;
        public const int Steps = 200;
        Vector3 start, velocity, at;
        int segment;
        float elapsed;

        public static void Launch(Vector3 from, Vector3 direction)
        {
            var go = GameObject.CreatePrimitive(PrimitiveType.Sphere);
            go.name = "Howitzer shell";
            go.GetComponent<Collider>().enabled = false;
            go.transform.SetPositionAndRotation(from, Quaternion.LookRotation(direction));
            go.transform.localScale = new Vector3(.32f, .32f, .85f);
            var shot = go.AddComponent<SummitShell>();
            shot.at = shot.start = from;
            shot.velocity = direction * Speed;
            NetworkWeapons.TrackShot(go.transform, Player.Instance);
        }

        // The predictor and live shot sweep identical segments, independent of frame rate.
        public static bool Advance(Vector3 from, Vector3 speed, int i, ref Vector3 at)
        {
            float t = i * Step;
            Vector3 next = from + speed * t + Vector3.down * (.5f * Gravity * t * t);
            bool contact = Physics.Linecast(at, next, out var hit, Player.World, QueryTriggerInteraction.Ignore);
            // The walls round the map stop people, not shells
            if (contact && hit.collider.name.EndsWith("collision boundary"))
                contact = Physics.Linecast(hit.point + (next - at).normalized * 3, next, out hit, Player.World, QueryTriggerInteraction.Ignore);
            at = contact ? hit.point : next;
            return contact || at.y < -100;
        }

        void Update()
        {
            elapsed += Time.deltaTime;
            while (elapsed >= (segment + 1) * Step)
            {
                if (Advance(start, velocity, ++segment, ref at) || segment == Steps)
                {
                    Destroy(gameObject);
                    if (at.y >= -100 && segment < Steps) SummitBlast.Detonate(at);
                    return;
                }
            }
            Vector3 pos = start + velocity * elapsed + Vector3.down * (.5f * Gravity * elapsed * elapsed);
            if (DustEmitter.Instance && elapsed < 1.5f) DustEmitter.Instance.Trail(transform.position, pos);
            transform.position = pos;
        }
    }
}
