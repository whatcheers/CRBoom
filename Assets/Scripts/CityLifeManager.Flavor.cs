using System;
using System.Collections.Generic;
using UnityEngine;

namespace AlliantTower
{
    /// <summary>
    /// Pack 1 Cedar Rapids flavor assets for CityLifeManager:
    ///   - District light-pole banners (Downtown Five Seasons, River Bridges purple, NewBo rooster,
    ///     Czech Village folk-art, MedQuarter/Kingston cobalt)
    ///   - Downtown black slatted trash cans, concrete fluted planters & black iron flower urns (Kind 7)
    ///   - Veo shared lime-green/black e-scooter curb corrals (Kind 8)
    ///   - Road construction delineator cones, orange pedestrian barricades & striped barrels (Kind 9)
    ///   - Residential GARBY (gray), CURBY (blue), YARDBY (green) rolling municipal carts (Kind 10)
    /// All placement is 100% deterministic (integer hash, zero UnityEngine.Random) so multiplayer
    /// StructuralReplication indices stay identical across host and clients.
    /// </summary>
    public partial class CityLifeManager
    {
        // =========================================================================
        // 1. Deterministic Hash Utilities
        // =========================================================================
        static uint HashU32(int a, int b, int c)
        {
            unchecked
            {
                uint h = (uint)(a * 374761393 + b * 668265263 + c * 2147483647);
                h = (h ^ (h >> 13)) * 1274126177u;
                return h ^ (h >> 16);
            }
        }

        static float Hash01(uint h) => (h & 0x00FFFFFFu) / 16777216f;

        // =========================================================================
        // 2. District Classification & Light-Pole Banner Mapping
        // =========================================================================
        static int ResolveDistrict(float x, float z)
        {
            // 1: River Bridges / Mays Island (purple)
            if (x >= -340f && x <= -140f && z >= -320f && z <= 120f) return 1;
            // 2: NewBo City Market (cream / terracotta / rooster)
            if (x >= 450f && x <= 1250f && z >= -1120f && z <= -320f) return 2;
            // 3: Czech Village (royal blue / crimson / folk-art)
            if (x >= 80f && x <= 740f && z >= -1650f && z <= -960f) return 3;
            // 4: MedQuarter / Kingston Village (cobalt / cyan)
            if ((x >= 480f && x <= 1450f && z >= -320f && z <= 620f) ||
                (x >= -760f && x <= -240f && z >= -520f && z <= 220f)) return 4;
            // 0: Downtown Core (Five Seasons navy / teal / gold)
            if (x >= -240f && x <= 480f && z >= -320f && z <= 420f) return 0;
            return -1;
        }

        static sbyte ResolveBannerKey(byte kind, byte sub, Vector3 pos)
        {
            if (kind != 0) return -1;
            if (sub == 3) return 1; // Bridge ornate twin-globe lamps always get purple bridge banners
            if (sub == 2) return -1; // Residential wood poles get no banners

            int district = ResolveDistrict(pos.x, pos.z);
            uint h = HashU32(Mathf.RoundToInt(pos.x * 10f), Mathf.RoundToInt(pos.z * 10f), sub);

            if (sub == 0)
            {
                if (district < 0) district = 0;
                return (h % 100u < 82u) ? (sbyte)district : (sbyte)-1;
            }
            if (sub == 1)
            {
                if (district < 0) return -1;
                return (h % 100u < 40u) ? (sbyte)(5 + district) : (sbyte)-1;
            }
            return -1;
        }

        // =========================================================================
        // 3. Banner Texture Atlas, Materials, & Pack 1 Procedural Meshes
        // =========================================================================
        void InitFlavorMaterialsAndMeshes(Shader instShader)
        {
            bannerAtlas = BuildBannerAtlas();
            bannerMat = new Material(instShader) { enableInstancing = true };
            bannerMat.mainTexture = bannerAtlas;
            bannerMat.SetFloat("_Glossiness", 0.16f);
            bannerMat.SetFloat("_Metallic", 0.02f);

            BuildBannerMeshes();
            BuildPack1PropMeshes();
        }

