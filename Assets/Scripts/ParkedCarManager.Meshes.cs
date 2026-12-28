using System.Collections.Generic;
using CedarRally;
using UnityEngine;

namespace AlliantTower
{
    public partial class ParkedCarManager
    {
        public enum DriveLayout : byte { Fwd, Rwd, Awd }

        public struct CarSpec
        {
            public string Name;
            public float Width;
            public float Length;
            public float Height;
            public float Mass;
            public float SpeedCost;
            public Color[] Palette;

            // Drivable vehicle parameters (matching build_parked_cars_blender.py)
            public bool Drivable;
            public float HalfTrack;
            public float FrontAxleZ;
            public float RearAxleZ;
            public float WheelRadius;
            public DriveLayout Layout;
            public CarAudio.EngineVoice Voice;
            public float MaxTorqueNm;
            public float RpmLimit;
            public float TopSpeedMs;
            public float PowerScale;
            public float RideFreqHz;
            public float CogHeight;
            public float DragCoeff;
            public float CabinZCenter;
            public float CabinZLength;
        }

        public static int ModelCount => Specs.Length;
        public static ref readonly CarSpec GetSpec(int modelId) => ref Specs[Mathf.Clamp(modelId, 0, Specs.Length - 1)];

        // Shared curated Midwest factory paint palettes
        static readonly Color PearlWhite  = new Color(0.91f, 0.91f, 0.89f);
        static readonly Color SilverMet   = new Color(0.68f, 0.70f, 0.73f);
        static readonly Color Graphite    = new Color(0.28f, 0.30f, 0.33f);
        static readonly Color ObsidianBlk = new Color(0.10f, 0.11f, 0.12f);
        static readonly Color DeepNavy    = new Color(0.10f, 0.18f, 0.34f);
        static readonly Color SlateBlue   = new Color(0.27f, 0.38f, 0.49f);
        static readonly Color CardinalRed = new Color(0.68f, 0.11f, 0.12f);
        static readonly Color Burgundy    = new Color(0.38f, 0.10f, 0.14f);
        static readonly Color ForestGrn   = new Color(0.12f, 0.28f, 0.19f);
        static readonly Color SandBeige   = new Color(0.73f, 0.67f, 0.56f);
        static readonly Color BurntOrange = new Color(0.78f, 0.33f, 0.09f);
        static readonly Color GrabberBlue = new Color(0.16f, 0.44f, 0.78f);
        static readonly Color TaxiYellow  = new Color(0.88f, 0.72f, 0.14f);
        static readonly Color FleetWhite  = new Color(0.92f, 0.92f, 0.90f);
        static readonly Color OliveKhaki  = new Color(0.38f, 0.40f, 0.28f);
        static readonly Color TealMet     = new Color(0.14f, 0.42f, 0.44f);
        static readonly Color Bronze      = new Color(0.45f, 0.34f, 0.25f);

        static readonly Color[] ConsumerPalette =
        {
            PearlWhite, SilverMet, Graphite, ObsidianBlk, DeepNavy, SlateBlue,
            CardinalRed, Burgundy, ForestGrn, SandBeige
        };

        static readonly Color[] TruckPalette =
        {
            PearlWhite, ObsidianBlk, SilverMet, Graphite, CardinalRed, DeepNavy,
            ForestGrn, Bronze, SlateBlue, Burgundy
        };

        static readonly Color[] MusclePalette =
        {
            CardinalRed, ObsidianBlk, GrabberBlue, PearlWhite, BurntOrange,
            SilverMet, Graphite, DeepNavy, Burgundy, TaxiYellow
        };

        static readonly Color[] OffRoadPalette =
        {
            ObsidianBlk, PearlWhite, OliveKhaki, CardinalRed, BurntOrange,
            SlateBlue, ForestGrn, SilverMet, SandBeige, GrabberBlue
        };

        static readonly Color[] FleetPalette =
        {
            FleetWhite, FleetWhite, FleetWhite, FleetWhite, SilverMet,
            DeepNavy, CardinalRed, Graphite
        };

        static readonly Color[] BoxTruckPalette =
        {
            FleetWhite, FleetWhite, FleetWhite, FleetWhite, SilverMet,
            new Color(0.92f, 0.89f, 0.80f), TaxiYellow, DeepNavy
        };

        static readonly Color[] EvPalette =
        {
            PearlWhite, ObsidianBlk, DeepNavy, SilverMet, CardinalRed, Graphite, SlateBlue
        };

        static readonly Color[] PolicePalette =
        {
            new Color(0.09f, 0.10f, 0.12f)
        };

