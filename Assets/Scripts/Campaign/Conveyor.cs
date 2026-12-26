using AlliantTower;
using UnityEngine;

namespace CedarRally
{
    /// <summary>A gallery between two of the plant's buildings. It comes down with either of them.</summary>
    public sealed class Conveyor : MonoBehaviour
    {
        public BreakableBuilding a, b;
        float next;

        void Update()
        {
            if (Time.time < next) return;
            next = Time.time + .3f;
            if (!Rubble.Fallen(a) && !Rubble.Fallen(b)) return;
            enabled = false;
            if (Time.timeSinceLevelLoad < 3) { gameObject.SetActive(false); return; }   // it had fallen before the city was loaded
            var skin = GetComponent<MeshCollider>();
            if (skin) skin.convex = true;                                         // tight round it: it runs askew, and a box would be as wide as it is long
            var body = gameObject.AddComponent<Rigidbody>();
            body.mass = 24000;
            body.angularVelocity = transform.right * .15f + Random.insideUnitSphere * .1f;
            Destroy(gameObject, 90);
        }
    }
}