        // Atlas layout: 512 x 256 RGBA
        // - 5 horizontal district slices of 100 px each (x = 0..499)
        // - 12 px pure-white swatch at x = 500..511 for mounting brackets/cross-arms
        static Texture2D BuildBannerAtlas()
        {
            const int W = 512, H = 256;
            var tex = new Texture2D(W, H, TextureFormat.RGBA32, true)
            {
                name = "DistrictBanners",
                wrapMode = TextureWrapMode.Clamp,
                filterMode = FilterMode.Bilinear,
                anisoLevel = 4
            };
            var px = new Color32[W * H];

            // Fill mounting-arm swatch column with opaque white so vertex color tints brackets cleanly
            FillRect(px, W, H, 500, 0, 512, H, new Color(1f, 1f, 1f));

            // 0: Downtown Core — Five Seasons navy, teal lower band, gold pinstripes, 5-petal starburst
            {
                int ox = 0;
                FillRect(px, W, H, ox, 0, ox + 100, H, new Color(0.08f, 0.16f, 0.30f));
                FillRect(px, W, H, ox, 0, ox + 100, 74, new Color(0.07f, 0.42f, 0.47f));
                FillRect(px, W, H, ox, 72, ox + 100, 80, new Color(0.92f, 0.72f, 0.18f));
                FillRect(px, W, H, ox, 232, ox + 100, 240, new Color(0.92f, 0.72f, 0.18f));
                FillRect(px, W, H, ox, 14, ox + 100, 20, new Color(0.92f, 0.72f, 0.18f));
                // 5-petal Tree of Five Seasons starburst emblem
                DrawStarburst(px, W, H, ox + 50, 158, 30, 10, 5, new Color(0.96f, 0.79f, 0.25f));
                DrawDisc(px, W, H, ox + 50, 158, 12, new Color(0.98f, 0.98f, 0.95f));
                DrawDisc(px, W, H, ox + 50, 158, 6, new Color(0.07f, 0.42f, 0.47f));
                // Stylized text bars
                FillRect(px, W, H, ox + 18, 46, ox + 82, 54, new Color(0.97f, 0.96f, 0.90f));
                FillRect(px, W, H, ox + 26, 32, ox + 74, 38, new Color(0.92f, 0.72f, 0.18f));
            }

            // 1: River Bridges / Mays Island — royal purple, gold borders, white/gold river waves & star
            {
                int ox = 100;
                FillRect(px, W, H, ox, 0, ox + 100, H, new Color(0.32f, 0.14f, 0.46f));
                FillRect(px, W, H, ox, 230, ox + 100, 240, new Color(0.94f, 0.76f, 0.24f));
                FillRect(px, W, H, ox, 16, ox + 100, 26, new Color(0.94f, 0.76f, 0.24f));
                DrawDisc(px, W, H, ox + 50, 156, 31, new Color(0.94f, 0.76f, 0.24f));
                DrawDisc(px, W, H, ox + 50, 156, 26, new Color(0.24f, 0.10f, 0.36f));
                DrawStarburst(px, W, H, ox + 50, 156, 22, 8, 8, new Color(0.97f, 0.95f, 0.90f));
                // Stylized river wave ribbons
                for (int x = 10; x < 90; x++)
                {
                    int w1 = 76 + Mathf.RoundToInt(Mathf.Sin(x * 0.18f) * 6f);
                    int w2 = 56 + Mathf.RoundToInt(Mathf.Sin(x * 0.18f + 1.1f) * 6f);
                    FillRect(px, W, H, ox + x, w1, ox + x + 1, w1 + 6, new Color(0.94f, 0.92f, 0.98f));
                    FillRect(px, W, H, ox + x, w2, ox + x + 1, w2 + 5, new Color(0.94f, 0.76f, 0.24f));
                }
            }

            // 2: NewBo City Market — warm cream, terracotta headers, charcoal+orange rooster/sunburst, teal bar
            {
                int ox = 200;
                FillRect(px, W, H, ox, 0, ox + 100, H, new Color(0.95f, 0.91f, 0.81f));
                FillRect(px, W, H, ox, 206, ox + 100, H, new Color(0.72f, 0.26f, 0.16f));
                FillRect(px, W, H, ox, 0, ox + 100, 48, new Color(0.72f, 0.26f, 0.16f));
                FillRect(px, W, H, ox, 48, ox + 100, 62, new Color(0.14f, 0.50f, 0.49f));
                FillRect(px, W, H, ox, 198, ox + 100, 206, new Color(0.14f, 0.50f, 0.49f));
                // Bold sunburst + rooster silhouette
                DrawStarburst(px, W, H, ox + 50, 134, 34, 18, 10, new Color(0.92f, 0.49f, 0.12f));
                DrawDisc(px, W, H, ox + 50, 126, 20, new Color(0.16f, 0.15f, 0.16f));
                DrawDisc(px, W, H, ox + 52, 149, 10, new Color(0.16f, 0.15f, 0.16f));
                DrawDisc(px, W, H, ox + 53, 159, 6, new Color(0.78f, 0.18f, 0.14f)); // comb
                FillRect(px, W, H, ox + 60, 146, ox + 71, 151, new Color(0.94f, 0.72f, 0.15f)); // beak
                FillRect(px, W, H, ox + 30, 102, ox + 70, 109, new Color(0.16f, 0.15f, 0.16f)); // plinth
                // Header bars
                FillRect(px, W, H, ox + 18, 224, ox + 82, 236, new Color(0.96f, 0.92f, 0.84f));
                FillRect(px, W, H, ox + 22, 20, ox + 78, 30, new Color(0.96f, 0.92f, 0.84f));
            }

            // 3: Czech Village — royal blue upper, crimson lower, white/gold folk diamond & floral band
            {
                int ox = 300;
                FillRect(px, W, H, ox, 128, ox + 100, H, new Color(0.10f, 0.25f, 0.58f));
                FillRect(px, W, H, ox, 0, ox + 100, 128, new Color(0.72f, 0.12f, 0.16f));
                FillRect(px, W, H, ox, 114, ox + 100, 142, new Color(0.97f, 0.96f, 0.92f));
                FillRect(px, W, H, ox, 110, ox + 100, 114, new Color(0.92f, 0.73f, 0.20f));
                FillRect(px, W, H, ox, 142, ox + 100, 146, new Color(0.92f, 0.73f, 0.20f));
                // Folk diamonds along center sash
                for (int cx = 18; cx <= 82; cx += 21)
                {
                    DrawDiamond(px, W, H, ox + cx, 128, 9, new Color(0.72f, 0.12f, 0.16f));
                    DrawDiamond(px, W, H, ox + cx, 128, 4, new Color(0.92f, 0.73f, 0.20f));
                }
                // Upper floral rosette
                DrawStarburst(px, W, H, ox + 50, 194, 24, 10, 6, new Color(0.97f, 0.96f, 0.92f));
                DrawDisc(px, W, H, ox + 50, 194, 8, new Color(0.92f, 0.73f, 0.20f));
                // Lower folk medallion
                DrawDiamond(px, W, H, ox + 50, 62, 24, new Color(0.97f, 0.96f, 0.92f));
                DrawDiamond(px, W, H, ox + 50, 62, 16, new Color(0.10f, 0.25f, 0.58f));
                DrawDisc(px, W, H, ox + 50, 62, 7, new Color(0.92f, 0.73f, 0.20f));
            }

            // 4: MedQuarter / Kingston — deep indigo/cobalt, cyan stripe, stylized white cross/pulse
            {
                int ox = 400;
                FillRect(px, W, H, ox, 0, ox + 100, H, new Color(0.08f, 0.18f, 0.42f));
                FillRect(px, W, H, ox + 14, 0, ox + 24, H, new Color(0.14f, 0.72f, 0.86f));
                FillRect(px, W, H, ox, 54, ox + 100, 62, new Color(0.14f, 0.72f, 0.86f));
                FillRect(px, W, H, ox, 224, ox + 100, 232, new Color(0.96f, 0.98f, 1.0f));
                // Stylized medical cross + outer ring
                DrawDisc(px, W, H, ox + 56, 152, 29, new Color(0.14f, 0.72f, 0.86f));
                DrawDisc(px, W, H, ox + 56, 152, 23, new Color(0.08f, 0.18f, 0.42f));
                FillRect(px, W, H, ox + 50, 134, ox + 62, 170, new Color(0.97f, 0.99f, 1.0f));
                FillRect(px, W, H, ox + 38, 146, ox + 74, 158, new Color(0.97f, 0.99f, 1.0f));
                // Pulse bar accent
                FillRect(px, W, H, ox + 32, 32, ox + 84, 38, new Color(0.97f, 0.99f, 1.0f));
                FillRect(px, W, H, ox + 40, 20, ox + 76, 25, new Color(0.14f, 0.72f, 0.86f));
            }

            tex.SetPixels32(px);
            tex.Apply(true, true);
            return tex;
        }

        static void FillRect(Color32[] px, int w, int h, int x0, int y0, int x1, int y1, Color c)
        {
            Color32 c32 = c;
            int cx0 = Mathf.Clamp(x0, 0, w), cx1 = Mathf.Clamp(x1, 0, w);
            int cy0 = Mathf.Clamp(y0, 0, h), cy1 = Mathf.Clamp(y1, 0, h);
            for (int y = cy0; y < cy1; y++)
            {
                int row = y * w;
                for (int x = cx0; x < cx1; x++) px[row + x] = c32;
            }
        }

        static void DrawDisc(Color32[] px, int w, int h, int cx, int cy, int r, Color c)
        {
            Color32 c32 = c;
            int r2 = r * r;
            int x0 = Mathf.Max(0, cx - r), x1 = Mathf.Min(w - 1, cx + r);
            int y0 = Mathf.Max(0, cy - r), y1 = Mathf.Min(h - 1, cy + r);
            for (int y = y0; y <= y1; y++)
            {
                int dy = y - cy;
                int row = y * w;
                for (int x = x0; x <= x1; x++)
                {
                    int dx = x - cx;
                    if (dx * dx + dy * dy <= r2) px[row + x] = c32;
                }
            }
        }

