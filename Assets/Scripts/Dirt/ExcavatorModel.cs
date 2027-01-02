using UnityEngine;

namespace CedarRally
{
    public sealed partial class Excavator
    {
        static readonly Color Yellow = new(.86f, .53f, .045f), Ochre = new(.6f, .35f, .05f), Dark = new(.055f, .055f, .06f), Grey = new(.15f, .15f, .155f), Steel = new(.34f, .33f, .32f), Chrome = new(.74f, .75f, .74f), Glass = new(.07f, .1f, .115f), Worn = new(.3f, .27f, .23f);
        readonly MachineParts parts = new(); TrackBelt belt; Transform house, boom, stick, bucket, rocker, link; GameObject glass; float rolledL, rolledR;
        readonly Transform[] boomBarrel = new Transform[2], boomRod = new Transform[2]; Transform stickBarrel, stickRod, bucketBarrel, bucketRod;

        static Vector2[] Arc(float radius, float half, int steps, float front)
        {
            var o = new Vector2[steps + 3]; o[0] = new(half, front); o[1] = new(-half, front); for (int i = 0; i <= steps; i++) { float x = Mathf.Lerp(-half, half, i / (float)steps); o[i + 2] = new(x, -Mathf.Sqrt(radius * radius - x * x)); } return o;
        }

