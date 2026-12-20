using System;
using UnityEngine;

namespace CedarRally
{
    [Serializable]
    public sealed class WorldManifest
    {
        public const string WorldId = "CedarRapids/Downtown";
        public string world = WorldId, contentVersion;
        public Entry[] elements;

        [Serializable]
        public struct Entry
        {
            public string id, building, kind, geometry, material;
            public Vector3 position, scale;
            public Quaternion rotation;
        }

        public static string FractureId(string parent, uint revision, uint part) =>
            Hash128.Compute($"{parent}/{revision}/{part}").ToString();

        public static string InstanceId(string dataset, int record) =>
            Hash128.Compute($"{WorldId}/CityLife/{dataset}/{record}").ToString();
    }
}
