using System.Collections.Generic;
using AlliantTower;
using UnityEngine;

namespace CedarRally
{
    /// <summary>The cyclist on the way to Mount Trashmore: rides the right-hand edge of the car's way. Nothing of him collides.</summary>
    sealed class StoryCyclist : MonoBehaviour
    {
        const float Speed = 5, Edge = 2.6f, Wheel = .34f, Gear = 3, Behind = 150, Sole = .055f;   // m/s; m right of the way; m; wheel turns per crank turn; m; m ankle over pedal

        IReadOnlyList<Vector3> way;
        Transform car, front, rear, crank;
        readonly Transform[] pedal = new Transform[2], leg = new Transform[2], shin = new Transform[2];
        readonly Quaternion[] pedalRest = new Quaternion[2], legRest = new Quaternion[2], shinRest = new Quaternion[2];
        readonly float[] thigh = new float[2], calf = new float[2], thighAt = new float[2], calfAt = new float[2];
        Quaternion frontRest, rearRest, crankRest;
        float along, rolled, length;                                              // m along the way; deg the wheels have turned; m of the way

        /// <summary>He is this far along the way; null if the model is missing.</summary>
        public static StoryCyclist Spawn(IReadOnlyList<Vector3> way, float along, Transform car)
        {
            if (way == null || way.Count < 2) return null;
            var model = CampaignCars.Model("cyclist");
            if (!model) return null;
            foreach (var t in model.GetComponentsInChildren<Transform>())
            {
                if (t.name.StartsWith("COL_") && t.TryGetComponent(out MeshRenderer box)) box.enabled = false;
                foreach (var c in t.GetComponents<Collider>()) Destroy(c);
            }
            var root = new GameObject("Story cyclist");
            model.transform.SetPositionAndRotation(Vector3.zero, Quaternion.identity);
            // Whichever way the file is read, the front wheel leads
            Transform lead = null, tail = null;
            foreach (var t in model.GetComponentsInChildren<Transform>()) { if (t.name == "Wheel_Front") lead = t; if (t.name == "Wheel_Rear") tail = t; }
            if (lead && tail && lead.position.z < tail.position.z) model.transform.rotation = Quaternion.Euler(0, 180, 0);
            model.transform.SetParent(root.transform, false);
            var me = root.AddComponent<StoryCyclist>();
            me.way = way;
            for (int i = 1; i < way.Count; i++) me.length += Vector3.Distance(way[i - 1], way[i]);
            me.along = along;
            me.car = car;
            me.Learn();
            me.Move();
            return me;
        }

        // How the parts stand in the model, with the cycle facing +Z
        void Learn()
        {
            front = Find("Wheel_Front"); rear = Find("Wheel_Rear"); crank = Find("Crank");
            frontRest = front.rotation; rearRest = rear.rotation; crankRest = crank.rotation;
            for (int i = 0; i < 2; i++)
            {
                string side = i == 0 ? "_L" : "_R";
                pedal[i] = Find("Pedal" + side); leg[i] = Find("Leg" + side); shin[i] = Find("Shin" + side);
                pedalRest[i] = pedal[i].rotation; legRest[i] = leg[i].rotation; shinRest[i] = shin[i].rotation;
                Vector2 knee = Side(shin[i].position - leg[i].position), foot = Side(pedal[i].position + Vector3.up * Sole - shin[i].position);
                thigh[i] = knee.magnitude; calf[i] = foot.magnitude;
                thighAt[i] = Angle(knee); calfAt[i] = Angle(foot);
            }
        }

        Transform Find(string part)
        {
            foreach (var t in GetComponentsInChildren<Transform>()) if (t.name == part) return t;
            Debug.LogError("CAMPAIGN the cyclist has no " + part);
            return transform;
        }

        // Forward and up, seen from his side
        Vector2 Side(Vector3 v) => new(Vector3.Dot(v, transform.forward), v.y);
        static float Angle(Vector2 v) => Mathf.Atan2(v.y, v.x) * Mathf.Rad2Deg;

        void Update()
        {
            float step = Mathf.Clamp(length - along, 0, Speed * Time.deltaTime);  // at the end of the way he stands, wheels and all
            along += step;
            rolled += step / Wheel * Mathf.Rad2Deg;
            Move();
            if (!car) { Destroy(gameObject); return; }
            Vector3 gone = car.position - transform.position;
            if (gone.magnitude > Behind && Vector3.Dot(gone, car.forward) > 0) Destroy(gameObject);
        }

        void Move()
        {
            float left = Mathf.Max(0, along);
            int i = 1;
            while (i < way.Count - 1 && left > Vector3.Distance(way[i - 1], way[i])) left -= Vector3.Distance(way[i - 1], way[i++]);
            Vector3 a = way[i - 1], b = way[i], ahead = b - a;
            ahead.y = 0;
            ahead = ahead.sqrMagnitude > .0001f ? ahead.normalized : Vector3.forward;
            Vector3 at = Vector3.MoveTowards(a, b, left) + Vector3.Cross(Vector3.up, ahead) * Edge;
            float ground = float.MinValue;                                        // the street under him, not a car's roof
            foreach (var hit in Physics.RaycastAll(at + Vector3.up * 1.5f, Vector3.down, 6, Player.World, QueryTriggerInteraction.Ignore))
                if (!hit.collider.attachedRigidbody && hit.point.y > ground) ground = hit.point.y;
            if (ground > float.MinValue) at.y = ground;
            var turn = Quaternion.LookRotation(ahead);
            if (along > 0 && transform.position != Vector3.zero) turn = Quaternion.Slerp(transform.rotation, turn, 1 - Mathf.Exp(-8 * Time.deltaTime));
            transform.SetPositionAndRotation(at, turn);
            Pose();
        }

        void Pose()
        {
            Vector3 axle = transform.right;
            Quaternion now = transform.rotation;
            front.rotation = Quaternion.AngleAxis(rolled, axle) * now * frontRest;
            rear.rotation = Quaternion.AngleAxis(rolled, axle) * now * rearRest;
            crank.rotation = Quaternion.AngleAxis(rolled / Gear, axle) * now * crankRest;
            for (int i = 0; i < 2; i++)
            {
                pedal[i].rotation = now * pedalRest[i];                           // kept level
                Vector2 to = Side(pedal[i].position + Vector3.up * Sole - leg[i].position);
                float l1 = thigh[i], l2 = calf[i], d = Mathf.Clamp(to.magnitude, Mathf.Abs(l1 - l2) + .01f, l1 + l2 - .001f);
                float upper = Angle(to) + Mathf.Acos(Mathf.Clamp((l1 * l1 + d * d - l2 * l2) / (2 * l1 * d), -1, 1)) * Mathf.Rad2Deg;   // knee forward
                leg[i].rotation = Quaternion.AngleAxis(thighAt[i] - upper, axle) * now * legRest[i];
                Vector2 rest = to.normalized * d - new Vector2(Mathf.Cos(upper * Mathf.Deg2Rad), Mathf.Sin(upper * Mathf.Deg2Rad)) * l1;
                shin[i].rotation = Quaternion.AngleAxis(calfAt[i] - Angle(rest), axle) * now * shinRest[i];
            }
        }
    }
}