        static void DrawDiamond(Color32[] px, int w, int h, int cx, int cy, int r, Color c)
        {
            Color32 c32 = c;
            int x0 = Mathf.Max(0, cx - r), x1 = Mathf.Min(w - 1, cx + r);
            int y0 = Mathf.Max(0, cy - r), y1 = Mathf.Min(h - 1, cy + r);
            for (int y = y0; y <= y1; y++)
            {
                int ay = Mathf.Abs(y - cy);
                int row = y * w;
                for (int x = x0; x <= x1; x++)
                {
                    if (Mathf.Abs(x - cx) + ay <= r) px[row + x] = c32;
                }
            }
        }

        static void DrawStarburst(Color32[] px, int w, int h, int cx, int cy, int rOut, int rIn, int rays, Color c)
        {
            Color32 c32 = c;
            int x0 = Mathf.Max(0, cx - rOut), x1 = Mathf.Min(w - 1, cx + rOut);
            int y0 = Mathf.Max(0, cy - rOut), y1 = Mathf.Min(h - 1, cy + rOut);
            for (int y = y0; y <= y1; y++)
            {
                float dy = y - cy;
                int row = y * w;
                for (int x = x0; x <= x1; x++)
                {
                    float dx = x - cx;
                    float dist = Mathf.Sqrt(dx * dx + dy * dy);
                    if (dist > rOut) continue;
                    float ang = Mathf.Atan2(dy, dx);
                    float wave = 0.5f + 0.5f * Mathf.Cos(ang * rays);
                    float limit = Mathf.Lerp(rIn, rOut, wave * wave);
                    if (dist <= limit) px[row + x] = c32;
                }
            }
        }

        void BuildBannerMeshes()
        {
            Color ironBlack = new Color(0.14f, 0.15f, 0.17f);
            Vector2 armUV = new Vector2(506f / 512f, 0.5f);

            for (int d = 0; d < 5; d++)
            {
                float u0 = (d * 100f + 2f) / 512f;
                float u1 = (d * 100f + 98f) / 512f;
                float v0 = 2f / 256f;
                float v1 = 254f / 256f;

                // 0..4: Dual-side ornate / bridge banner (along sidewalk +-X axis, never into +Z road)
                {
                    var mb = new MB();
                    AddSolidBoxUV(mb, new Vector3(0f, 3.92f, 0f), new Vector3(1.32f, 0.045f, 0.045f), ironBlack, armUV);
                    AddSolidBoxUV(mb, new Vector3(0f, 2.74f, 0f), new Vector3(1.32f, 0.045f, 0.045f), ironBlack, armUV);
                    AddBowedBannerPanel(mb, -0.37f, 2.76f, 3.90f, 0.50f, u0, u1, v0, v1);
                    AddBowedBannerPanel(mb,  0.37f, 2.76f, 3.90f, 0.50f, u0, u1, v0, v1);
                    bannerMeshes[d] = mb.ToMesh($"Banner_Ornate_{d}");
                }

                // 5..9: Single-side roadway cobra banner (projects along +X sidewalk axis)
                {
                    var mb = new MB();
                    AddSolidBoxUV(mb, new Vector3(0.44f, 5.55f, 0f), new Vector3(0.76f, 0.05f, 0.05f), ironBlack, armUV);
                    AddSolidBoxUV(mb, new Vector3(0.44f, 4.10f, 0f), new Vector3(0.76f, 0.05f, 0.05f), ironBlack, armUV);
                    AddBowedBannerPanel(mb, 0.45f, 4.12f, 5.53f, 0.62f, u0, u1, v0, v1);
                    bannerMeshes[5 + d] = mb.ToMesh($"Banner_Cobra_{d}");
                }
            }
        }

        // Box with explicit UV so bracket/arm triangles sample the white swatch column in bannerAtlas
        static void AddSolidBoxUV(MB mb, Vector3 center, Vector3 size, Color col, Vector2 uv)
        {
            Vector3 h = size * 0.5f;
            Vector3[] p =
            {
                center + new Vector3(-h.x, -h.y, -h.z), center + new Vector3( h.x, -h.y, -h.z),
                center + new Vector3( h.x,  h.y, -h.z), center + new Vector3(-h.x,  h.y, -h.z),
                center + new Vector3(-h.x, -h.y,  h.z), center + new Vector3( h.x, -h.y,  h.z),
                center + new Vector3( h.x,  h.y,  h.z), center + new Vector3(-h.x,  h.y,  h.z),
            };
            mb.AddQuad(p[0], p[3], p[2], p[1], Vector3.back,    col * 0.92f, uv, uv, uv, uv);
            mb.AddQuad(p[5], p[6], p[7], p[4], Vector3.forward, col,         uv, uv, uv, uv);
            mb.AddQuad(p[4], p[7], p[3], p[0], Vector3.left,    col * 0.90f, uv, uv, uv, uv);
            mb.AddQuad(p[1], p[2], p[6], p[5], Vector3.right,   col * 0.96f, uv, uv, uv, uv);
            mb.AddQuad(p[3], p[7], p[6], p[2], Vector3.up,      col * 1.06f, uv, uv, uv, uv);
            mb.AddQuad(p[4], p[0], p[1], p[5], Vector3.down,    col * 0.72f, uv, uv, uv, uv);
        }

        // Double-sided slightly bowed banner panel so both directions render cleanly under Cull Back
        static void AddBowedBannerPanel(MB mb, float cx, float yBot, float yTop, float width, float u0, float u1, float v0, float v1)
        {
            float hw = width * 0.5f;
            float yMid = (yBot + yTop) * 0.5f;
            float vMid = (v0 + v1) * 0.5f;
            float zEdge = 0.008f;
            float zMid = 0.026f;

            // Front (+Z) face: lower half & upper half
            mb.AddQuad(
                new Vector3(cx + hw, yBot, zEdge), new Vector3(cx + hw, yMid, zMid),
                new Vector3(cx - hw, yMid, zMid),  new Vector3(cx - hw, yBot, zEdge),
                Vector3.forward, Color.white,
                new Vector2(u0, v0), new Vector2(u0, vMid), new Vector2(u1, vMid), new Vector2(u1, v0));
            mb.AddQuad(
                new Vector3(cx + hw, yMid, zMid),  new Vector3(cx + hw, yTop, zEdge),
                new Vector3(cx - hw, yTop, zEdge), new Vector3(cx - hw, yMid, zMid),
                Vector3.forward, Color.white,
                new Vector2(u0, vMid), new Vector2(u0, v1), new Vector2(u1, v1), new Vector2(u1, vMid));

            // Back (-Z) face: un-mirrored, right-side-up
            mb.AddQuad(
                new Vector3(cx - hw, yBot, -zEdge), new Vector3(cx - hw, yMid, -zMid),
                new Vector3(cx + hw, yMid, -zMid),  new Vector3(cx + hw, yBot, -zEdge),
                Vector3.back, Color.white * 0.94f,
                new Vector2(u0, v0), new Vector2(u0, vMid), new Vector2(u1, vMid), new Vector2(u1, v0));
            mb.AddQuad(
                new Vector3(cx - hw, yMid, -zMid),  new Vector3(cx - hw, yTop, -zEdge),
                new Vector3(cx + hw, yTop, -zEdge), new Vector3(cx + hw, yMid, -zMid),
                Vector3.back, Color.white * 0.94f,
                new Vector2(u0, vMid), new Vector2(u0, v1), new Vector2(u1, v1), new Vector2(u1, vMid));
        }

