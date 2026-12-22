using System.Linq;
using Unity.Netcode;
using UnityEngine;

namespace CedarRally
{
    /// <summary>The rival developer: the computer you play against in a match alone. Puts one body in the city, gives it a brain, and takes it away when you go online.</summary>
    public sealed class Rival : MonoBehaviour
    {
        static Rival instance;
        static readonly Color Suit = new(1f, .42f, .36f);
        Player body;
        BotBrain brain;

        public static Player Body => instance ? instance.body : null;
        public static BotBrain Brain => instance ? instance.brain : null;
        internal static bool Is(Player player) => instance && player && player == instance.body;
        static bool Networked => NetworkManager.Singleton && NetworkManager.Singleton.IsListening;

        /// <summary>Puts it there if it is not. The match decides where it stands.</summary>
        internal static void Ensure()
        {
            var me = Player.Instance;
            if (Networked || !me || !Player.Template) return;
            if (!instance)
            {
                instance = new GameObject("Rival").AddComponent<Rival>();
                DontDestroyOnLoad(instance.gameObject);
            }
            if (instance.body) return;
            var body = Instantiate(Player.Template, me.DowntownStart, Quaternion.identity);
            body.name = "The rival developer";
            body.keyboard = false;
            var custom = SwapBody(body);                                          // her own model, before Awake caches the bones
            body.gameObject.SetActive(true);                                      // registers itself under a free ID
            instance.body = body;
            instance.brain = body.gameObject.AddComponent<BotBrain>();
            instance.brain.skill = BotSkill.At(BotSkill.Level);
            if (custom) return;
            var tint = new MaterialPropertyBlock();
            foreach (var r in body.GetComponentsInChildren<SkinnedMeshRenderer>())
            {
                r.GetPropertyBlock(tint);
                tint.SetColor("_Color", Suit);
                r.SetPropertyBlock(tint);
            }
        }

        /// <summary>Replaces the player's model under an inactive clone with the BlackJacket one. False when the prefab is missing.</summary>
        static bool SwapBody(Player clone)
        {
            var prefab = Resources.Load<GameObject>("RivalBody");
            if (!prefab || !prefab.TryGetComponent(out Animator source) || !clone.TryGetComponent(out Animator rig)) return false;
            foreach (var child in clone.transform.Cast<Transform>().ToArray())
                if (child.name == "Armature" || child.GetComponentInChildren<SkinnedMeshRenderer>(true))
                {
                    child.SetParent(null);
                    DestroyImmediate(child.gameObject);
                }
            var model = Instantiate(prefab);                                      // whole, so the mesh keeps pointing at its own bones
            foreach (var child in model.transform.Cast<Transform>().ToArray()) child.SetParent(clone.transform, false);
            Destroy(model);
            rig.avatar = source.avatar;
            rig.Rebind();
            return true;
        }

        void Update()
        {
            if (Networked && body) Destroy(body.gameObject);
            if (brain) brain.skill = BotSkill.At(BotSkill.Level);
        }
    }
}