        // 15 real-world-inspired vehicle specs matching generate_parked_cars.py & build_parked_cars_blender.py
        static readonly CarSpec[] Specs =
        {
            new CarSpec { Name = "Midsize Sedan",         Width = 1.84f, Length = 4.86f, Height = 1.44f, Mass = 1520f, SpeedCost = 4.2f, Palette = ConsumerPalette,
                Drivable = true,  HalfTrack = 0.80f, FrontAxleZ = 1.42f, RearAxleZ = -1.40f, WheelRadius = 0.33f, Layout = DriveLayout.Fwd, Voice = CarAudio.EngineVoice.StreetSedan,
                MaxTorqueNm = 240f, RpmLimit = 6500f, TopSpeedMs = 51.5f, PowerScale = 1.0f, RideFreqHz = 1.55f, CogHeight = 0.08f, DragCoeff = 0.33f },
            new CarSpec { Name = "Compact Hatchback",     Width = 1.79f, Length = 4.28f, Height = 1.46f, Mass = 1340f, SpeedCost = 3.8f, Palette = ConsumerPalette,
                Drivable = true,  HalfTrack = 0.78f, FrontAxleZ = 1.30f, RearAxleZ = -1.30f, WheelRadius = 0.32f, Layout = DriveLayout.Fwd, Voice = CarAudio.EngineVoice.StreetSedan,
                MaxTorqueNm = 210f, RpmLimit = 6800f, TopSpeedMs = 49.0f, PowerScale = 1.0f, RideFreqHz = 1.65f, CogHeight = 0.08f, DragCoeff = 0.34f },
            new CarSpec { Name = "Full-Size Pickup",      Width = 2.03f, Length = 5.88f, Height = 1.92f, Mass = 2350f, SpeedCost = 6.0f, Palette = TruckPalette,
                Drivable = true,  HalfTrack = 0.88f, FrontAxleZ = 1.92f, RearAxleZ = -1.86f, WheelRadius = 0.41f, Layout = DriveLayout.Rwd, Voice = CarAudio.EngineVoice.TruckV8,
                MaxTorqueNm = 540f, RpmLimit = 5600f, TopSpeedMs = 46.0f, PowerScale = 1.0f, RideFreqHz = 1.35f, CogHeight = 0.14f, DragCoeff = 0.44f,
                CabinZCenter = 0.45f, CabinZLength = 2.06f },
            new CarSpec { Name = "Compact Crossover",     Width = 1.85f, Length = 4.60f, Height = 1.66f, Mass = 1680f, SpeedCost = 4.6f, Palette = ConsumerPalette,
                Drivable = false, HalfTrack = 0.81f, FrontAxleZ = 1.38f, RearAxleZ = -1.36f, WheelRadius = 0.36f, Layout = DriveLayout.Awd, Voice = CarAudio.EngineVoice.StreetSedan,
                MaxTorqueNm = 260f, RpmLimit = 6400f, TopSpeedMs = 48.0f, PowerScale = 1.0f, RideFreqHz = 1.48f, CogHeight = 0.11f, DragCoeff = 0.37f },
            new CarSpec { Name = "Midsize Family SUV",    Width = 2.02f, Length = 5.15f, Height = 1.86f, Mass = 2250f, SpeedCost = 5.8f, Palette = TruckPalette,
                Drivable = false, HalfTrack = 0.88f, FrontAxleZ = 1.62f, RearAxleZ = -1.58f, WheelRadius = 0.39f, Layout = DriveLayout.Awd, Voice = CarAudio.EngineVoice.StreetSedan,
                MaxTorqueNm = 420f, RpmLimit = 6000f, TopSpeedMs = 47.0f, PowerScale = 1.0f, RideFreqHz = 1.38f, CogHeight = 0.13f, DragCoeff = 0.41f },
            new CarSpec { Name = "Off-Road 4x4",          Width = 1.88f, Length = 4.78f, Height = 1.88f, Mass = 2050f, SpeedCost = 5.4f, Palette = OffRoadPalette,
                Drivable = false, HalfTrack = 0.85f, FrontAxleZ = 1.46f, RearAxleZ = -1.44f, WheelRadius = 0.42f, Layout = DriveLayout.Awd, Voice = CarAudio.EngineVoice.TruckDiesel,
                MaxTorqueNm = 380f, RpmLimit = 6000f, TopSpeedMs = 44.0f, PowerScale = 1.0f, RideFreqHz = 1.32f, CogHeight = 0.14f, DragCoeff = 0.48f },
            new CarSpec { Name = "Minivan",               Width = 1.99f, Length = 5.18f, Height = 1.76f, Mass = 2080f, SpeedCost = 5.5f, Palette = ConsumerPalette,
                Drivable = false, HalfTrack = 0.86f, FrontAxleZ = 1.66f, RearAxleZ = -1.52f, WheelRadius = 0.34f, Layout = DriveLayout.Fwd, Voice = CarAudio.EngineVoice.StreetSedan,
                MaxTorqueNm = 330f, RpmLimit = 6200f, TopSpeedMs = 45.0f, PowerScale = 1.0f, RideFreqHz = 1.36f, CogHeight = 0.12f, DragCoeff = 0.36f },
            new CarSpec { Name = "Muscle Coupe",          Width = 1.91f, Length = 4.78f, Height = 1.38f, Mass = 1690f, SpeedCost = 4.6f, Palette = MusclePalette,
                Drivable = false, HalfTrack = 0.84f, FrontAxleZ = 1.40f, RearAxleZ = -1.36f, WheelRadius = 0.34f, Layout = DriveLayout.Rwd, Voice = CarAudio.EngineVoice.MuscleV8,
                MaxTorqueNm = 580f, RpmLimit = 7000f, TopSpeedMs = 66.0f, PowerScale = 1.0f, RideFreqHz = 1.78f, CogHeight = 0.05f, DragCoeff = 0.35f },
            new CarSpec { Name = "Sports Wagon",          Width = 1.86f, Length = 4.85f, Height = 1.62f, Mass = 1650f, SpeedCost = 4.5f, Palette = new[] { ForestGrn, SlateBlue, PearlWhite, SilverMet, Graphite, OliveKhaki, TealMet, Burgundy },
                Drivable = false, HalfTrack = 0.81f, FrontAxleZ = 1.42f, RearAxleZ = -1.38f, WheelRadius = 0.34f, Layout = DriveLayout.Awd, Voice = CarAudio.EngineVoice.StreetSedan,
                MaxTorqueNm = 340f, RpmLimit = 6800f, TopSpeedMs = 54.0f, PowerScale = 1.0f, RideFreqHz = 1.58f, CogHeight = 0.09f, DragCoeff = 0.35f },
            new CarSpec { Name = "Cargo Work Van",        Width = 2.06f, Length = 5.55f, Height = 2.28f, Mass = 2650f, SpeedCost = 6.4f, Palette = FleetPalette,
                Drivable = false, HalfTrack = 0.89f, FrontAxleZ = 1.82f, RearAxleZ = -1.66f, WheelRadius = 0.39f, Layout = DriveLayout.Rwd, Voice = CarAudio.EngineVoice.TruckDiesel,
                MaxTorqueNm = 460f, RpmLimit = 5200f, TopSpeedMs = 40.0f, PowerScale = 1.0f, RideFreqHz = 1.30f, CogHeight = 0.16f, DragCoeff = 0.48f },
            new CarSpec { Name = "Utility Service Truck", Width = 2.12f, Length = 6.10f, Height = 2.15f, Mass = 3100f, SpeedCost = 7.0f, Palette = FleetPalette,
                Drivable = false, HalfTrack = 0.92f, FrontAxleZ = 2.04f, RearAxleZ = -1.86f, WheelRadius = 0.42f, Layout = DriveLayout.Rwd, Voice = CarAudio.EngineVoice.TruckDiesel,
                MaxTorqueNm = 620f, RpmLimit = 4500f, TopSpeedMs = 38.0f, PowerScale = 1.0f, RideFreqHz = 1.28f, CogHeight = 0.16f, DragCoeff = 0.52f,
                CabinZCenter = 1.02f, CabinZLength = 1.54f },
            new CarSpec { Name = "Classic 80s Squarebody",Width = 1.98f, Length = 5.35f, Height = 1.80f, Mass = 2100f, SpeedCost = 5.6f, Palette = new[] { CardinalRed, DeepNavy, SandBeige, ForestGrn, BurntOrange, PearlWhite, TealMet, SilverMet },
                Drivable = false, HalfTrack = 0.86f, FrontAxleZ = 1.72f, RearAxleZ = -1.66f, WheelRadius = 0.39f, Layout = DriveLayout.Rwd, Voice = CarAudio.EngineVoice.MuscleV8,
                MaxTorqueNm = 430f, RpmLimit = 5000f, TopSpeedMs = 41.0f, PowerScale = 1.0f, RideFreqHz = 1.24f, CogHeight = 0.14f, DragCoeff = 0.47f,
                CabinZCenter = 0.39f, CabinZLength = 1.14f },
            new CarSpec { Name = "CRPD Police Cruiser",   Width = 2.02f, Length = 5.05f, Height = 1.84f, Mass = 2280f, SpeedCost = 5.9f, Palette = PolicePalette,
                Drivable = false, HalfTrack = 0.88f, FrontAxleZ = 1.58f, RearAxleZ = -1.56f, WheelRadius = 0.38f, Layout = DriveLayout.Awd, Voice = CarAudio.EngineVoice.MuscleV8,
                MaxTorqueNm = 540f, RpmLimit = 6600f, TopSpeedMs = 60.0f, PowerScale = 1.0f, RideFreqHz = 1.75f, CogHeight = 0.10f, DragCoeff = 0.39f },
            new CarSpec { Name = "Box Delivery Truck",    Width = 2.38f, Length = 6.75f, Height = 3.15f, Mass = 4200f, SpeedCost = 7.5f, Palette = BoxTruckPalette,
                Drivable = false, HalfTrack = 0.96f, FrontAxleZ = 2.26f, RearAxleZ = -1.82f, WheelRadius = 0.45f, Layout = DriveLayout.Rwd, Voice = CarAudio.EngineVoice.TruckDiesel,
                MaxTorqueNm = 780f, RpmLimit = 3600f, TopSpeedMs = 32.0f, PowerScale = 1.0f, RideFreqHz = 1.20f, CogHeight = 0.22f, DragCoeff = 0.62f,
                CabinZCenter = -0.10f, CabinZLength = 6.20f },
            new CarSpec { Name = "Compact EV Sedan",      Width = 1.85f, Length = 4.70f, Height = 1.44f, Mass = 1780f, SpeedCost = 4.8f, Palette = EvPalette,
                Drivable = false, HalfTrack = 0.81f, FrontAxleZ = 1.40f, RearAxleZ = -1.36f, WheelRadius = 0.33f, Layout = DriveLayout.Awd, Voice = CarAudio.EngineVoice.ElectricEV,
                MaxTorqueNm = 520f, RpmLimit = 12000f, TopSpeedMs = 58.0f, PowerScale = 1.0f, RideFreqHz = 1.65f, CogHeight = 0.02f, DragCoeff = 0.26f },
            new CarSpec { Name = "Subaru Legacy",         Width = 1.84f, Length = 4.78f, Height = 1.46f, Mass = 1580f, SpeedCost = 4.4f, Palette = new[] { ForestGrn, SlateBlue, PearlWhite, SilverMet, Graphite, Burgundy },
                Drivable = false, HalfTrack = 0.82f, FrontAxleZ = 1.42f, RearAxleZ = -1.36f, WheelRadius = 0.33f, Layout = DriveLayout.Awd, Voice = CarAudio.EngineVoice.StreetSedan,
                MaxTorqueNm = 340f, RpmLimit = 6800f, TopSpeedMs = 56.0f, PowerScale = 1.0f, RideFreqHz = 1.72f, CogHeight = 0.04f, DragCoeff = 0.32f },
        };

