namespace CedarRally
{
    /// <summary>
    /// What the city gives up while the giant walks, so the frame rate holds. Read only while CamBotRaid.Active: normal play and
    /// the rival are untouched. Not constants, so a test can try other values.
    /// </summary>
    public static class CamBotLoad
    {
        public static int Structural = 500, Fragments = 300;                      // bodies PhysX may carry at once (usually 1000 and 800)
        public static int TrimSlack = 60;                                         // bodies over budget before the trim runs
        public static float MaxDelta = 0;                                         // s: the most time one frame makes up, 0 as usual. Low values play in slow motion
        public static float FarSettle = 50;                                       // m: pieces farther than this stop once slow, 0 never
        public static float PieceShadow = 50;                                     // m: loose fragments farther than this cast none, 0 all cast
        public static float RubbleShadow = 50;                                    // m: resting rubble farther than this casts none, 0 all cast
        public static int Cascades = 2;                                           // shadow cascades, 0 as the preset has it
    }
}