        void Model()
        {
            var t = transform; var m = parts;
            Transform Root(string n) { var r = new GameObject(n).transform; r.SetParent(t, false); return r; }
            house = Root("House"); boom = Root("Boom"); stick = Root("Stick"); bucket = Root("Bucket"); rocker = Root("Rocker"); link = Root("Link");

            // Undercarriage
            m.Box(t, new(0, .72f, 0), new(1.5f, .34f, 1.5f), Grey); m.Rod(t, new(0, .82f, 0), new(0, 1.04f, 0), 1.36f, Steel);
            foreach (int s in new[] { -1, 1 })
            {
                float x = s * Gauge / 2;
                foreach (int e in new[] { -1, 1 }) m.Box(t, new(s * .8f, .66f, e * .62f), new(.95f, .26f, .34f), Grey, Quaternion.Euler(0, s * e * -24, 0));
                m.Girder(t, Grey, x, new(-1.5f, .36f, .66f, .17f), new(-1.1f, .3f, .74f, .2f), new(1.1f, .3f, .74f, .2f), new(1.5f, .36f, .66f, .17f));
                for (int i = 0; i < 8; i++) { float z = (i - 3.5f) * .4f; m.Rod(t, new(x - .17f, .2f, z), new(x + .17f, .2f, z), .2f, Dark); m.Rod(t, new(x - .22f, .2f, z), new(x + .22f, .2f, z), .09f, Steel); }
                foreach (int e in new[] { -1, 1 }) m.Rod(t, new(x - .14f, .84f, e * .58f), new(x + .14f, .84f, e * .58f), .15f, Dark);
                float end = Contact / 2, mid = TrackHeight / 2;
                m.Rod(t, new(x - .1f, mid, end), new(x + .1f, mid, end), .74f, Dark); m.Rod(t, new(x - .15f, mid, end), new(x + .15f, mid, end), .3f, Steel);                  // idler in front
                m.Rod(t, new(x - .06f, mid, -end), new(x + .06f, mid, -end), .68f, Steel); m.Rod(t, new(x - .1f, mid, -end), new(x + .26f, mid, -end), .46f, Ochre); m.Rod(t, new(x, mid, -end), new(x + s * .3f, mid, -end), .3f, Grey);      // sprocket, final drive
                for (int k = 0; k < 21; k++) { var q = Quaternion.Euler(k * 360f / 21, 0, 0); m.Box(t, new Vector3(x, mid, -end) + q * Vector3.up * .36f, new(.06f, .09f, .05f), Steel, q); }
                for (int k = 0; k < 10; k++) { var q = Quaternion.Euler(k * 36, 0, 0) * Vector3.up * .17f; m.Rod(t, new Vector3(x + s * .24f, mid, -end) + q, new Vector3(x + s * .28f, mid, -end) + q, .045f, Dark); }
                m.Box(t, new(x + s * .3f, .62f, .2f), new(.22f, .03f, .5f), Steel);                                                                        // step
            }
            m.Weld(t, house, boom, stick, bucket, rocker, link);
            belt = new TrackBelt(t, m.Paint(new Color(.2f, .185f, .165f)), 49, Gauge, Contact, TrackHeight, ShoeWidth);

            // House: deck, engine bay, counterweight, tanks
            var h = house; m.Slab(h, Grey, 1.04f, 1.22f, new(-1.36f, -2.1f), new(1.36f, -2.1f), new(1.36f, 1.15f), new(.5f, 1.32f), new(-.5f, 1.32f), new(-1.36f, 1.15f));
            m.Slab(h, Dark, 1.06f, 1.2f, Arc(2.66f, 1.34f, 10, -1.9f)); m.Slab(h, Dark, 1.2f, 1.98f, Arc(2.74f, 1.36f, 14, -1.9f)); m.Slab(h, Dark, 1.98f, 2.08f, Arc(2.66f, 1.3f, 14, -1.9f));
            m.Box(h, new(0, 1.62f, -2.755f), new(1.1f, .4f, .03f), Grey); foreach (int s in new[] { -1, 1 }) { m.Box(h, new(s * .78f, 1.72f, -2.66f), new(.2f, .1f, .05f), new Color(.45f, .02f, .015f), Quaternion.Euler(0, s * 16, 0)); m.Rod(h, new(s * .55f, 2.06f, -2.2f), new(s * .55f, 2.16f, -2.2f), .12f, Steel); }
            m.Box(h, new(0, 1.66f, -1.25f), new(2.7f, .9f, 1.32f), Yellow); m.Girder(h, Yellow, 0, new(-1.88f, 2.1f, 2.2f, 1.28f), new(-1.7f, 2.1f, 2.34f, 1.24f), new(-.75f, 2.1f, 2.34f, 1.24f), new(-.6f, 2.1f, 2.2f, 1.28f));
            for (int i = 0; i < 9; i++) foreach (int s in new[] { -1, 1 }) m.Box(h, new(s * 1.355f, 1.38f + i * .068f, -1.3f), new(.02f, .03f, .8f), Dark);                 // louvres
            for (int i = 0; i < 7; i++) m.Box(h, new(0, 2.348f, -1.55f + i * .1f), new(1.1f, .012f, .05f), Dark);
            foreach (int s in new[] { -1, 1 }) foreach (float z in new[] { -1.84f, -.62f }) m.Box(h, new(s * 1.352f, 1.66f, z), new(.012f, .84f, .014f), Dark);
            m.Pipe(h, .11f, Dark, new(.72f, 2.3f, -1.4f), new(.72f, 2.66f, -1.4f), new(.72f, 2.74f, -1.52f)); m.Rod(h, new(.3f, 2.3f, -1f), new(.3f, 2.5f, -1f), .2f, Dark); m.Rod(h, new(.3f, 2.5f, -1f), new(.3f, 2.55f, -1f), .27f, Dark);
            m.Box(h, new(.9f, 1.62f, -.12f), new(.9f, .84f, .92f), Yellow); m.Box(h, new(.9f, 1.5f, .76f), new(.9f, .58f, .8f), Yellow); m.Box(h, new(.9f, 2.05f, -.12f), new(.72f, .02f, .7f), Dark); m.Box(h, new(.9f, 1.8f, .76f), new(.8f, .02f, .7f), Dark);
            m.Rod(h, new(1.1f, 2.05f, -.2f), new(1.1f, 2.12f, -.2f), .15f, Steel); foreach (float z in new[] { .45f, .9f }) m.Box(h, new(1.37f, 1.34f, z), new(.06f, .05f, .3f), Dark);
            m.Pipe(h, .035f, Dark, new(1.3f, 1.3f, 1.12f), new(1.3f, 2.5f, 1.08f), new(1.3f, 2.72f, .7f), new(1.3f, 2.72f, -.5f), new(1.3f, 2.05f, -.5f)); m.Pipe(h, .035f, Dark, new(.52f, 1.8f, 1.08f), new(.52f, 2.5f, 1.05f), new(.52f, 2.5f, .4f), new(.52f, 2.05f, .3f));
            m.Pipe(h, .03f, Dark, new(1.25f, 2.3f, -.65f), new(1.25f, 2.75f, -.65f), new(1.25f, 2.75f, -1.85f), new(1.25f, 2.1f, -1.9f)); m.Pipe(h, .03f, Dark, new(-1.25f, 2.3f, -.65f), new(-1.25f, 2.75f, -.65f), new(-1.25f, 2.75f, -1.85f), new(-1.25f, 2.1f, -1.9f));
            foreach (int s in new[] { -1, 1 }) m.Cheek(h, Grey, s * .33f, .05f, new(-.5f, 1.2f), new(.95f, 1.2f), new(.72f, 1.56f), new(.42f, 1.96f), new(.14f, 1.96f), new(-.3f, 1.5f));
            m.Rod(h, Foot - Vector3.right * .42f, Foot + Vector3.right * .42f, .15f, Steel);
            m.Letters(h, new(1.366f, 1.92f, -.12f), Quaternion.Euler(0, 90, 0), "320D L", .15f, Dark); m.Letters(h, new(-1.362f, 2.0f, -1.25f), Quaternion.Euler(0, -90, 0), "320D L", .13f, Dark); m.Letters(h, new(0, 1.62f, -2.775f), Quaternion.Euler(0, 180, 0), "CAT", .27f, Yellow);

            // Cab
            Vector3 C(float x, float y, float z) => new(-.9f + x, y, z); const float W = .46f;
            m.Girder(h, Yellow, -.9f, new(-.42f, 1.22f, 1.72f, W), new(.9f, 1.22f, 1.72f, W), new(1.28f, 1.22f, 1.62f, W)); m.Girder(h, Yellow, -.9f, new(-.42f, 2.84f, 2.92f, W - .03f), new(-.3f, 2.82f, 2.96f, W), new(.9f, 2.82f, 2.95f, W), new(1.05f, 2.82f, 2.88f, W - .02f));
            foreach (int s in new[] { -1, 1 })
            {
                float x = s * (W - .035f); m.Box(h, C(x, 2.26f, -.37f), new(.07f, 1.16f, .1f), Yellow); m.Box(h, C(x, 2.26f, .36f), new(.06f, 1.16f, .07f), Dark); m.Rod(h, C(x, 1.64f, 1.24f), C(x, 2.86f, .99f), .075f, Dark);
                m.Box(h, C(x, 1.74f, .42f), new(.06f, .06f, 1.6f), Dark);
                m.Rod(h, C(s * .3f, 2.86f, 1.02f), C(s * .3f, 2.86f, 1.12f), .15f, Dark); m.Rod(h, C(s * .3f, 2.86f, 1.12f), C(s * .3f, 2.86f, 1.13f), .12f, Color.white);
            }
            m.Pipe(h, .03f, Dark, C(-W - .05f, 1.5f, .3f), C(-W - .05f, 2.4f, .3f)); m.Box(h, C(-W - .006f, 1.45f, .0f), new(.012f, .05f, .14f), Dark); m.Box(h, C(-W - .1f, 2.3f, 1.2f), new(.03f, .34f, .2f), Dark); m.Rod(h, C(-W, 2.3f, 1.12f), C(-W - .1f, 2.3f, 1.18f), .025f, Dark);
            m.Box(h, C(.02f, 1.86f, .12f), new(.5f, .16f, .5f), Dark); m.Box(h, C(.02f, 2.22f, -.14f), new(.48f, .66f, .13f), Dark, Quaternion.Euler(-10, 0, 0)); foreach (int s in new[] { -1, 1 }) { m.Box(h, C(.02f + s * .31f, 1.98f, .2f), new(.1f, .12f, .44f), Grey); m.Rod(h, C(.02f + s * .31f, 2.02f, .4f), C(.02f + s * .31f, 2.2f, .43f), .04f, Dark); }
            m.Box(h, C(.34f, 2.0f, .92f), new(.16f, .24f, .05f), Dark, Quaternion.Euler(-20, -25, 0));
            var pane = new GameObject("Glass").transform; pane.SetParent(h, false); glass = pane.gameObject;
            m.Girder(pane, Glass, -.9f, new(-.38f, 1.7f, 2.83f, W - .05f), new(1f, 1.7f, 2.83f, W - .05f), new(1.19f, 1.7f, 1.95f, W - .05f), new(1.22f, 1.66f, 1.72f, W - .05f));
            m.Weld(h, pane); m.Weld(pane); foreach (var r in pane.GetComponentsInChildren<MeshRenderer>()) Look(r, "_Gloss");

            // Boom, along z from its foot to its tip, bent in the middle
            m.Girder(boom, Yellow, 0, new(-.17f, -.14f, .15f, .3f), new(.35f, -.1f, .33f, .28f), new(1.5f, .16f, .83f, .24f), new(2.35f, .36f, 1.1f, .23f), new(2.9f, .44f, 1.14f, .23f), new(3.6f, .36f, .95f, .22f), new(4.7f, .1f, .5f, .2f), new(5.45f, -.12f, .2f, .18f), new(Boom + .15f, -.14f, .13f, .17f));
            m.Rod(boom, new(-.34f, .5f, 2.38f), new(.34f, .5f, 2.38f), .17f, Steel); m.Rod(boom, new(-.28f, 0, Boom), new(.28f, 0, Boom), .17f, Steel); m.Cheek(boom, Ochre, 0, .12f, new(2.2f, 1f), new(2.95f, 1.08f), new(2.75f, 1.36f), new(2.55f, 1.38f)); m.Rod(boom, new(-.17f, 1.27f, 2.65f), new(.17f, 1.27f, 2.65f), .13f, Steel);
            foreach (int s in new[] { -1, 1 })
            {
                m.Pipe(boom, .038f, Dark, new(s * .15f, .42f, .4f), new(s * .15f, .92f, 1.5f), new(s * .15f, 1.18f, 2.35f)); m.Pipe(boom, .038f, Dark, new(s * .15f, 1.19f, 2.9f), new(s * .15f, 1f, 3.6f), new(s * .14f, .55f, 4.7f), new(s * .12f, .3f, 5.3f));
                m.Letters(boom, new(s * .225f, .66f, 3.35f), Quaternion.Euler(0, s * 90, 0) * Quaternion.Euler(0, 0, s * 9), "CAT", .32f, Dark);
            }
            m.Rod(boom, new(.24f, .62f, 2.05f), new(.33f, .6f, 2.05f), .15f, Dark); m.Rod(boom, new(.28f, .6f, 2.05f), new(.28f, .58f, 2.14f), .14f, Color.white);

            // Stick, along z to the bucket's pin; its tail behind the boom takes the cylinder
            m.Girder(stick, Yellow, 0, new(-.82f, .22f, .42f, .13f), new(-.45f, .0f, .48f, .16f), new(.1f, -.2f, .46f, .17f), new(.6f, -.17f, .38f, .165f), new(Stick - .5f, -.12f, .17f, .15f), new(Stick + .12f, -.11f, .11f, .15f));
            m.Rod(stick, new(-.24f, 0, 0), new(.24f, 0, 0), .22f, Steel); m.Rod(stick, new(-.2f, .32f, -.72f), new(.2f, .32f, -.72f), .13f, Steel); m.Cheek(stick, Ochre, 0, .1f, new(.12f, .4f), new(.55f, .36f), new(.42f, .62f), new(.26f, .62f)); m.Rod(stick, new(-.15f, .54f, .34f), new(.15f, .54f, .34f), .11f, Steel);
            m.Rod(stick, new(-.34f, 0, Stick), new(.34f, 0, Stick), .13f, Steel); m.Rod(stick, new(-.21f, .03f, Stick - .44f), new(.21f, .03f, Stick - .44f), .1f, Steel);

            // Bucket: a shell of plates, ears for the pins, cutters and five teeth
            var b = bucket; for (int i = 0; i + 1 < Shape.Length; i++) { Vector3 p = new(0, Shape[i].y, Shape[i].x), q = new(0, Shape[i + 1].y, Shape[i + 1].x); m.Box(b, (p + q) / 2, new(BucketWidth + .05f, .035f, (q - p).magnitude + .03f), i == 0 ? Worn : Ochre, Quaternion.LookRotation(q - p, Vector3.Cross(q - p, Vector3.right))); }
            foreach (int s in new[] { -1, 1 })
            {
                float x = s * (BucketWidth / 2 + .01f); m.Cheek(b, Ochre, x, .016f, new(Tip - .04f, 0), new(1.2f, .66f), new(.78f, .86f), new(.27f, .62f), new(.12f, .04f)); m.Box(b, new(x, .02f, .84f), new(.05f, .07f, 1.36f), Worn);
                m.Cheek(b, Worn, x + s * .012f, .016f, new(Tip, -.02f), new(1.24f, .3f), new(1.12f, .26f), new(1.2f, -.02f)); m.Cheek(b, Yellow, s * .24f, .03f, new(-.12f, -.1f), new(.42f, .02f), new(.5f, .72f), new(.14f, .58f), new(-.1f, .46f), new(-.16f, .1f));
            }
            for (int i = 0; i < 3; i++) m.Box(b, new((i - 1) * .48f, .785f, 1.0f), new(.1f, .05f, .42f), Worn, Quaternion.Euler(25, 0, 0));
            for (int i = 0; i < 5; i++) { float x = (i - 2) * .275f; m.Girder(b, Worn, x, new(Tip - .2f, -.05f, .2f, .062f), new(Tip + .04f, -.03f, .09f, .058f), new(Tip + .24f, .0f, .03f, .036f)); }
            m.Rod(b, new(-.3f, .36f, -.02f), new(.3f, .36f, -.02f), .11f, Steel);
            m.Weld(boom); m.Weld(stick); m.Weld(b);

            foreach (int s in new[] { -1, 1 }) { m.Box(rocker, new(s * .19f, 0, .3f), new(.05f, .12f, .68f), Ochre); m.Box(link, new(s * .12f, 0, .25f), new(.07f, .13f, .6f), Ochre); } m.Rod(rocker, new(-.24f, 0, .6f), new(.24f, 0, .6f), .1f, Steel); m.Weld(rocker); m.Weld(link);
            for (int i = 0; i < 2; i++) { boomBarrel[i] = m.Rod(t, Vector3.zero, Vector3.up, .19f, Yellow); boomRod[i] = m.Rod(t, Vector3.zero, Vector3.up, .085f, Chrome); }
            stickBarrel = m.Rod(t, Vector3.zero, Vector3.up, .2f, Yellow); stickRod = m.Rod(t, Vector3.zero, Vector3.up, .095f, Chrome); bucketBarrel = m.Rod(t, Vector3.zero, Vector3.up, .17f, Yellow); bucketRod = m.Rod(t, Vector3.zero, Vector3.up, .08f, Chrome);
            foreach (var r in new[] { boomBarrel[0], boomBarrel[1], stickBarrel, bucketBarrel }) Look(r.GetComponent<MeshRenderer>(), "_Clean");
            foreach (var root in new[] { boom, stick, rocker, link }) foreach (var r in root.GetComponentsInChildren<MeshRenderer>()) Look(r, "_Clean");
            Animate();
        }
        static void Look(MeshRenderer r, string what) { var block = new MaterialPropertyBlock(); block.SetFloat(what, 1); r.SetPropertyBlock(block); }

