using AlliantTower;
using UnityEngine;

namespace CedarRally
{
    /// <summary>Black lines and smoke from the back tyres of a car that a story scene sends sideways. They stay for a while and fade.</summary>
    sealed class DriftMarks : MonoBehaviour
    {
        const float Lasts = 45, Wide = .2f, Puffs = .05f;                         // s; m; s between two puffs
        public bool On { get; set; }
        RallyCar car;
        readonly TrailRenderer[] lines = new TrailRenderer[2];
        static Material rubber;
        float puff;

        public static DriftMarks For(RallyCar car)
        {
            var x = car.TryGetComponent(out DriftMarks had) ? had : car.gameObject.AddComponent<DriftMarks>();
            x.car = car;
            return x;
        }

        void LateUpdate()
        {
            puff -= Time.deltaTime;
            bool smokes = puff <= 0 && DustEmitter.Instance;
            for (int i = 0; i < 2; i++)
            {
                var wheel = car && car.wheelMeshes.Length > i + 2 ? car.wheelMeshes[i + 2] : null;
                Vector3 at = default;
                bool touching = On && wheel && Ground(wheel.position, out at);
                if (!touching) { if (lines[i]) { lines[i].emitting = false; lines[i] = null; } continue; }   // the next one starts a new line
                if (!lines[i]) lines[i] = Line(at);
                lines[i].transform.position = at + Vector3.up * .025f;
                lines[i].emitting = true;
                if (!smokes) continue;
                DustEmitter.Instance.TyreSmoke(at);
                puff = Puffs;
            }
        }

        void OnDisable() { foreach (var line in lines) if (line) line.emitting = false; }

        bool Ground(Vector3 wheel, out Vector3 at)
        {
            at = default;
            float best = float.MaxValue;
            foreach (var h in Physics.RaycastAll(wheel + Vector3.up * .3f, Vector3.down, 1.1f, Player.World, QueryTriggerInteraction.Ignore))
                if (h.distance < best && !h.collider.transform.IsChildOf(car.transform)) { best = h.distance; at = h.point; }
            return best < float.MaxValue;
        }

        static TrailRenderer Line(Vector3 at)
        {
            var go = new GameObject("Tyre mark");
            go.transform.SetPositionAndRotation(at + Vector3.up * .025f, Quaternion.Euler(90, 0, 0));   // flat on the road
            StoryStage.Keep(go);
            var t = go.AddComponent<TrailRenderer>();
            t.alignment = LineAlignment.TransformZ;
            t.time = Lasts;
            t.widthMultiplier = Wide;
            t.minVertexDistance = .4f;
            t.autodestruct = true;
            t.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
            if (!rubber) rubber = new Material(Shader.Find("Sprites/Default"));
            t.sharedMaterial = rubber;
            t.startColor = new Color(.03f, .03f, .035f, .62f);
            t.endColor = new Color(.03f, .03f, .035f, 0);
            return t;
        }
    }
}