        // Shared trim colors
        static readonly Color TireBlk    = new Color(0.08f, 0.08f, 0.09f);
        static readonly Color ArchDark   = new Color(0.05f, 0.05f, 0.06f);
        static readonly Color AlloySilv  = new Color(0.76f, 0.78f, 0.81f);
        static readonly Color ChromeCol  = new Color(0.86f, 0.88f, 0.90f);
        static readonly Color TrimChar   = new Color(0.14f, 0.15f, 0.17f);
        static readonly Color GlassDark  = new Color(0.10f, 0.14f, 0.18f);
        static readonly Color GlassBlue  = new Color(0.13f, 0.19f, 0.25f);
        static readonly Color Headlight  = new Color(0.96f, 0.95f, 0.86f);
        static readonly Color Taillight  = new Color(0.84f, 0.09f, 0.09f);
        static readonly Color AmberCol   = new Color(0.96f, 0.56f, 0.08f);
        static readonly Color IowaPlate  = new Color(0.88f, 0.92f, 0.96f);
        static readonly Color BedLiner   = new Color(0.12f, 0.12f, 0.13f);
        static readonly Color CrpdWhite  = new Color(0.94f, 0.95f, 0.96f);
        static readonly Color LedRed     = new Color(0.94f, 0.12f, 0.14f);
        static readonly Color LedBlue    = new Color(0.12f, 0.36f, 0.96f);
        static readonly Color LadderOrg  = new Color(0.95f, 0.42f, 0.08f);
        static readonly Color BoxWhite   = new Color(0.91f, 0.91f, 0.89f);

        // Paint vertical shading so instanced _Color stays rich and natural
        static readonly Color PaintTop   = new Color(1.03f, 1.03f, 1.03f);
        static readonly Color PaintMid   = new Color(0.96f, 0.96f, 0.96f);
        static readonly Color PaintLow   = new Color(0.82f, 0.82f, 0.84f);

        class CarMB
        {
            readonly List<Vector3> V = new List<Vector3>(256);
            readonly List<Vector3> N = new List<Vector3>(256);
            readonly List<Vector2> UV = new List<Vector2>(256);
            readonly List<Color> C = new List<Color>(256);
            readonly List<int> T = new List<int>(512);

            public void AddQuad(Vector3 a, Vector3 b, Vector3 c, Vector3 d, Vector3 nrm, Color col)
            {
                int i = V.Count;
                V.Add(a); V.Add(b); V.Add(c); V.Add(d);
                N.Add(nrm); N.Add(nrm); N.Add(nrm); N.Add(nrm);
                UV.Add(Vector2.zero); UV.Add(Vector2.zero); UV.Add(Vector2.zero); UV.Add(Vector2.zero);
                C.Add(col); C.Add(col); C.Add(col); C.Add(col);
                T.Add(i); T.Add(i + 1); T.Add(i + 2);
                T.Add(i); T.Add(i + 2); T.Add(i + 3);
            }

            public void AddBox(Vector3 center, Vector3 size, Color col)
            {
                Vector3 h = size * 0.5f;
                Vector3[] p =
                {
                    center + new Vector3(-h.x, -h.y, -h.z), center + new Vector3( h.x, -h.y, -h.z),
                    center + new Vector3( h.x,  h.y, -h.z), center + new Vector3(-h.x,  h.y, -h.z),
                    center + new Vector3(-h.x, -h.y,  h.z), center + new Vector3( h.x, -h.y,  h.z),
                    center + new Vector3( h.x,  h.y,  h.z), center + new Vector3(-h.x,  h.y,  h.z),
                };
                AddQuad(p[0], p[3], p[2], p[1], Vector3.back,    col * 0.92f);
                AddQuad(p[5], p[6], p[7], p[4], Vector3.forward, col);
                AddQuad(p[4], p[7], p[3], p[0], Vector3.left,    col * 0.90f);
                AddQuad(p[1], p[2], p[6], p[5], Vector3.right,   col * 0.96f);
                AddQuad(p[3], p[7], p[6], p[2], Vector3.up,      col * 1.04f);
                AddQuad(p[4], p[0], p[1], p[5], Vector3.down,    col * 0.72f);
            }

            // Tapered/sloped 8-corner prism with exact CW outward winding (Unity LH coords)
            // b00=(-x,y0,-z), b10=(+x,y0,-z), b11=(+x,y0,+z), b01=(-x,y0,+z)
            // t00=(-x,y1,-z), t10=(+x,y1,-z), t11=(+x,y1,+z), t01=(-x,y1,+z)
            public void AddSlopedPrism(
                Vector3 b00, Vector3 b10, Vector3 b11, Vector3 b01,
                Vector3 t00, Vector3 t10, Vector3 t11, Vector3 t01,
                Color botCol, Color topCol)
            {
                void Face(Vector3 a, Vector3 b, Vector3 c, Vector3 d, Color col)
                {
                    Vector3 n = Vector3.Cross(b - a, c - a);
                    n = n.sqrMagnitude > 1e-8f ? n.normalized : Vector3.up;
                    AddQuad(a, b, c, d, n, col);
                }
                Color mid = Color.Lerp(botCol, topCol, 0.5f);
                Face(b00, t00, t10, b10, mid * 0.93f); // rear (-Z)
                Face(b11, t11, t01, b01, mid);         // front (+Z)
                Face(b01, t01, t00, b00, mid * 0.91f); // left (-X)
                Face(b10, t10, t11, b11, mid * 0.96f); // right (+X)
                Face(t00, t01, t11, t10, topCol);      // top (+Y)
                Face(b01, b00, b10, b11, botCol * 0.72f); // bottom (-Y)
            }

