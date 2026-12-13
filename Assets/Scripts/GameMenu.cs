using UnityEngine;
using UnityEngine.SceneManagement;

namespace AlliantTower
{
    /// <summary>Esc pauses and offers Resume, Restart and Quit. It creates itself, so no scene needs it.</summary>
    public class GameMenu : MonoBehaviour
    {
        public static bool Open { get; private set; }

        /// <summary>Makes on-screen text the same size on every monitor.</summary>
        public static void ScaleGUI() => GUI.matrix = Matrix4x4.Scale(Vector3.one * Scale);
        static float Scale => Mathf.Max(1, Screen.height / 900f);

        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.AfterSceneLoad)]
        static void Create()
        {
            Open = false;
            Time.timeScale = 1;
            DontDestroyOnLoad(new GameObject("Game Menu").AddComponent<GameMenu>().gameObject);
        }

        void Update() { if (Input.GetKeyDown(KeyCode.Escape)) Show(!Open); }

        static void Show(bool open)
        {
            Open = open;
            Time.timeScale = open ? 0 : 1;
        }

        void OnGUI()
        {
            if (!Open) return;
            ScaleGUI();
            float w = Screen.width / Scale, h = Screen.height / Scale;
            GUI.Box(new Rect(0, 0, w, h), GUIContent.none);
            GUILayout.BeginArea(new Rect(w / 2 - 130, h / 2 - 110, 260, 220), "CRBoom", GUI.skin.window);
            GUILayout.Space(10);
            if (GUILayout.Button("Resume", GUILayout.Height(45))) Show(false);
            if (GUILayout.Button("Restart", GUILayout.Height(45))) { Show(false); SceneManager.LoadScene(SceneManager.GetActiveScene().name); }
            if (GUILayout.Button("Quit", GUILayout.Height(45))) Application.Quit();
            GUILayout.EndArea();
        }
    }
}
