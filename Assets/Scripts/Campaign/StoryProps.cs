using System.Collections.Generic;
using System.Globalization;
using UnityEngine;
using UnityEngine.SceneManagement;

namespace CedarRally
{
    /// <summary>The story's set dressing: Resources/Campaign/story_props.fbx stood where story_props_places.txt says (name x z yaw), the way YardProps does it.
    /// Nothing here has a collider. What the museum's explosion leaves behind (window, stretcher, debris) is only there once it has happened.</summary>
    public static class StoryProps
    {
        static GameObject aftermath;
        public static int Count { get; private set; }

        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.AfterSceneLoad)]
        static void Boot()
        {
            SceneManager.sceneLoaded -= Loaded;
            SceneManager.sceneLoaded += Loaded;
            Loaded(SceneManager.GetActiveScene(), LoadSceneMode.Single);
        }

        public static void Aftermath(bool on) { if (aftermath) aftermath.SetActive(on); }

        static void Loaded(Scene scene, LoadSceneMode mode)
        {
            Count = 0;
            if (scene.name != "DowntownWalk") return;
            var list = Resources.Load<TextAsset>("Campaign/story_props_places");
            var models = Resources.Load<GameObject>("Campaign/story_props");
            if (!list || !models) return;
            Physics.SyncTransforms();
            var root = new GameObject("Story props").transform;
            aftermath = new GameObject("Story aftermath");
            foreach (var line in list.text.Split('\n'))
            {
                var p = line.Split(' ');
                var model = p.Length < 4 ? null : models.transform.Find(p[0]);
                if (!model) continue;
                bool after = p[0] is "WindowFrame" or "Stretcher" || p[0].StartsWith("Debris");
                var go = Object.Instantiate(model.gameObject, after ? aftermath.transform : root);
                go.name = p[0];
                var turn = Quaternion.Euler(0, F(p[3]), 0);
                var at = Places.Floor(new Vector3(F(p[1]), 0, F(p[2])));
                go.transform.SetPositionAndRotation(at + Vector3.up * .02f, turn);
                Count++;
            }
            aftermath.SetActive(false);
            Debug.Log($"[Story] {Count} props");
        }

        static float F(string s) => float.Parse(s, CultureInfo.InvariantCulture);
    }
}