            public void AddSymPrism(float y0, float y1, float hwB, float hwT, float zRearB, float zFrontB, float zRearT, float zFrontT, Color botCol, Color topCol)
            {
                AddSlopedPrism(
                    new Vector3(-hwB, y0, zRearB),  new Vector3(hwB, y0, zRearB),
                    new Vector3( hwB, y0, zFrontB), new Vector3(-hwB, y0, zFrontB),
                    new Vector3(-hwT, y1, zRearT),  new Vector3(hwT, y1, zRearT),
                    new Vector3( hwT, y1, zFrontT), new Vector3(-hwT, y1, zFrontT),
                    botCol, topCol);
            }

            public void AddCyl(Vector3 a, Vector3 b, float r0, float r1, int segs, Color c0, Color c1, bool capTop = true, bool capBot = false)
            {
                Vector3 axis = b - a;
                float len = axis.magnitude;
                if (len < 1e-4f) return;
                Vector3 up = axis / len;
                Vector3 refV = Mathf.Abs(up.y) > 0.9f ? Vector3.right : Vector3.up;
                Vector3 right = Vector3.Cross(up, refV).normalized;
                Vector3 fwd = Vector3.Cross(right, up).normalized;

                int baseIdx = V.Count;
                for (int i = 0; i < segs; i++)
                {
                    float ang = (i / (float)segs) * Mathf.PI * 2f;
                    Vector3 d = right * Mathf.Cos(ang) + fwd * Mathf.Sin(ang);
                    V.Add(a + d * r0); N.Add(d); UV.Add(Vector2.zero); C.Add(c0);
                    V.Add(b + d * r1); N.Add(d); UV.Add(Vector2.zero); C.Add(c1);
                }
                for (int i = 0; i < segs; i++)
                {
                    int n = (i + 1) % segs;
                    int i0 = baseIdx + i * 2, i1 = baseIdx + n * 2;
                    T.Add(i0); T.Add(i0 + 1); T.Add(i1 + 1);
                    T.Add(i0); T.Add(i1 + 1); T.Add(i1);
                }
                if (capTop && r1 > 0.002f)
                {
                    int tc = V.Count;
                    V.Add(b); N.Add(up); UV.Add(Vector2.zero); C.Add(c1);
                    for (int i = 0; i < segs; i++)
                    {
                        float ang = (i / (float)segs) * Mathf.PI * 2f;
                        Vector3 d = right * Mathf.Cos(ang) + fwd * Mathf.Sin(ang);
                        V.Add(b + d * r1); N.Add(up); UV.Add(Vector2.zero); C.Add(c1);
                    }
                    for (int i = 0; i < segs; i++)
                    {
                        int n = (i + 1) % segs;
                        T.Add(tc); T.Add(tc + 1 + n); T.Add(tc + 1 + i);
                    }
                }
                if (capBot && r0 > 0.002f)
                {
                    int bc = V.Count;
                    V.Add(a); N.Add(-up); UV.Add(Vector2.zero); C.Add(c0);
                    for (int i = 0; i < segs; i++)
                    {
                        float ang = (i / (float)segs) * Mathf.PI * 2f;
                        Vector3 d = right * Mathf.Cos(ang) + fwd * Mathf.Sin(ang);
                        V.Add(a + d * r0); N.Add(-up); UV.Add(Vector2.zero); C.Add(c0);
                    }
                    for (int i = 0; i < segs; i++)
                    {
                        int n = (i + 1) % segs;
                        T.Add(bc); T.Add(bc + 1 + i); T.Add(bc + 1 + n);
                    }
                }
            }

            public Mesh ToMesh(string name)
            {
                var m = new Mesh { name = name };
                m.SetVertices(V);
                m.SetNormals(N);
                m.SetUVs(0, UV);
                m.SetColors(C);
                m.SetTriangles(T, 0);
                m.RecalculateBounds();
                return m;
            }
        }

        static void AddWheelSet(CarMB trim, float halfTrack, float zFront, float zRear, float r, float w)
        {
            float hw = w * 0.5f;
            float[] zs = { zFront, zRear };
            foreach (float z in zs)
            {
                // Left wheel (outer face at -X)
                trim.AddCyl(new Vector3(-halfTrack - hw, r, z), new Vector3(-halfTrack + hw, r, z), r, r, 12, TireBlk, TireBlk, true, true);
                trim.AddCyl(new Vector3(-halfTrack - hw - 0.015f, r, z), new Vector3(-halfTrack - hw + 0.01f, r, z), r * 0.62f, r * 0.62f, 10, AlloySilv, AlloySilv, false, true);
                trim.AddCyl(new Vector3(-halfTrack - hw - 0.03f, r, z), new Vector3(-halfTrack - hw - 0.005f, r, z), r * 0.22f, r * 0.22f, 8, TrimChar, TrimChar, false, true);
                // Right wheel (outer face at +X)
                trim.AddCyl(new Vector3(halfTrack - hw, r, z), new Vector3(halfTrack + hw, r, z), r, r, 12, TireBlk, TireBlk, true, true);
                trim.AddCyl(new Vector3(halfTrack + hw - 0.01f, r, z), new Vector3(halfTrack + hw + 0.015f, r, z), r * 0.62f, r * 0.62f, 10, AlloySilv, AlloySilv, true, false);
                trim.AddCyl(new Vector3(halfTrack + hw + 0.005f, r, z), new Vector3(halfTrack + hw + 0.03f, r, z), r * 0.22f, r * 0.22f, 8, TrimChar, TrimChar, true, false);
                // Inner dark wheel-well backing bar
                trim.AddBox(new Vector3(0f, r + 0.08f, z), new Vector3(halfTrack * 1.88f, r * 0.85f, r * 1.85f), ArchDark);
            }
        }

