using System.Collections.Generic;
using UnityEngine;

namespace AlliantTower
{
    public class Explosive : MonoBehaviour
    {
        public float radius = 8f;
        public float damage = 500f;
        public float pushSpeed = 14f;

        public void Detonate()
        {
            Vector3 center = transform.position;
            foreach (var hit in Physics.OverlapSphere(center, radius))
                if (hit.enabled && hit.TryGetComponent(out BreakableBuilding building)) building.Hit(center, radius, damage, pushSpeed);
            foreach (var hit in Physics.OverlapSphere(center, radius * .5f))
                if (hit.TryGetComponent(out Skywalk skywalk)) skywalk.Fall(Vector3.zero);
            Damage(center, radius, damage, pushSpeed, null);
            if (CedarRally.Player.Instance) CedarRally.Player.Instance.Blast(center, radius, pushSpeed);
            if (DustEmitter.Instance) DustEmitter.Instance.Explosion(center, radius);
            if (CameraShake.Instance) CameraShake.Instance.Shake(.9f, center);
            if (GameAudio.Instance) GameAudio.Instance.Explosion(center);
            Destroy(gameObject);
        }

        /// <param name="only">Limits the damage to one building, for blasts that had to wait for it. Null for everything.</param>
        public static void Damage(Vector3 center, float radius, float damage, float pushSpeed, StructureGraph only)
        {
            var walls = new HashSet<BreakableWall>();                             // a wall takes the blast once, however many fragments it has
            foreach (var hit in Physics.OverlapSphere(center, radius))
            {
                if (!hit.TryGetComponent(out Piece piece)) continue;
                var graph = piece.Structure;
                if (!graph && !piece.IsBroken || only && graph != only) continue;   // whole but no graph: still being split
                if (piece.Wall && !piece.IsBroken)
                {
                    if (walls.Add(piece.Wall)) piece.Wall.Hit(center, radius, damage, pushSpeed);
                    continue;
                }
                float falloff = 1f - Mathf.Clamp01(Vector3.Distance(center, hit.ClosestPoint(center)) / radius);
                Vector3 away = (hit.bounds.center - center).normalized + Vector3.up * .25f;
                Vector3 push = away * (pushSpeed * falloff);
                if (piece.IsBroken) piece.Shove(push);
                else piece.TakeDamage(damage * falloff, push);
            }
        }
    }
}