        void BuildPack1PropMeshes()
        {
            Color ironBlack = new Color(0.13f, 0.14f, 0.16f);
            Color ironChar  = new Color(0.22f, 0.23f, 0.26f);
            Color linerGray = new Color(0.30f, 0.31f, 0.33f);
            Color concrete  = new Color(0.76f, 0.74f, 0.69f);
            Color concDark  = new Color(0.62f, 0.60f, 0.56f);
            Color soil      = new Color(0.24f, 0.18f, 0.13f);
            Color leafDark  = new Color(0.16f, 0.34f, 0.14f);
            Color leafMid   = new Color(0.24f, 0.48f, 0.19f);
            Color leafTop   = new Color(0.38f, 0.62f, 0.25f);
            Color veoLime   = new Color(0.18f, 0.82f, 0.30f);
            Color safetyOrg = new Color(0.96f, 0.36f, 0.05f);
            Color refWhite  = new Color(0.95f, 0.95f, 0.93f);
            Color rubBlack  = new Color(0.10f, 0.10f, 0.11f);

            // ---- 25: Downtown Black Slatted Trash Can
            {
                var mb = new MB();
                mb.AddCyl(new Vector3(0, -0.05f, 0), new Vector3(0, 0.08f, 0), 0.30f, 0.29f, 10, ironBlack, ironChar);
                mb.AddCyl(new Vector3(0, 0.08f, 0), new Vector3(0, 0.80f, 0), 0.24f, 0.25f, 10, linerGray * 0.82f, linerGray);
                for (int i = 0; i < 12; i++)
                {
                    float a = (i / 12f) * Mathf.PI * 2f;
                    Vector3 pos = new Vector3(Mathf.Cos(a) * 0.28f, 0.45f, Mathf.Sin(a) * 0.28f);
                    mb.AddCyl(pos - Vector3.up * 0.37f, pos + Vector3.up * 0.37f, 0.022f, 0.022f, 4, ironBlack, ironChar, false);
                }
                // Rolled rim & domed lid ring with recessed dark opening
                mb.AddCyl(new Vector3(0, 0.80f, 0), new Vector3(0, 0.87f, 0), 0.305f, 0.315f, 10, ironBlack, ironChar);
                mb.AddCyl(new Vector3(0, 0.87f, 0), new Vector3(0, 0.95f, 0), 0.315f, 0.20f, 10, ironChar, ironBlack);
                mb.AddCyl(new Vector3(0, 0.94f, 0), new Vector3(0, 0.955f, 0), 0.16f, 0.16f, 8, rubBlack, rubBlack);
                propMeshes[25] = mb.ToMesh("Prop_TrashCan");
            }

            // ---- 26: Concrete Fluted Planter
            {
                var mb = new MB();
                mb.AddCyl(new Vector3(0, -0.05f, 0), new Vector3(0, 0.12f, 0), 0.30f, 0.26f, 8, concDark, concrete);
                mb.AddCyl(new Vector3(0, 0.12f, 0), new Vector3(0, 0.46f, 0), 0.28f, 0.40f, 8, concrete * 0.94f, concrete);
                mb.AddCyl(new Vector3(0, 0.46f, 0), new Vector3(0, 0.54f, 0), 0.43f, 0.42f, 8, concrete, concDark);
                mb.AddCyl(new Vector3(0, 0.50f, 0), new Vector3(0, 0.56f, 0), 0.36f, 0.34f, 8, soil, soil);
                mb.AddFoliageBlob(new Vector3( 0.00f, 0.72f,  0.00f), new Vector3(0.28f, 0.22f, 0.28f), leafDark, leafMid, leafTop, 1);
                mb.AddFoliageBlob(new Vector3( 0.18f, 0.64f,  0.14f), new Vector3(0.18f, 0.15f, 0.18f), leafDark, leafMid, leafTop, 2);
                mb.AddFoliageBlob(new Vector3(-0.19f, 0.63f, -0.10f), new Vector3(0.19f, 0.15f, 0.19f), leafDark, leafMid, leafTop, 3);
                // Bright flower accents
                mb.AddBox(new Vector3( 0.16f, 0.80f,  0.10f), new Vector3(0.10f, 0.09f, 0.10f), new Color(0.88f, 0.22f, 0.24f));
                mb.AddBox(new Vector3(-0.14f, 0.82f,  0.12f), new Vector3(0.09f, 0.09f, 0.09f), new Color(0.95f, 0.76f, 0.18f));
                mb.AddBox(new Vector3( 0.02f, 0.90f, -0.06f), new Vector3(0.10f, 0.09f, 0.10f), new Color(0.68f, 0.28f, 0.76f));
                mb.AddBox(new Vector3(-0.16f, 0.76f, -0.14f), new Vector3(0.09f, 0.08f, 0.09f), new Color(0.92f, 0.30f, 0.26f));
                mb.AddBox(new Vector3( 0.14f, 0.74f, -0.16f), new Vector3(0.09f, 0.08f, 0.09f), new Color(0.95f, 0.80f, 0.22f));
                propMeshes[26] = mb.ToMesh("Prop_ConcretePlanter");
            }

            // ---- 27: Black Iron Flower Urn
            {
                var mb = new MB();
                mb.AddBox(new Vector3(0, 0.04f, 0), new Vector3(0.40f, 0.12f, 0.40f), ironBlack);
                mb.AddCyl(new Vector3(0, 0.10f, 0), new Vector3(0, 0.26f, 0), 0.14f, 0.09f, 8, ironBlack, ironChar);
                mb.AddCyl(new Vector3(0, 0.26f, 0), new Vector3(0, 0.52f, 0), 0.12f, 0.34f, 10, ironChar, ironBlack);
                mb.AddCyl(new Vector3(0, 0.52f, 0), new Vector3(0, 0.58f, 0), 0.38f, 0.37f, 10, ironBlack, ironChar);
                mb.AddCyl(new Vector3(0, 0.54f, 0), new Vector3(0, 0.60f, 0), 0.31f, 0.30f, 8, soil, soil);
                mb.AddFoliageBlob(new Vector3( 0.00f, 0.74f,  0.00f), new Vector3(0.26f, 0.20f, 0.26f), leafDark, leafMid, leafTop, 7);
                mb.AddFoliageBlob(new Vector3( 0.16f, 0.67f, -0.12f), new Vector3(0.16f, 0.14f, 0.16f), leafDark, leafMid, leafTop, 8);
                mb.AddFoliageBlob(new Vector3(-0.16f, 0.67f,  0.12f), new Vector3(0.16f, 0.14f, 0.16f), leafDark, leafMid, leafTop, 9);
                mb.AddBox(new Vector3( 0.12f, 0.84f,  0.08f), new Vector3(0.10f, 0.09f, 0.10f), new Color(0.95f, 0.36f, 0.62f));
                mb.AddBox(new Vector3(-0.13f, 0.82f, -0.06f), new Vector3(0.09f, 0.09f, 0.09f), new Color(0.96f, 0.84f, 0.24f));
                mb.AddBox(new Vector3( 0.00f, 0.90f,  0.02f), new Vector3(0.09f, 0.09f, 0.09f), new Color(0.96f, 0.96f, 0.94f));
                mb.AddBox(new Vector3(-0.08f, 0.78f,  0.16f), new Vector3(0.08f, 0.08f, 0.08f), new Color(0.95f, 0.38f, 0.64f));
                propMeshes[27] = mb.ToMesh("Prop_IronUrn");
            }

            // ---- 28: Veo Lime-Green / Black Shared E-Scooter
            {
                var mb = new MB();
                // Wheels (rolling along Z axis => cylinder axis along X)
                mb.AddCyl(new Vector3(-0.03f, 0.11f,  0.44f), new Vector3(0.03f, 0.11f,  0.44f), 0.11f, 0.11f, 10, rubBlack, rubBlack);
                mb.AddCyl(new Vector3(-0.03f, 0.11f, -0.44f), new Vector3(0.03f, 0.11f, -0.44f), 0.11f, 0.11f, 10, rubBlack, rubBlack);
                // Low deck + signature Veo lime-green side rails
                mb.AddBox(new Vector3(0f, 0.13f, 0f), new Vector3(0.18f, 0.05f, 0.68f), ironBlack);
                mb.AddBox(new Vector3(-0.095f, 0.135f, 0f), new Vector3(0.028f, 0.055f, 0.70f), veoLime);
                mb.AddBox(new Vector3( 0.095f, 0.135f, 0f), new Vector3(0.028f, 0.055f, 0.70f), veoLime);
                // Rear mudguard
                mb.AddBox(new Vector3(0f, 0.22f, -0.40f), new Vector3(0.09f, 0.04f, 0.22f), veoLime);
                // Front fork & tilted steering column with lime battery tube
                mb.AddCyl(new Vector3(0f, 0.16f, 0.38f), new Vector3(0f, 1.12f, 0.26f), 0.028f, 0.024f, 6, ironBlack, ironChar);
                mb.AddCyl(new Vector3(0f, 0.28f, 0.365f), new Vector3(0f, 0.88f, 0.29f), 0.040f, 0.038f, 6, veoLime, veoLime);
                // T-handlebar + brake grips + headlight
                mb.AddCyl(new Vector3(-0.24f, 1.12f, 0.26f), new Vector3(0.24f, 1.12f, 0.26f), 0.018f, 0.018f, 6, ironBlack, ironBlack);
                mb.AddCyl(new Vector3(-0.26f, 1.12f, 0.26f), new Vector3(-0.18f, 1.12f, 0.26f), 0.024f, 0.024f, 6, veoLime, veoLime);
                mb.AddCyl(new Vector3( 0.18f, 1.12f, 0.26f), new Vector3( 0.26f, 1.12f, 0.26f), 0.024f, 0.024f, 6, veoLime, veoLime);
                mb.AddBox(new Vector3(0f, 1.10f, 0.30f), new Vector3(0.07f, 0.055f, 0.06f), refWhite);
                propMeshes[28] = mb.ToMesh("Prop_VeoScooter");
            }

            // ---- 29: Orange Delineator Cone
            {
                var mb = new MB();
                mb.AddCyl(new Vector3(0, -0.02f, 0), new Vector3(0, 0.06f, 0), 0.21f, 0.19f, 8, rubBlack, rubBlack);
                mb.AddCyl(new Vector3(0, 0.06f, 0), new Vector3(0, 0.68f, 0), 0.075f, 0.060f, 8, safetyOrg, safetyOrg);
                mb.AddCyl(new Vector3(0, 0.68f, 0), new Vector3(0, 0.78f, 0), 0.061f, 0.059f, 8, refWhite, refWhite);
                mb.AddCyl(new Vector3(0, 0.78f, 0), new Vector3(0, 0.85f, 0), 0.058f, 0.056f, 8, safetyOrg, safetyOrg);
                mb.AddCyl(new Vector3(0, 0.85f, 0), new Vector3(0, 0.95f, 0), 0.057f, 0.054f, 8, refWhite, refWhite);
                mb.AddCyl(new Vector3(0, 0.95f, 0), new Vector3(0, 1.05f, 0), 0.053f, 0.044f, 8, safetyOrg, safetyOrg);
                mb.AddBox(new Vector3(0, 1.08f, 0), new Vector3(0.11f, 0.07f, 0.035f), safetyOrg); // grab-top handle
                propMeshes[29] = mb.ToMesh("Prop_DelineatorCone");
            }

            // ---- 30: Interlocking Orange Pedestrian Barricade
            {
                var mb = new MB();
                // Support feet
                mb.AddBox(new Vector3(-0.72f, 0.04f, 0f), new Vector3(0.08f, 0.08f, 0.52f), linerGray);
                mb.AddBox(new Vector3( 0.72f, 0.04f, 0f), new Vector3(0.08f, 0.08f, 0.52f), linerGray);
                // Outer frame (1.80 m x 0.96 m)
                mb.AddBox(new Vector3(0f, 1.00f, 0f), new Vector3(1.80f, 0.08f, 0.06f), safetyOrg);
                mb.AddBox(new Vector3(0f, 0.14f, 0f), new Vector3(1.80f, 0.08f, 0.06f), safetyOrg);
                mb.AddBox(new Vector3(-0.86f, 0.57f, 0f), new Vector3(0.08f, 0.94f, 0.06f), safetyOrg);
                mb.AddBox(new Vector3( 0.86f, 0.57f, 0f), new Vector3(0.08f, 0.94f, 0.06f), safetyOrg);
                // White reflective top strip (front & back)
                mb.AddBox(new Vector3(0f, 0.98f, 0f), new Vector3(1.66f, 0.07f, 0.072f), refWhite);
                // 6 vertical picket slats
                for (int i = 0; i < 6; i++)
                {
                    float x = Mathf.Lerp(-0.62f, 0.62f, i / 5f);
                    mb.AddBox(new Vector3(x, 0.56f, 0f), new Vector3(0.06f, 0.76f, 0.045f), safetyOrg);
                }
                propMeshes[30] = mb.ToMesh("Prop_OrangeBarricade");
            }

            // ---- 31: Orange Construction Barrel / Drum
            {
                var mb = new MB();
                mb.AddCyl(new Vector3(0, -0.02f, 0), new Vector3(0, 0.07f, 0), 0.31f, 0.30f, 10, rubBlack, rubBlack);
                mb.AddCyl(new Vector3(0, 0.07f, 0), new Vector3(0, 0.25f, 0), 0.26f, 0.255f, 10, safetyOrg, safetyOrg);
                mb.AddCyl(new Vector3(0, 0.25f, 0), new Vector3(0, 0.37f, 0), 0.256f, 0.252f, 10, refWhite, refWhite);
                mb.AddCyl(new Vector3(0, 0.37f, 0), new Vector3(0, 0.53f, 0), 0.251f, 0.247f, 10, safetyOrg, safetyOrg);
                mb.AddCyl(new Vector3(0, 0.53f, 0), new Vector3(0, 0.65f, 0), 0.248f, 0.244f, 10, refWhite, refWhite);
                mb.AddCyl(new Vector3(0, 0.65f, 0), new Vector3(0, 0.81f, 0), 0.243f, 0.238f, 10, safetyOrg, safetyOrg);
                mb.AddCyl(new Vector3(0, 0.81f, 0), new Vector3(0, 0.91f, 0), 0.239f, 0.234f, 10, refWhite, refWhite);
                mb.AddCyl(new Vector3(0, 0.91f, 0), new Vector3(0, 0.96f, 0), 0.233f, 0.21f, 10, safetyOrg, safetyOrg);
                mb.AddBox(new Vector3(0, 1.00f, 0), new Vector3(0.14f, 0.08f, 0.045f), safetyOrg); // top handle
                propMeshes[31] = mb.ToMesh("Prop_ConstructionBarrel");
            }

            // ---- 32..34: Cedar Rapids Municipal Rolling Carts (GARBY / CURBY / YARDBY)
            propMeshes[32] = BuildRollingCartMesh("Prop_GarbyCart",
                new Color(0.28f, 0.30f, 0.33f), new Color(0.20f, 0.22f, 0.24f), new Color(0.90f, 0.90f, 0.88f));
            propMeshes[33] = BuildRollingCartMesh("Prop_CurbyCart",
                new Color(0.12f, 0.38f, 0.72f), new Color(0.09f, 0.28f, 0.56f), new Color(0.94f, 0.96f, 0.98f));
            propMeshes[34] = BuildRollingCartMesh("Prop_YardbyCart",
                new Color(0.15f, 0.44f, 0.22f), new Color(0.11f, 0.33f, 0.16f), new Color(0.90f, 0.94f, 0.82f));
        }