        static void AddStandardTrim(CarMB trim, float halfW, float zFront, float zRear, float bumperY, float lightY,
            float mirrorY, float mirrorZ, bool chromeGrille, bool hasGrille = true)
        {
            float fullW = halfW * 2f;
            // Front & rear bumpers
            Color bCol = chromeGrille ? ChromeCol : TrimChar;
            trim.AddBox(new Vector3(0f, bumperY, zFront + 0.04f), new Vector3(fullW * 0.96f, 0.22f, 0.14f), bCol);
            trim.AddBox(new Vector3(0f, bumperY, zRear - 0.04f),  new Vector3(fullW * 0.96f, 0.22f, 0.14f), bCol);
            // Grille
            if (hasGrille)
            {
                trim.AddBox(new Vector3(0f, lightY - 0.04f, zFront + 0.025f), new Vector3(fullW * 0.48f, 0.24f, 0.05f), ArchDark);
                if (chromeGrille)
                {
                    trim.AddBox(new Vector3(0f, lightY + 0.01f, zFront + 0.05f), new Vector3(fullW * 0.48f, 0.04f, 0.03f), ChromeCol);
                    trim.AddBox(new Vector3(0f, lightY - 0.09f, zFront + 0.05f), new Vector3(fullW * 0.48f, 0.04f, 0.03f), ChromeCol);
                }
                else
                {
                    trim.AddBox(new Vector3(0f, lightY - 0.02f, zFront + 0.05f), new Vector3(fullW * 0.46f, 0.03f, 0.025f), AlloySilv);
                }
            }
            // Headlights + amber corners
            float lx = halfW * 0.72f;
            trim.AddBox(new Vector3(-lx, lightY, zFront + 0.025f), new Vector3(0.32f, 0.15f, 0.05f), Headlight);
            trim.AddBox(new Vector3( lx, lightY, zFront + 0.025f), new Vector3(0.32f, 0.15f, 0.05f), Headlight);
            trim.AddBox(new Vector3(-halfW * 0.90f, lightY, zFront + 0.01f), new Vector3(0.11f, 0.13f, 0.06f), AmberCol);
            trim.AddBox(new Vector3( halfW * 0.90f, lightY, zFront + 0.01f), new Vector3(0.11f, 0.13f, 0.06f), AmberCol);
            // Taillights
            trim.AddBox(new Vector3(-lx, lightY + 0.02f, zRear - 0.025f), new Vector3(0.36f, 0.16f, 0.05f), Taillight);
            trim.AddBox(new Vector3( lx, lightY + 0.02f, zRear - 0.025f), new Vector3(0.36f, 0.16f, 0.05f), Taillight);
            // Iowa plates
            trim.AddBox(new Vector3(0f, bumperY + 0.01f, zFront + 0.115f), new Vector3(0.31f, 0.16f, 0.02f), IowaPlate);
            trim.AddBox(new Vector3(0f, bumperY + 0.04f, zRear - 0.115f),  new Vector3(0.31f, 0.16f, 0.02f), IowaPlate);
            // Side mirrors
            trim.AddBox(new Vector3(-halfW - 0.11f, mirrorY, mirrorZ), new Vector3(0.20f, 0.11f, 0.14f), TrimChar);
            trim.AddBox(new Vector3( halfW + 0.11f, mirrorY, mirrorZ), new Vector3(0.20f, 0.11f, 0.14f), TrimChar);
        }

        static void AddRoofRack(CarMB trim, float halfW, float y, float zRear, float zFront)
        {
            float zMid = (zRear + zFront) * 0.5f;
            float len = zFront - zRear;
            trim.AddBox(new Vector3(-halfW, y, zMid), new Vector3(0.05f, 0.055f, len), TrimChar);
            trim.AddBox(new Vector3( halfW, y, zMid), new Vector3(0.05f, 0.055f, len), TrimChar);
            trim.AddBox(new Vector3(0f, y + 0.01f, zRear + 0.25f),  new Vector3(halfW * 2f, 0.04f, 0.06f), TrimChar);
            trim.AddBox(new Vector3(0f, y + 0.01f, zFront - 0.25f), new Vector3(halfW * 2f, 0.04f, 0.06f), TrimChar);
        }

