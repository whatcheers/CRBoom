using UnityEngine;

namespace AlliantTower
{
    /// <summary>
    /// Low, Medium, High and Ultra from the display settings page. Ultra is the project's own quality level.
    /// The first time the game runs it picks Ultra on a card with 10 GB or more, and Medium otherwise.
    /// </summary>
    public static class GraphicsPreset
    {
        public static readonly string[] Labels = { "LOW", "MEDIUM", "HIGH", "ULTRA" };
        const string Pref = "CRBoom_Quality";
        const int Medium = 1, Ultra = 3, UltraMegabytes = 10000;

        struct Level { public float shadows; public int cascades, smoothing, textureLimit; public float textureMegabytes; public ShadowQuality kind; public ShadowResolution detail; }

        static readonly Level[] Levels =
        {
            new Level { shadows = 80,  cascades = 2, smoothing = 0, textureLimit = 1, textureMegabytes = 512,  kind = ShadowQuality.HardOnly, detail = ShadowResolution.Medium },
            new Level { shadows = 180, cascades = 2, smoothing = 0, textureLimit = 0, textureMegabytes = 768,  kind = ShadowQuality.All,      detail = ShadowResolution.High },
            new Level { shadows = 320, cascades = 4, smoothing = 2, textureLimit = 0, textureMegabytes = 1024, kind = ShadowQuality.All,      detail = ShadowResolution.High },
            new Level { shadows = 500, cascades = 4, smoothing = 2, textureLimit = 0, textureMegabytes = 1536, kind = ShadowQuality.All,      detail = ShadowResolution.VeryHigh },
        };

        public static int Current { get; private set; } = Ultra;
        public static float ShadowDistance => Levels[Current].shadows;

        /// <summary>The saved choice, or -crQuality 0 to 3 for a test run.</summary>
        public static void Load()
        {
            var args = System.Environment.GetCommandLineArgs();
            int i = System.Array.IndexOf(args, "-crQuality");
            if (i >= 0 && i + 1 < args.Length && int.TryParse(args[i + 1], out int asked)) { Apply(asked); return; }
            Apply(PlayerPrefs.GetInt(Pref, SystemInfo.graphicsMemorySize >= UltraMegabytes ? Ultra : Medium));
        }

        public static void Choose(int level)
        {
            Apply(level);
            PlayerPrefs.SetInt(Pref, Current);
        }

        static void Apply(int level)
        {
            Current = Mathf.Clamp(level, 0, Levels.Length - 1);
            var l = Levels[Current];
            var player = CedarRally.Player.Instance;
            bool mounted = player && player.Now == CedarRally.Player.State.Artillery;   // the gun sight shortens shadows until dismount
            QualitySettings.shadowDistance = mounted ? Mathf.Min(l.shadows, QualitySettings.shadowDistance) : l.shadows;
            QualitySettings.shadowCascades = l.cascades;
            QualitySettings.shadows = l.kind;
            QualitySettings.shadowResolution = l.detail;
            QualitySettings.antiAliasing = l.smoothing;
            QualitySettings.globalTextureMipmapLimit = l.textureLimit;
            QualitySettings.streamingMipmapsActive = true;
            QualitySettings.streamingMipmapsMemoryBudget = l.textureMegabytes;
            Debug.Log($"[Graphics] {Labels[Current]}, {SystemInfo.graphicsMemorySize} MB card");
        }
    }
}
