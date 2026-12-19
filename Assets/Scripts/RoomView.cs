using UnityEngine;

namespace AlliantTower
{
    /// <summary>Furniture is only drawn near the camera. The rooms themselves always are, or you could see through the buildings.</summary>
    public class RoomView : MonoBehaviour
    {
        public float furnitureReach = 130;
        public BuildingInterior[] all;
        static readonly int Reach = Shader.PropertyToID("_RoomSunReach");
        int next;

        void Start() { for (int i = 0; i < all.Length; i++) Check(i); }

        void Update()
        {
            Shader.SetGlobalFloat(Reach, QualitySettings.shadowDistance);
            for (int i = 0; i < 60 && i < all.Length; i++) { Check(next); next = (next + 1) % all.Length; }
        }

        void Check(int i)
        {
            var b = all[i];
            if (b && b.enabled && Camera.main) b.furniture.enabled = b.furniture.bounds.SqrDistance(Camera.main.transform.position) < furnitureReach * furnitureReach;
        }
    }
}