        void Animate()
        {
            house.localRotation = now.house; boom.SetLocalPositionAndRotation(now.foot, now.boom); stick.SetLocalPositionAndRotation(now.tip, now.stick); bucket.SetLocalPositionAndRotation(now.pin, now.bucket);
            static void Ram(Transform barrel, Transform rod, Vector3 a, Vector3 b, float length, float thick, float thin) { var d = (b - a).normalized; float full = (b - a).magnitude; var end = a + d * Mathf.Min(length, full - .08f); MachineParts.Between(barrel, a, end, thick); MachineParts.Between(rod, end - d * .05f, b, thin); }
            Vector3 B(float x, float y, float z) => now.foot + now.boom * new Vector3(x, y, z); Vector3 S(float x, float y, float z) => now.tip + now.stick * new Vector3(x, y, z);
            for (int i = 0; i < 2; i++) { float x = i * 2 - 1; Ram(boomBarrel[i], boomRod[i], now.house * new Vector3(x * .31f, 1.3f, 1.02f), B(x * .31f, .5f, 2.38f), 1.5f, .19f, .085f); }
            Ram(stickBarrel, stickRod, B(0, 1.27f, 2.65f), S(0, .32f, -.72f), 1.8f, .2f, .095f);
            // The bucket's cylinder pushes a rocker on the stick, and a link from there turns the bucket
            Vector2 pivot = new(Stick - .44f, .03f), ear = new(Stick, 0); var back = Raised(-angle.w) * new Vector3(0, .36f, -.02f); ear += new Vector2(back.z, back.y);
            const float Arm = .6f, Bar = .55f; var gap = ear - pivot; float d = Mathf.Clamp(gap.magnitude, .08f, Arm + Bar - .01f), along = (Arm * Arm - Bar * Bar + d * d) / (2 * d), off = Mathf.Sqrt(Mathf.Max(Arm * Arm - along * along, 0)); var dir = gap.normalized; var joint = pivot + dir * along + new Vector2(-dir.y, dir.x) * off;
            void Set(Transform p, Vector2 a, Vector2 b) => p.SetLocalPositionAndRotation(S(0, a.y, a.x), now.stick * Quaternion.LookRotation(new Vector3(0, b.y - a.y, b.x - a.x), Vector3.up));
            Set(rocker, pivot, joint); Set(link, joint, ear); Ram(bucketBarrel, bucketRod, S(0, .54f, .34f), S(0, joint.y, joint.x), 1.3f, .17f, .08f);
            rolledL += BeltL * Time.deltaTime; rolledR += BeltR * Time.deltaTime; belt.Roll(rolledL, rolledR);
        }
    }
}
