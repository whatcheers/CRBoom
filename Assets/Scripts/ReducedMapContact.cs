using UnityEngine;

namespace AlliantTower
{
    // Attached by ReducedMapCheck only. Record physical contacts before any position backstop runs.
    public sealed class ReducedMapContact : MonoBehaviour
    {
        public Collider Hit { get; private set; }
        public float Speed { get; private set; }

        public void ResetContact()
        {
            Hit = null;
            Speed = 0f;
        }

        void OnControllerColliderHit(ControllerColliderHit hit) => Record(hit.collider, 0f);
        void OnCollisionEnter(Collision collision) => Record(collision.collider, collision.relativeVelocity.magnitude);

        void Record(Collider collider, float speed)
        {
            if (!collider.GetComponentInParent<PlayableArea>() || speed < Speed) return;
            Hit = collider;
            Speed = speed;
        }
    }
}
