using System.Linq;
using UnityEngine;

namespace CedarRally
{
    /// <summary>The data center's signs of life: lit windows, lamps, a sign and turning fans. Dark in the campaign until Penford has fallen.
    /// CampaignSite puts this on the building. Coordinates are those of downtown-walk/datacenter_staging/build.py (x east, y north, z up).</summary>
    public sealed class DataCenter : MonoBehaviour
    {
        public Vector3 at;
        public float yaw;

        static readonly Vector2[] Walls = { new(-26, 0), new(-7, -24), new(-1, -19), new(25, 1), new(6, 25) };
        static readonly Color Window = new(1f, .86f, .5f), Letters = new(.45f, .95f, 1f), Lamp = new(1f, .95f, .65f), Unlit = new(.05f, .06f, .07f);

        AlliantTower.BreakableBuilding building;
        Transform root;
        readonly System.Collections.Generic.List<Transform> rotors = new();
        Material window, letters, lamp;
        public bool Lit { get; private set; }

        void Start()
        {
            building = GetComponent<AlliantTower.BreakableBuilding>();
            root = new GameObject("Data center lights").transform;
            root.SetPositionAndRotation(at, Quaternion.Euler(0, yaw, 0));
            window = Ink(Window);
            letters = Ink(Letters);
            lamp = Ink(Lamp);
            if (building.details)
            {
                var mats = building.details.sharedMaterials;
                for (int i = 0; i < mats.Length; i++) if (mats[i] && mats[i].name.StartsWith("DC_Light")) mats[i] = lamp;
                building.details.sharedMaterials = mats;
            }
            // Windows up the stair bay of every long wall
            for (int i = 0; i < Walls.Length; i++)
            {
                Vector2 a = Walls[i], b = Walls[(i + 1) % Walls.Length], along = b - a;
                float length = along.magnitude;
                if (length < 9) continue;
                along /= length;
                Vector2 outward = new(along.y, -along.x);
                int bays = Mathf.RoundToInt(length / 5), door = i is 0 or 3 ? 1 : bays - 2;
                float middle = (door + .5f) * length / bays;
                for (int j = 0; j < 3; j++)
                    foreach (int side in new[] { -1, 1 })                          // two panes, the mullion between them
                        Box(window, a + along * (middle + side * .57f) + outward * .345f, 5.18f + j * 3.58f + 1.2f, along, 1.02f, 2.3f, .02f);
                // The sign, over the door that faces the casino
                if (i == 0) Sign(a + along * (length * .62f) + outward * .5f, along, "DATA CENTER");
            }
            // Fans on the coolers
            float turn = Mathf.Atan2(25, 32);
            var blade = Ink(new Color(.62f, .68f, .72f));
            foreach (float y in new[] { -11.5f, -4.5f, 2.5f, 9.5f })
                foreach (float x in new[] { -14f, -5f, 4f })
                    foreach (float dx in new[] { -1.78f, 1.78f })
                    {
                        var p = new Vector2((x + dx) * Mathf.Cos(turn) - y * Mathf.Sin(turn), (x + dx) * Mathf.Sin(turn) + y * Mathf.Cos(turn));
                        var rotor = new GameObject("Fan").transform;
                        rotor.SetParent(root, false);
                        rotor.localPosition = new Vector3(p.x, 17 + 2.98f, p.y);
                        for (int k = 0; k < 3; k++)
                        {
                            var bar = Cube(blade, rotor);
                            bar.localRotation = Quaternion.Euler(0, k * 60, 0);
                            bar.localScale = new Vector3(2.5f, .04f, .24f);
                        }
                        rotors.Add(rotor);
                    }
            Show(Campaign.Powered);
        }

        // Unlit, and drawn with the solid things: this shader writes no depth, so what stands behind it must be solid
        static Material Ink(Color c) => new(Shader.Find("Sprites/Default")) { color = c };

        static Transform Cube(Material ink, Transform parent)
        {
            var go = GameObject.CreatePrimitive(PrimitiveType.Cube);
            DestroyImmediate(go.GetComponent<Collider>());
            var skin = go.GetComponent<MeshRenderer>();
            skin.sharedMaterial = ink;
            skin.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
            go.transform.SetParent(parent, false);
            return go.transform;
        }

        void Box(Material ink, Vector2 where, float height, Vector2 along, float wide, float high, float thick)
        {
            var t = Cube(ink, root);
            t.localPosition = new Vector3(where.x, height, where.y);
            t.localRotation = Quaternion.LookRotation(new Vector3(along.y, 0, -along.x));
            t.localScale = new Vector3(wide, high, thick);
        }

        // Block letters, five by seven
        void Sign(Vector2 middle, Vector2 along, string text)
        {
            const float Dot = .24f;
            float wide = text.Length * 6 * Dot;
            Vector2 outward = new(along.y, -along.x);
            Box(new Material(Shader.Find("Standard")) { color = Unlit }, middle, 14.6f, along, wide + .6f, 7 * Dot + .6f, .06f);
            for (int c = 0; c < text.Length; c++)
            {
                string rows = text[c] switch
                {
                    'D' => "11110100011000110001100011000111110", 'A' => "01110100011000111111100011000110001",
                    'T' => "11111001000010000100001000010000100", 'C' => "01111100001000010000100001000001111",
                    'E' => "11111100001000011110100001000011111", 'N' => "10001110011010110011100011000110001",
                    'R' => "11110100011000111110101001001010001", _ => null,
                };
                if (rows == null) continue;
                for (int i = 0; i < 35; i++)
                    if (rows[i] == '1') Box(letters, middle + along * (-wide / 2 + (c * 6 + i % 5 + .5f) * Dot) + outward * .06f, 14.6f + (3 - i / 5) * Dot, along, Dot, Dot, .03f);
            }
        }

        void Show(bool lit)
        {
            Lit = lit;
            window.color = lit ? Window : Unlit;
            letters.color = lit ? Letters : Unlit * 1.6f;
            lamp.color = lit ? Lamp : Unlit * 2;
        }

        void Update()
        {
            if (!root) return;
            // Once it has been hit the pieces stand for it
            bool whole = building && !building.Started && !building.Collapsed;
            if (root.gameObject.activeSelf != whole) root.gameObject.SetActive(whole);
            if (Lit != Campaign.Powered) Show(Campaign.Powered);
            if (Lit && whole) foreach (var r in rotors) r.Rotate(0, 420 * Time.deltaTime, 0, Space.Self);
        }

        void OnDestroy() { if (root) Destroy(root.gameObject); }
    }
}
