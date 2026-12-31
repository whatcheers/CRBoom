using UnityEngine;

namespace AlliantTower
{
    // The scene stores these numbers: add new ones at the end
    public enum BuildingType : byte { Frame, House, Brick, Shed, Mill }

    /// <summary>How each type of building breaks. One file for the whole city: Resources/BuildingTypes.asset.</summary>
    [CreateAssetMenu(menuName = "CRBoom/Building Types")]
    public class BuildingTypes : ScriptableObject
    {
        [System.Serializable]
        public class Settings
        {
            public string name;
            [Tooltip("What the broken faces and the rubble are made of.")]
            public Material broken;
            [Tooltip("The ground left under it.")]
            public Material pad;
            [Tooltip("Damage a column takes before it breaks.")]
            public float column = 260;
            [Tooltip("Damage a floor or roof piece takes before it breaks.")]
            public float slab = 300;
            [Tooltip("Share of one storey's columns that can go before the building gives way there.")]
            [Range(.05f, 1)] public float storeyFails = .34f;
            [Tooltip("How well the frame stands up to debris landing on it.")]
            public float crushResistance = 1;
            [Tooltip("Most pieces it is cut into. A lower limit makes larger pieces.")]
            public int maxPieces = 1500;
        }

        [Tooltip("In the order of BuildingType.")]
        public Settings[] types = new Settings[0];

        static BuildingTypes all;
        static BuildingTypes All => all ? all : all = Resources.Load<BuildingTypes>("BuildingTypes");
        public static Settings Of(BuildingType type) => All.types[(int)type];
    }
}