        void BuildAllCarMeshes()
        {
            carBodyMeshes = new Mesh[Specs.Length];
            carTrimMeshes = new Mesh[Specs.Length];

            // 0: Midsize Sedan (Accord / Camry)
            {
                var b = new CarMB(); var t = new CarMB();
                b.AddSymPrism(0.26f, 0.86f, 0.90f, 0.88f, -2.40f, 2.38f, -2.30f, 2.28f, PaintLow, PaintMid);
                b.AddSymPrism(0.84f, 1.42f, 0.81f, 0.68f, -1.55f, 1.10f, -0.82f, 0.42f, PaintMid, PaintTop);
                t.AddSymPrism(0.89f, 1.35f, 0.82f, 0.695f, -1.42f, 0.98f, -0.78f, 0.36f, GlassDark, GlassBlue);
                t.AddBox(new Vector3(0f, 1.12f, -0.18f), new Vector3(1.52f, 0.42f, 0.14f), TrimChar); // B-pillars
                AddWheelSet(t, 0.80f, 1.42f, -1.40f, 0.33f, 0.23f);
                AddStandardTrim(t, 0.90f, 2.38f, -2.40f, 0.40f, 0.68f, 0.96f, 0.62f, false);
                carBodyMeshes[0] = b.ToMesh("CarBody_MidsizeSedan");
                carTrimMeshes[0] = t.ToMesh("CarTrim_MidsizeSedan");
            }

            // 1: Compact Hatchback (Golf / Civic Hatch)
            {
                var b = new CarMB(); var t = new CarMB();
                b.AddSymPrism(0.26f, 0.88f, 0.88f, 0.85f, -2.10f, 2.10f, -2.02f, 2.02f, PaintLow, PaintMid);
                b.AddSymPrism(0.86f, 1.44f, 0.79f, 0.67f, -1.96f, 0.92f, -1.62f, 0.32f, PaintMid, PaintTop);
                t.AddSymPrism(0.91f, 1.37f, 0.80f, 0.685f, -1.86f, 0.82f, -1.56f, 0.26f, GlassDark, GlassBlue);
                t.AddBox(new Vector3(0f, 1.42f, -1.68f), new Vector3(1.30f, 0.06f, 0.22f), TrimChar); // hatch spoiler
                AddWheelSet(t, 0.78f, 1.30f, -1.30f, 0.32f, 0.22f);
                AddStandardTrim(t, 0.88f, 2.10f, -2.10f, 0.39f, 0.69f, 0.98f, 0.56f, false);
                carBodyMeshes[1] = b.ToMesh("CarBody_CompactHatch");
                carTrimMeshes[1] = t.ToMesh("CarTrim_CompactHatch");
            }

            // 2: Full-Size Pickup (F-150 Crew Cab)
            {
                var b = new CarMB(); var t = new CarMB();
                b.AddSymPrism(0.38f, 1.12f, 0.99f, 0.97f, -2.90f, 2.90f, -2.86f, 2.82f, PaintLow, PaintMid);
                // Crew cab greenhouse
                b.AddSymPrism(1.10f, 1.90f, 0.92f, 0.81f, -0.58f, 1.48f, -0.46f, 0.86f, PaintMid, PaintTop);
                t.AddSymPrism(1.16f, 1.82f, 0.93f, 0.825f, -0.52f, 1.40f, -0.42f, 0.80f, GlassDark, GlassBlue);
                // Recessed open bed + bed rails
                t.AddBox(new Vector3(0f, 1.10f, -1.78f), new Vector3(1.66f, 0.10f, 2.02f), BedLiner);
                t.AddBox(new Vector3(-0.88f, 1.14f, -1.78f), new Vector3(0.08f, 0.05f, 2.08f), TrimChar);
                t.AddBox(new Vector3( 0.88f, 1.14f, -1.78f), new Vector3(0.08f, 0.05f, 2.08f), TrimChar);
                AddWheelSet(t, 0.88f, 1.92f, -1.86f, 0.41f, 0.28f);
                AddStandardTrim(t, 0.99f, 2.90f, -2.90f, 0.56f, 0.92f, 1.24f, 1.08f, true);
                carBodyMeshes[2] = b.ToMesh("CarBody_FullSizePickup");
                carTrimMeshes[2] = t.ToMesh("CarTrim_FullSizePickup");
            }

            // 3: Compact Crossover (RAV4 / CR-V)
            {
                var b = new CarMB(); var t = new CarMB();
                b.AddSymPrism(0.32f, 1.00f, 0.91f, 0.89f, -2.26f, 2.26f, -2.20f, 2.18f, PaintLow, PaintMid);
                b.AddSymPrism(0.98f, 1.63f, 0.84f, 0.72f, -2.10f, 1.08f, -1.76f, 0.44f, PaintMid, PaintTop);
                t.AddSymPrism(1.04f, 1.56f, 0.85f, 0.735f, -1.98f, 0.98f, -1.70f, 0.38f, GlassDark, GlassBlue);
                // Black lower cladding skirt
                t.AddBox(new Vector3(0f, 0.36f, 0f), new Vector3(1.86f, 0.16f, 4.44f), TrimChar);
                AddRoofRack(t, 0.56f, 1.65f, -1.70f, 0.30f);
                AddWheelSet(t, 0.81f, 1.38f, -1.36f, 0.36f, 0.24f);
                AddStandardTrim(t, 0.91f, 2.26f, -2.26f, 0.46f, 0.82f, 1.12f, 0.68f, false);
                carBodyMeshes[3] = b.ToMesh("CarBody_CompactCrossover");
                carTrimMeshes[3] = t.ToMesh("CarTrim_CompactCrossover");
            }

            // 4: Midsize Family SUV (Explorer / Tahoe 3-row)
            {
                var b = new CarMB(); var t = new CarMB();
                b.AddSymPrism(0.36f, 1.08f, 0.99f, 0.97f, -2.54f, 2.54f, -2.48f, 2.46f, PaintLow, PaintMid);
                b.AddSymPrism(1.06f, 1.84f, 0.92f, 0.80f, -2.38f, 1.24f, -2.12f, 0.62f, PaintMid, PaintTop);
                t.AddSymPrism(1.12f, 1.76f, 0.93f, 0.815f, -2.28f, 1.14f, -2.06f, 0.56f, GlassDark, GlassBlue);
                t.AddBox(new Vector3(0f, 0.40f, 0f), new Vector3(2.02f, 0.16f, 5.02f), TrimChar);
                AddRoofRack(t, 0.64f, 1.86f, -2.04f, 0.48f);
                AddWheelSet(t, 0.88f, 1.62f, -1.58f, 0.39f, 0.27f);
                AddStandardTrim(t, 0.99f, 2.54f, -2.54f, 0.52f, 0.88f, 1.20f, 0.82f, true);
                carBodyMeshes[4] = b.ToMesh("CarBody_FamilySUV");
                carTrimMeshes[4] = t.ToMesh("CarTrim_FamilySUV");
            }

            // 5: Off-Road 4x4 (Wrangler w/ black hardtop & rear spare)
            {
                var b = new CarMB(); var t = new CarMB();
                b.AddSymPrism(0.40f, 1.10f, 0.92f, 0.90f, -2.20f, 2.20f, -2.16f, 2.12f, PaintLow, PaintMid);
                // Boxy black removable hardtop
                t.AddSymPrism(1.08f, 1.86f, 0.84f, 0.81f, -2.08f, 0.86f, -2.02f, 0.62f, TrimChar, TrimChar * 1.15f);
                t.AddSymPrism(1.18f, 1.74f, 0.85f, 0.825f, -1.96f, 0.82f, -1.90f, 0.60f, GlassDark, GlassBlue);
                // Wide fender flares + rear-mounted spare tire
                t.AddBox(new Vector3(-0.92f, 0.72f,  1.46f), new Vector3(0.16f, 0.24f, 0.98f), TrimChar);
                t.AddBox(new Vector3( 0.92f, 0.72f,  1.46f), new Vector3(0.16f, 0.24f, 0.98f), TrimChar);
                t.AddBox(new Vector3(-0.92f, 0.72f, -1.44f), new Vector3(0.16f, 0.24f, 0.98f), TrimChar);
                t.AddBox(new Vector3( 0.92f, 0.72f, -1.44f), new Vector3(0.16f, 0.24f, 0.98f), TrimChar);
                t.AddCyl(new Vector3(0f, 1.12f, -2.18f), new Vector3(0f, 1.12f, -2.44f), 0.40f, 0.40f, 12, TireBlk, TireBlk, true, true);
                t.AddCyl(new Vector3(0f, 1.12f, -2.45f), new Vector3(0f, 1.12f, -2.42f), 0.23f, 0.23f, 10, AlloySilv, AlloySilv, false, true);
                AddWheelSet(t, 0.84f, 1.46f, -1.44f, 0.42f, 0.30f);
                AddStandardTrim(t, 0.92f, 2.20f, -2.20f, 0.56f, 0.92f, 1.24f, 0.68f, false);
                carBodyMeshes[5] = b.ToMesh("CarBody_OffRoad4x4");
                carTrimMeshes[5] = t.ToMesh("CarTrim_OffRoad4x4");
            }

            // 6: Minivan (Odyssey / Pacifica)
            {
                var b = new CarMB(); var t = new CarMB();
                b.AddSymPrism(0.28f, 0.98f, 0.98f, 0.96f, -2.56f, 2.54f, -2.50f, 2.40f, PaintLow, PaintMid);
                b.AddSymPrism(0.96f, 1.74f, 0.91f, 0.80f, -2.44f, 1.62f, -2.22f, 0.88f, PaintMid, PaintTop);
                t.AddSymPrism(1.02f, 1.66f, 0.92f, 0.815f, -2.32f, 1.52f, -2.14f, 0.82f, GlassDark, GlassBlue);
                t.AddBox(new Vector3(0f, 1.32f, -0.45f), new Vector3(1.80f, 0.52f, 0.14f), TrimChar);
                AddRoofRack(t, 0.62f, 1.76f, -2.10f, 0.72f);
                AddWheelSet(t, 0.86f, 1.66f, -1.52f, 0.34f, 0.23f);
                AddStandardTrim(t, 0.98f, 2.54f, -2.56f, 0.42f, 0.78f, 1.12f, 1.12f, false);
                carBodyMeshes[6] = b.ToMesh("CarBody_Minivan");
                carTrimMeshes[6] = t.ToMesh("CarTrim_Minivan");
            }

            // 7: Muscle Coupe (Mustang / Challenger fastback)
            {
                var b = new CarMB(); var t = new CarMB();
                b.AddSymPrism(0.24f, 0.84f, 0.94f, 0.91f, -2.36f, 2.36f, -2.26f, 2.24f, PaintLow, PaintMid);
                // Low fastback cabin pushed slightly rear for long hood
                b.AddSymPrism(0.82f, 1.36f, 0.82f, 0.66f, -1.85f, 0.62f, -1.00f, 0.00f, PaintMid, PaintTop);
                t.AddSymPrism(0.87f, 1.30f, 0.83f, 0.675f, -1.72f, 0.52f, -0.94f, -0.06f, GlassDark, GlassBlue);
                // Hood bulge + rear lip spoiler + twin exhaust tips
                b.AddBox(new Vector3(0f, 0.86f, 1.30f), new Vector3(0.82f, 0.09f, 1.25f), PaintTop);
                t.AddBox(new Vector3(0f, 0.92f, -2.22f), new Vector3(1.62f, 0.08f, 0.20f), TrimChar);
                t.AddCyl(new Vector3(-0.56f, 0.26f, -2.30f), new Vector3(-0.56f, 0.26f, -2.44f), 0.055f, 0.055f, 8, ChromeCol, ChromeCol, false, true);
                t.AddCyl(new Vector3( 0.56f, 0.26f, -2.30f), new Vector3( 0.56f, 0.26f, -2.44f), 0.055f, 0.055f, 8, ChromeCol, ChromeCol, false, true);
                AddWheelSet(t, 0.84f, 1.40f, -1.36f, 0.34f, 0.26f);
                AddStandardTrim(t, 0.94f, 2.36f, -2.36f, 0.38f, 0.64f, 0.92f, 0.28f, false);
                carBodyMeshes[7] = b.ToMesh("CarBody_MuscleCoupe");
                carTrimMeshes[7] = t.ToMesh("CarTrim_MuscleCoupe");
            }

            // 8: Sports Wagon (Outback)
            {
                var b = new CarMB(); var t = new CarMB();
                b.AddSymPrism(0.30f, 0.92f, 0.91f, 0.88f, -2.40f, 2.40f, -2.32f, 2.30f, PaintLow, PaintMid);
                b.AddSymPrism(0.90f, 1.54f, 0.82f, 0.70f, -2.20f, 1.04f, -1.78f, 0.38f, PaintMid, PaintTop);
                t.AddSymPrism(0.96f, 1.47f, 0.83f, 0.715f, -2.08f, 0.94f, -1.72f, 0.32f, GlassDark, GlassBlue);
                t.AddBox(new Vector3(0f, 0.36f, 0f), new Vector3(1.86f, 0.16f, 4.72f), TrimChar);
                AddRoofRack(t, 0.58f, 1.57f, -1.74f, 0.32f);
                AddWheelSet(t, 0.81f, 1.42f, -1.38f, 0.34f, 0.23f);
                AddStandardTrim(t, 0.91f, 2.40f, -2.40f, 0.44f, 0.76f, 1.04f, 0.60f, false);
                carBodyMeshes[8] = b.ToMesh("CarBody_SportsWagon");
                carTrimMeshes[8] = t.ToMesh("CarTrim_SportsWagon");
            }

            // 9: Cargo Work Van (Transit / Express)
            {
                var b = new CarMB(); var t = new CarMB();
                // Tall slab cargo body + stubby sloped front nose
                b.AddSymPrism(0.34f, 1.12f, 1.01f, 0.99f, -2.74f, 2.74f, -2.70f, 2.58f, PaintLow, PaintMid);
                b.AddSymPrism(1.10f, 2.24f, 0.98f, 0.91f, -2.70f, 2.04f, -2.62f, 1.40f, PaintMid, PaintTop);
                // Front windshield + cab side windows only (solid metal cargo sides!)
                t.AddSymPrism(1.18f, 2.06f, 0.99f, 0.925f, 1.02f, 1.98f, 1.02f, 1.38f, GlassDark, GlassBlue);
                // Rear door seam
                t.AddBox(new Vector3(0f, 1.40f, -2.72f), new Vector3(0.04f, 1.65f, 0.04f), TrimChar);
                AddRoofRack(t, 0.76f, 2.26f, -2.40f, 1.10f);
                AddWheelSet(t, 0.89f, 1.82f, -1.66f, 0.39f, 0.26f);
                AddStandardTrim(t, 1.01f, 2.74f, -2.74f, 0.50f, 0.88f, 1.30f, 1.54f, false);
                carBodyMeshes[9] = b.ToMesh("CarBody_CargoVan");
                carTrimMeshes[9] = t.ToMesh("CarTrim_CargoVan");
            }

            // 10: Utility Service Truck (F-350 Utility w/ compartments + overhead orange ladder)
            {
                var b = new CarMB(); var t = new CarMB();
                // Front cab + hood
                b.AddSymPrism(0.40f, 1.18f, 1.02f, 1.00f, 0.20f, 3.00f, 0.20f, 2.90f, PaintLow, PaintMid);
                b.AddSymPrism(1.16f, 1.96f, 0.96f, 0.84f, 0.24f, 1.78f, 0.34f, 1.18f, PaintMid, PaintTop);
                t.AddSymPrism(1.22f, 1.88f, 0.97f, 0.855f, 0.30f, 1.70f, 0.38f, 1.12f, GlassDark, GlassBlue);
                // Utility compartment rear body
                b.AddBox(new Vector3(0f, 0.94f, -1.42f), new Vector3(2.08f, 1.04f, 3.16f), PaintMid);
                t.AddBox(new Vector3(0f, 1.00f, -1.42f), new Vector3(1.18f, 0.96f, 3.08f), BedLiner);
                // Side tool compartment seams & chrome latches
                foreach (float zc in new[] { -2.42f, -1.42f, -0.42f })
                {
                    t.AddBox(new Vector3(-1.05f, 0.94f, zc), new Vector3(0.03f, 0.72f, 0.82f), AlloySilv);
                    t.AddBox(new Vector3( 1.05f, 0.94f, zc), new Vector3(0.03f, 0.72f, 0.82f), AlloySilv);
                }
                // Overhead pipe rack + orange fiberglass ladder
                t.AddCyl(new Vector3(-0.88f, 1.46f, -2.75f), new Vector3(-0.88f, 2.12f, -2.75f), 0.035f, 0.035f, 6, TrimChar, TrimChar);
                t.AddCyl(new Vector3( 0.88f, 1.46f, -2.75f), new Vector3( 0.88f, 2.12f, -2.75f), 0.035f, 0.035f, 6, TrimChar, TrimChar);
                t.AddCyl(new Vector3(-0.88f, 1.46f, -0.10f), new Vector3(-0.88f, 2.12f, -0.10f), 0.035f, 0.035f, 6, TrimChar, TrimChar);
                t.AddCyl(new Vector3( 0.88f, 1.46f, -0.10f), new Vector3( 0.88f, 2.12f, -0.10f), 0.035f, 0.035f, 6, TrimChar, TrimChar);
                AddRoofRack(t, 0.88f, 2.12f, -2.80f, 0.25f);
                // Orange ladder rails + rungs
                t.AddBox(new Vector3(-0.32f, 2.18f, -1.10f), new Vector3(0.07f, 0.09f, 4.10f), LadderOrg);
                t.AddBox(new Vector3( 0.14f, 2.18f, -1.10f), new Vector3(0.07f, 0.09f, 4.10f), LadderOrg);
                for (int r = 0; r < 9; r++)
                    t.AddBox(new Vector3(-0.09f, 2.18f, -2.85f + r * 0.44f), new Vector3(0.46f, 0.04f, 0.04f), AlloySilv);
                AddWheelSet(t, 0.92f, 2.04f, -1.86f, 0.42f, 0.29f);
                AddStandardTrim(t, 1.04f, 3.00f, -3.00f, 0.56f, 0.98f, 1.32f, 1.38f, true);
                carBodyMeshes[10] = b.ToMesh("CarBody_UtilityTruck");
                carTrimMeshes[10] = t.ToMesh("CarTrim_UtilityTruck");
            }

            // 11: Classic 80s Squarebody (Chevy C10 boxy pickup w/ chrome bumpers)
            {
                var b = new CarMB(); var t = new CarMB();
                b.AddBox(new Vector3(0f, 0.72f, 0f), new Vector3(1.96f, 0.70f, 5.30f), PaintMid);
                b.AddSymPrism(1.06f, 1.78f, 0.92f, 0.85f, -0.18f, 0.96f, -0.12f, 0.62f, PaintMid, PaintTop);
                t.AddSymPrism(1.12f, 1.70f, 0.93f, 0.865f, -0.14f, 0.90f, -0.09f, 0.58f, GlassDark, GlassBlue);
                // Open classic bed
                t.AddBox(new Vector3(0f, 1.06f, -1.44f), new Vector3(1.68f, 0.08f, 2.34f), BedLiner);
                // Chrome side trim molding
                t.AddBox(new Vector3(-0.99f, 0.74f, 0f), new Vector3(0.03f, 0.08f, 5.20f), ChromeCol);
                t.AddBox(new Vector3( 0.99f, 0.74f, 0f), new Vector3(0.03f, 0.08f, 5.20f), ChromeCol);
                AddWheelSet(t, 0.86f, 1.72f, -1.66f, 0.39f, 0.25f);
                AddStandardTrim(t, 0.98f, 2.65f, -2.65f, 0.48f, 0.82f, 1.18f, 0.78f, true);
                carBodyMeshes[11] = b.ToMesh("CarBody_Squarebody");
                carTrimMeshes[11] = t.ToMesh("CarTrim_Squarebody");
            }

            // 12: CRPD Police Cruiser (black & white Explorer Interceptor + pushbar + lightbar)
            {
                var b = new CarMB(); var t = new CarMB();
                b.AddSymPrism(0.34f, 1.06f, 0.99f, 0.97f, -2.50f, 2.50f, -2.44f, 2.42f, PaintLow, PaintMid);
                b.AddSymPrism(1.04f, 1.78f, 0.92f, 0.80f, -2.34f, 1.22f, -2.08f, 0.60f, PaintMid, PaintTop);
                // Iconic white patrol doors + roof
                t.AddBox(new Vector3(0f, 0.73f, -0.05f), new Vector3(2.01f, 0.64f, 2.15f), CrpdWhite);
                t.AddBox(new Vector3(0f, 1.79f, -0.74f), new Vector3(1.56f, 0.05f, 2.55f), CrpdWhite);
                t.AddSymPrism(1.10f, 1.71f, 0.93f, 0.815f, -2.24f, 1.12f, -2.02f, 0.54f, GlassDark, GlassBlue);
                // Heavy steel push bumper
                t.AddBox(new Vector3(-0.34f, 0.68f, 2.64f), new Vector3(0.08f, 0.62f, 0.14f), TrimChar);
                t.AddBox(new Vector3( 0.34f, 0.68f, 2.64f), new Vector3(0.08f, 0.62f, 0.14f), TrimChar);
                t.AddBox(new Vector3( 0.00f, 0.88f, 2.66f), new Vector3(0.76f, 0.08f, 0.10f), TrimChar);
                t.AddBox(new Vector3( 0.00f, 0.58f, 2.66f), new Vector3(0.76f, 0.08f, 0.10f), TrimChar);
                // Red / Blue LED roof lightbar
                t.AddBox(new Vector3( 0.00f, 1.85f, 0.12f), new Vector3(1.30f, 0.08f, 0.24f), TrimChar);
                t.AddBox(new Vector3(-0.38f, 1.87f, 0.12f), new Vector3(0.48f, 0.11f, 0.22f), LedRed);
                t.AddBox(new Vector3( 0.38f, 1.87f, 0.12f), new Vector3(0.48f, 0.11f, 0.22f), LedBlue);
                t.AddBox(new Vector3( 0.00f, 1.87f, 0.12f), new Vector3(0.24f, 0.11f, 0.22f), CrpdWhite);
                AddWheelSet(t, 0.88f, 1.58f, -1.56f, 0.38f, 0.27f);
                AddStandardTrim(t, 0.99f, 2.50f, -2.50f, 0.48f, 0.86f, 1.18f, 0.82f, false);
                carBodyMeshes[12] = b.ToMesh("CarBody_CRPDPolice");
                carTrimMeshes[12] = t.ToMesh("CarTrim_CRPDPolice");
            }

            // 13: Box Delivery Truck (Isuzu / E-450 cab + tall corrugated cargo box)
            {
                var b = new CarMB(); var t = new CarMB();
                // Front painted cab
                b.AddSymPrism(0.42f, 1.24f, 1.06f, 1.04f, 1.06f, 3.30f, 1.06f, 3.22f, PaintLow, PaintMid);
                b.AddSymPrism(1.22f, 2.24f, 1.02f, 0.92f, 1.06f, 2.90f, 1.12f, 2.34f, PaintMid, PaintTop);
                t.AddSymPrism(1.30f, 2.08f, 1.03f, 0.935f, 1.38f, 2.86f, 1.38f, 2.32f, GlassDark, GlassBlue);
                // Tall white cargo box with side ribs & rear roll-up door
                b.AddBox(new Vector3(0f, 2.02f, -1.10f), new Vector3(2.34f, 2.24f, 4.46f), BoxWhite);
                t.AddBox(new Vector3(0f, 0.82f, -1.10f), new Vector3(2.26f, 0.22f, 4.40f), TrimChar); // frame skirt
                t.AddBox(new Vector3(0f, 1.96f, -3.34f), new Vector3(2.04f, 1.98f, 0.04f), AlloySilv); // roll-up door
                for (int r = 0; r < 4; r++)
                {
                    float z = -2.7f + r * 1.10f;
                    t.AddBox(new Vector3(-1.18f, 2.02f, z), new Vector3(0.03f, 2.16f, 0.06f), AlloySilv);
                    t.AddBox(new Vector3( 1.18f, 2.02f, z), new Vector3(0.03f, 2.16f, 0.06f), AlloySilv);
                }
                AddWheelSet(t, 0.98f, 2.26f, -1.82f, 0.45f, 0.30f);
                AddStandardTrim(t, 1.06f, 3.30f, -3.34f, 0.58f, 0.98f, 1.48f, 2.46f, false);
                carBodyMeshes[13] = b.ToMesh("CarBody_BoxTruck");
                carTrimMeshes[13] = t.ToMesh("CarTrim_BoxTruck");
            }

            // 14: Compact EV Sedan (Model 3 sleek grilleless nose + panoramic glass roof)
            {
                var b = new CarMB(); var t = new CarMB();
                b.AddSymPrism(0.25f, 0.84f, 0.91f, 0.88f, -2.32f, 2.32f, -2.22f, 2.20f, PaintLow, PaintMid);
                b.AddSymPrism(0.82f, 1.42f, 0.82f, 0.67f, -1.66f, 1.08f, -0.78f, 0.34f, PaintMid, PaintTop);
                // Sweeping panoramic glass roof
                t.AddSymPrism(0.88f, 1.43f, 0.83f, 0.66f, -1.52f, 0.98f, -0.72f, 0.30f, GlassDark, GlassBlue);
                AddWheelSet(t, 0.81f, 1.40f, -1.36f, 0.33f, 0.24f);
                AddStandardTrim(t, 0.91f, 2.32f, -2.32f, 0.38f, 0.64f, 0.94f, 0.58f, false, hasGrille: false);
                carBodyMeshes[14] = b.ToMesh("CarBody_CompactEV");
                carTrimMeshes[14] = t.ToMesh("CarTrim_CompactEV");
            }

            // a type with no simple model of its own (the Legacy) borrows the midsize sedan's: a missing mesh stops all the drawing
            for (int m = 0; m < Specs.Length; m++)
            {
                if (!carBodyMeshes[m]) carBodyMeshes[m] = carBodyMeshes[0];
                if (!carTrimMeshes[m]) carTrimMeshes[m] = carTrimMeshes[0];
            }
        }
    }
}