        static Mesh BuildRollingCartMesh(string name, Color bodyCol, Color lidCol, Color accentCol)
        {
            var mb = new MB();
            Color rubBlack = new Color(0.10f, 0.10f, 0.11f);

            // Two rear wheels
            mb.AddCyl(new Vector3(-0.30f, 0.11f, -0.22f), new Vector3(-0.24f, 0.11f, -0.22f), 0.11f, 0.11f, 8, rubBlack, rubBlack);
            mb.AddCyl(new Vector3( 0.24f, 0.11f, -0.22f), new Vector3( 0.30f, 0.11f, -0.22f), 0.11f, 0.11f, 8, rubBlack, rubBlack);
            // Tapered wheeled cart body (wider at top)
            mb.AddBox(new Vector3(0f, 0.28f, 0f), new Vector3(0.48f, 0.40f, 0.52f), bodyCol * 0.90f);
            mb.AddBox(new Vector3(0f, 0.72f, 0.01f), new Vector3(0.56f, 0.48f, 0.60f), bodyCol);
            // Upper rim flange
            mb.AddBox(new Vector3(0f, 0.96f, 0.01f), new Vector3(0.60f, 0.06f, 0.64f), lidCol);
            // Hinged sloped lid
            mb.AddBox(new Vector3(0f, 1.02f, 0.00f), new Vector3(0.58f, 0.065f, 0.62f), lidCol * 1.08f);
            mb.AddBox(new Vector3(0f, 1.045f, -0.10f), new Vector3(0.54f, 0.03f, 0.36f), lidCol * 1.12f);
            // Rear handle bar
            mb.AddCyl(new Vector3(-0.26f, 0.98f, -0.34f), new Vector3(0.26f, 0.98f, -0.34f), 0.022f, 0.022f, 6, rubBlack, rubBlack);
            mb.AddBox(new Vector3(-0.24f, 0.97f, -0.30f), new Vector3(0.04f, 0.04f, 0.10f), rubBlack);
            mb.AddBox(new Vector3( 0.24f, 0.97f, -0.30f), new Vector3(0.04f, 0.04f, 0.10f), rubBlack);
            // Front crisp municipal emblem stripe
            mb.AddBox(new Vector3(0f, 0.76f, 0.315f), new Vector3(0.36f, 0.09f, 0.016f), accentCol);
            mb.AddBox(new Vector3(0f, 0.64f, 0.313f), new Vector3(0.24f, 0.045f, 0.014f), accentCol * 0.92f);

            return mb.ToMesh(name);
        }

