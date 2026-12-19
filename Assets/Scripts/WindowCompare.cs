using UnityEngine;

namespace AlliantTower
{
    /// <summary>G swaps the downtown buildings between the old painted windows and the new ones.</summary>
    public class WindowCompare : MonoBehaviour
    {
        [System.Serializable]
        public class Entry { public MeshRenderer renderer; public Mesh oldMesh, newMesh; public Material[] oldMaterials, newMaterials; public BreakableBuilding building; }
        public Entry[] entries;
        public bool ShowNew { get; private set; } = true;
        float labelUntil;

        void Start() { labelUntil = Time.unscaledTime + 12; }

        public void Show(bool fresh)
        {
            ShowNew = fresh;
            labelUntil = Time.unscaledTime + 3;
            foreach (var e in entries)
            {
                if (!e.renderer || e.building.Started) continue;                  // already in pieces
                e.renderer.GetComponent<MeshFilter>().sharedMesh = fresh ? e.newMesh : e.oldMesh;
                e.renderer.reflectionProbeUsage = fresh ? UnityEngine.Rendering.ReflectionProbeUsage.BlendProbes : UnityEngine.Rendering.ReflectionProbeUsage.Off;
                e.renderer.sharedMaterials = fresh ? e.newMaterials : e.oldMaterials;
            }
        }

        void Update() { if (Input.GetKeyDown(KeyCode.G)) Show(!ShowNew); }

        void OnGUI()
        {
            if (Time.unscaledTime > labelUntil) return;
            var style = new GUIStyle(GUI.skin.box) { fontSize = Screen.height / 45 };
            GUI.Box(new Rect(Screen.width * .35f, Screen.height * .12f, Screen.width * .3f, Screen.height * .045f), (ShowNew ? "NEW windows" : "OLD windows") + "   [G] swap", style);
        }
    }
}