        // =========================================================================
        // 4. Deterministic Sidewalk Placement (zero UnityEngine.Random!)
        // =========================================================================
        int GeneratePack1FlavorProps()
        {
            int baseCount = props.Length;
            if (baseCount == 0) return 0;

            var added = new List<PropItem>(3000);
            var addedGrid = new Dictionary<long, List<int>>(2048);
            const float AddedCellSize = 8f;

            void RecordAdded(PropItem item)
            {
                int idx = added.Count;
                added.Add(item);
                int cx = Mathf.FloorToInt(item.Pos.x / AddedCellSize);
                int cz = Mathf.FloorToInt(item.Pos.z / AddedCellSize);
                long k = CellKey(cx, cz);
                if (!addedGrid.TryGetValue(k, out var bucket))
                {
                    bucket = new List<int>(4);
                    addedGrid[k] = bucket;
                }
                bucket.Add(idx);
            }

            bool IsClearForFlavor(Vector3 pos, float minExistingDist, float minAddedDist)
            {
                float exSq = minExistingDist * minExistingDist;
                float treeSq = Mathf.Max(minExistingDist, 1.35f) * Mathf.Max(minExistingDist, 1.35f);
                int cx0 = Mathf.FloorToInt((pos.x - 2.5f) / CellSize);
                int cx1 = Mathf.FloorToInt((pos.x + 2.5f) / CellSize);
                int cz0 = Mathf.FloorToInt((pos.z - 2.5f) / CellSize);
                int cz1 = Mathf.FloorToInt((pos.z + 2.5f) / CellSize);

                for (int cx = cx0; cx <= cx1; cx++)
                for (int cz = cz0; cz <= cz1; cz++)
                {
                    if (!cells.TryGetValue(CellKey(cx, cz), out var cell)) continue;
                    var cp = cell.Props;
                    for (int i = 0; i < cp.Count; i++)
                    {
                        ref var ep = ref props[cp[i]];
                        float dx = pos.x - ep.Pos.x, dz = pos.z - ep.Pos.z;
                        if (dx * dx + dz * dz < exSq) return false;
                    }
                    var ct = cell.Trees;
                    for (int i = 0; i < ct.Count; i++)
                    {
                        ref var tr = ref trees[ct[i]];
                        float dx = pos.x - tr.Pos.x, dz = pos.z - tr.Pos.z;
                        if (dx * dx + dz * dz < treeSq) return false;
                    }
                }

                float adSq = minAddedDist * minAddedDist;
                int ax0 = Mathf.FloorToInt((pos.x - minAddedDist) / AddedCellSize);
                int ax1 = Mathf.FloorToInt((pos.x + minAddedDist) / AddedCellSize);
                int az0 = Mathf.FloorToInt((pos.z - minAddedDist) / AddedCellSize);
                int az1 = Mathf.FloorToInt((pos.z + minAddedDist) / AddedCellSize);
                for (int ax = ax0; ax <= ax1; ax++)
                for (int az = az0; az <= az1; az++)
                {
                    if (!addedGrid.TryGetValue(CellKey(ax, az), out var bucket)) continue;
                    for (int i = 0; i < bucket.Count; i++)
                    {
                        var ap = added[bucket[i]].Pos;
                        float dx = pos.x - ap.x, dz = pos.z - ap.z;
                        if (dx * dx + dz * dz < adSq) return false;
                    }
                }
                return true;
            }

            void TryAddFlavor(Vector3 pos, float yawRad, byte kind, byte sub,
                float hr, float hh, float sc, float minExistingDist, float minAddedDist)
            {
                if (!PlayableArea.Contains(pos.x, pos.z) || OnCasinoSite(pos.x, pos.z)) return;
                float fx = pos.x - FiveSeasonsTree.Position.x;
                float fz = pos.z - FiveSeasonsTree.Position.z;
                if (fx * fx + fz * fz < 144f) return; // 12 m clearance around Five Seasons tree
                if (!IsClearForFlavor(pos, minExistingDist, minAddedDist)) return;

                if (kind == 8)
                {
                    if (!SnapScooterToSidewalk(ref pos, yawRad)) return;
                }

                RecordAdded(new PropItem
                {
                    Pos = pos,
                    YawRad = yawRad,
                    Kind = kind,
                    SubType = sub,
                    Style = 0,
                    Broken = false,
                    Matrix = Matrix4x4.TRS(pos, Quaternion.Euler(0f, yawRad * Mathf.Rad2Deg, 0f), Vector3.one),
                    MeshKey = ResolvePropMeshKey(kind, sub),
                    GlowKey = -1,
                    BannerKey = -1,
                    Tall = false,
                    HitRadius = hr,
                    HitHeight = hh,
                    SpeedCost = sc
                });
            }

            static bool SnapScooterToSidewalk(ref Vector3 pos, float yawRad)
            {
                Vector3 towardRoad = new Vector3(Mathf.Sin(yawRad), 0f, Mathf.Cos(yawRad));
                float[] offsets = { 0f, -0.6f, -1.2f, -1.8f, 0.6f };
                for (int k = 0; k < offsets.Length; k++)
                {
                    Vector3 cand = pos + towardRoad * offsets[k];
                    if (Physics.Raycast(new Vector3(cand.x, pos.y + 3.5f, cand.z), Vector3.down, out var hit, 9f,
                            Physics.DefaultRaycastLayers, QueryTriggerInteraction.Ignore))
                    {
                        string n = hit.collider ? hit.collider.name : "";
                        if (n == "Sidewalks" || n == "Plazas")
                        {
                            pos = new Vector3(cand.x, hit.point.y, cand.z);
                            return true;
                        }
                    }
                }
                return false;
            }

            bool NearConstructionZone(float x, float z)
            {
                float d0x = x + 150f, d0z = z - 120f; // City Hall / 1st St NE
                if (d0x * d0x + d0z * d0z <= 140f * 140f) return true;
                float d1x = x + 20f,  d1z = z + 60f;  // 3rd Ave SE / Smulekoffs
                if (d1x * d1x + d1z * d1z <= 120f * 120f) return true;
                float d2x = x + 445f, d2z = z + 190f; // Kingston 2nd Ave SW
                if (d2x * d2x + d2z * d2z <= 140f * 140f) return true;
                return false;
            }

            for (int i = 0; i < baseCount; i++)
            {
                ref var p = ref props[i];
                // Anchor only on streetlights (excluding bridge lamps sub==3) and benches
                if (!((p.Kind == 0 && p.SubType != 3) || p.Kind == 5)) continue;

                // Local +Z faces road, local +-X runs along the sidewalk curb
                Vector3 towardRoad = new Vector3(Mathf.Sin(p.YawRad), 0f, Mathf.Cos(p.YawRad));
                Vector3 alongCurb  = new Vector3(Mathf.Cos(p.YawRad), 0f, -Mathf.Sin(p.YawRad));

                uint h0 = HashU32(Mathf.RoundToInt(p.Pos.x * 10f), Mathf.RoundToInt(p.Pos.z * 10f), i * 17 + 3);
                uint h1 = HashU32(i, p.Kind * 31 + p.SubType, 911);
                uint h2 = HashU32(Mathf.RoundToInt(p.Pos.z * 10f), i + 53, 4729);
                float side = (h0 & 1u) == 0u ? 1f : -1f;

                if (p.Kind == 0 && p.SubType == 0)
                {
                    // Downtown black slatted trash can (48%)
                    if (h0 % 100u < 48u)
                    {
                        Vector3 tp = p.Pos + alongCurb * (side * 1.30f) - towardRoad * 0.16f;
                        TryAddFlavor(tp, p.YawRad, 7, 0, 0.42f, 0.96f, 0.65f, 0.95f, 0.90f);
                    }
                    // Concrete fluted planter or black iron flower urn on opposite side (42%)
                    if ((h0 / 100u) % 100u < 42u)
                    {
                        byte pSub = ((h1 & 1u) == 0u) ? (byte)1 : (byte)2;
                        Vector3 pp = p.Pos - alongCurb * (side * 1.45f) - towardRoad * 0.20f;
                        TryAddFlavor(pp, p.YawRad + Hash01(h1) * 0.4f, 7, pSub, 0.48f, 0.92f, 0.95f, 0.95f, 0.95f);
                    }
                    // Veo lime-green e-scooter corral (11% -> 3 to 5 scooters)
                    if (h1 % 100u < 11u)
                    {
                        int count = 3 + (int)((h1 / 100u) % 3u);
                        Vector3 basePos = p.Pos + alongCurb * (side * 1.45f) - towardRoad * 0.24f;
                        for (int s = 0; s < count; s++)
                        {
                            uint hs = HashU32(i, s, 701);
                            Vector3 sp = basePos + alongCurb * (side * s * 0.58f);
                            float jitterYaw = (Hash01(hs) - 0.5f) * 0.28f; // +-8 deg
                            TryAddFlavor(sp, p.YawRad + jitterYaw, 8, 0, 0.36f, 1.15f, 0.22f, 0.72f, 0.45f);
                        }
                    }
                }
                else if (p.Kind == 5)
                {
                    // Bench trash can (45%)
                    if (h0 % 100u < 45u)
                    {
                        Vector3 tp = p.Pos + alongCurb * (side * 1.35f);
                        TryAddFlavor(tp, p.YawRad, 7, 0, 0.42f, 0.96f, 0.65f, 0.95f, 0.90f);
                    }
                    // Lone parked Veo scooter near bench (8%)
                    if (h1 % 100u < 8u)
                    {
                        Vector3 sp = p.Pos - alongCurb * (side * 1.40f);
                        TryAddFlavor(sp, p.YawRad + (Hash01(h2) - 0.5f) * 0.5f, 8, 0, 0.36f, 1.15f, 0.22f, 0.75f, 0.55f);
                    }
                }

                // Construction cone / barricade / barrel pockets (urban core sub 0 or 1)
                if (p.Kind == 0 && (p.SubType == 0 || p.SubType == 1) &&
                    p.Pos.x >= -900f && p.Pos.x <= 1200f && p.Pos.z >= -1400f && p.Pos.z <= 500f)
                {
                    uint chance = NearConstructionZone(p.Pos.x, p.Pos.z) ? 18u : 3u;
                    if (h2 % 100u < chance)
                    {
                        float dir = (h2 & 256u) == 0u ? 1f : -1f;
                        // 3 orange delineator cones spaced 1.55 m along the curb
                        for (int c = 0; c < 3; c++)
                        {
                            Vector3 cp = p.Pos + alongCurb * (dir * (1.5f + c * 1.55f)) + towardRoad * (c == 1 ? 0.18f : -0.05f);
                            TryAddFlavor(cp, p.YawRad, 9, 0, 0.30f, 1.10f, 0.12f, 0.75f, 0.70f);
                        }
                        // 1..2 interlocking orange pedestrian barricades behind the curb line
                        int barCount = (h2 & 512u) == 0u ? 1 : 2;
                        for (int b = 0; b < barCount; b++)
                        {
                            Vector3 bp = p.Pos + alongCurb * (dir * (2.2f + b * 1.95f)) - towardRoad * 0.45f;
                            TryAddFlavor(bp, p.YawRad, 9, 1, 0.85f, 1.05f, 0.32f, 0.80f, 0.85f);
                        }
                        // 1..2 orange construction barrels at the ends
                        Vector3 br0 = p.Pos + alongCurb * (dir * 0.95f) + towardRoad * 0.22f;
                        TryAddFlavor(br0, p.YawRad, 9, 2, 0.38f, 1.02f, 0.20f, 0.75f, 0.65f);
                        if ((h2 & 1024u) != 0u)
                        {
                            Vector3 br1 = p.Pos + alongCurb * (dir * 5.35f) + towardRoad * 0.22f;
                            TryAddFlavor(br1, p.YawRad, 9, 2, 0.38f, 1.02f, 0.20f, 0.75f, 0.65f);
                        }
                    }
                }

                // GARBY / CURBY / YARDBY residential curbside rolling carts (sub == 2)
                if (p.Kind == 0 && p.SubType == 2 && h0 % 100u < 36u)
                {
                    float offset = 1.9f + Hash01(h1) * 1.8f;
                    Vector3 baseCart = p.Pos + alongCurb * (side * offset) - towardRoad * 0.35f;
                    TryAddFlavor(baseCart, p.YawRad + (Hash01(h2) - 0.5f) * 0.14f, 10, 0, 0.40f, 1.06f, 0.28f, 0.85f, 0.65f);
                    if (h1 % 100u < 75u)
                    {
                        Vector3 curby = baseCart + alongCurb * (side * 0.82f);
                        TryAddFlavor(curby, p.YawRad + (Hash01(h0) - 0.5f) * 0.14f, 10, 1, 0.40f, 1.06f, 0.28f, 0.85f, 0.65f);
                    }
                    if (h2 % 100u < 45u)
                    {
                        Vector3 yardby = baseCart + alongCurb * (side * 1.64f);
                        TryAddFlavor(yardby, p.YawRad + (Hash01(h1) - 0.5f) * 0.14f, 10, 2, 0.40f, 1.06f, 0.28f, 0.85f, 0.65f);
                    }
                }
            }

            if (added.Count == 0) return 0;
            Array.Resize(ref props, baseCount + added.Count);
            for (int i = 0; i < added.Count; i++)
            {
                int idx = baseCount + i;
                props[idx] = added[i];
                GetOrCreateCell(props[idx].Pos).Props.Add(idx);
            }
            return added.Count;
        }

        // =========================================================================
        // 5. Smash Debris Burst for Trash Cans & GARBY/CURBY/YARDBY Carts
        // =========================================================================
        void EmitPack1CartBurst(Vector3 pos, byte kind, byte sub)
        {
            if (!leafPS) return;
            Vector3 center = pos + Vector3.up * 0.65f;
            int count = (kind == 10 && sub == 2) ? 20 : 16;
            for (int i = 0; i < count; i++)
            {
                Color c;
                if (kind == 10 && sub == 2) // YARDBY: yard-clipping leaves
                    c = (i % 2 == 0) ? new Color(0.28f, 0.52f, 0.16f, 0.94f) : new Color(0.46f, 0.56f, 0.22f, 0.92f);
                else if (kind == 10 && sub == 1) // CURBY: blue/white/cardboard recycling bits
                    c = (i % 3 == 0) ? new Color(0.22f, 0.54f, 0.88f, 0.94f) : (i % 3 == 1) ? new Color(0.92f, 0.94f, 0.96f, 0.92f) : new Color(0.72f, 0.56f, 0.36f, 0.92f);
                else // GARBY / Trash Can: crumpled paper & cardboard scraps
                    c = (i % 2 == 0) ? new Color(0.88f, 0.86f, 0.80f, 0.92f) : new Color(0.68f, 0.54f, 0.38f, 0.92f);

                Vector3 off = UnityEngine.Random.insideUnitSphere * 0.42f;
                leafPS.Emit(new ParticleSystem.EmitParams
                {
                    position = center + off,
                    velocity = off.normalized * UnityEngine.Random.Range(2.0f, 5.2f) + Vector3.up * UnityEngine.Random.Range(2.0f, 4.8f),
                    startSize = UnityEngine.Random.Range(0.16f, 0.34f),
                    startLifetime = UnityEngine.Random.Range(0.9f, 1.9f),
                    startColor = c,
                    rotation = UnityEngine.Random.Range(0f, 360f)
                }, 1);
            }
        }
    }
}
