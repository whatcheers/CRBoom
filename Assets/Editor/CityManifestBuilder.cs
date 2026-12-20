using System.Collections.Generic;
using System.IO;
using System.Linq;
using AlliantTower;
using UnityEditor;
using UnityEditor.Build;
using UnityEngine;
using UnityEngine.SceneManagement;

namespace CedarRally.EditorTools
{
    internal static class CityManifestBuilder
    {
        static string Asset(Object obj)
        {
            if (!obj) return "";
            if (AssetDatabase.TryGetGUIDAndLocalFileIdentifier(obj, out string guid, out long id))
                return guid + "/" + id;
            return obj.name;
        }

        internal static string Key(Component item)
        {
            var t = item.transform;
            var key = Hash128.Compute(WorldManifest.WorldId + "/" + item.GetType().Name);
            for (; t; t = t.parent)
            {
                key.Append(t.name);
                // Authored sibling order distinguishes colocated structural pieces.
                key.Append(t.GetSiblingIndex());
                var valuePosition = t.localPosition;
                key.Append(ref valuePosition);
                var valueRotation = t.localRotation;
                key.Append(ref valueRotation);
                var valueScale = t.localScale;
                key.Append(ref valueScale);
            }
            return key.ToString();
        }

        internal static WorldManifest Generate(Scene scene, string version)
        {
            var entries = new List<WorldManifest.Entry>();
            var ids = new HashSet<string>();
            void Add(Component item, Component owner)
            {
                var t = item.transform;
                string id = Key(item);
                if (!ids.Add(id))
                    throw new BuildFailedException("Ambiguous city element at " + t.position + " " + item.name);
                entries.Add(new WorldManifest.Entry {
                    id = id, building = owner ? Key(owner) : id,
                    kind = item.GetType().Name, position = t.position, rotation = t.rotation, scale = t.lossyScale,
                    geometry = item.TryGetComponent<MeshFilter>(out var mesh) && mesh.sharedMesh ? Asset(mesh.sharedMesh) :
                        item.TryGetComponent<MeshCollider>(out var collider) ? Asset(collider.sharedMesh) : "",
                    material = item.TryGetComponent<Renderer>(out var renderer) ? Asset(renderer.sharedMaterial) : ""
                });
            }
            foreach (var root in scene.GetRootGameObjects())
            {
                foreach (var b in root.GetComponentsInChildren<BreakableBuilding>(true)) Add(b, null);
                foreach (var graph in root.GetComponentsInChildren<StructureGraph>(true))
                    Add(graph, graph.GetComponentInParent<BreakableBuilding>(true));
                foreach (var p in root.GetComponentsInChildren<Piece>(true))
                {
                    Component owner = p.GetComponentInParent<BreakableBuilding>(true);
                    if (!owner) owner = p.GetComponentInParent<StructureGraph>(true);
                    Add(p, owner);
                }
                foreach (var car in root.GetComponentsInChildren<RallyCar>(true)) Add(car, null);
            }
            foreach (var path in Directory.GetFiles("Assets/Resources/CityLife", "*.bytes"))
            {
                using var reader = new BinaryReader(File.OpenRead(path));
                string dataset = Path.GetFileNameWithoutExtension(path);
                string magic = new string(reader.ReadChars(4));
                bool tree = magic == "CRTR";
                if (!tree && magic != "CRPR") continue;
                int count = reader.ReadInt32();
                if (count < 0 || reader.BaseStream.Length != 8L + count * (tree ? 24L : 20L))
                    throw new BuildFailedException("Invalid city data " + dataset);
                for (int i = 0; i < count; i++)
                {
                    var pos = new Vector3(reader.ReadSingle(), reader.ReadSingle(), reader.ReadSingle());
                    float value = reader.ReadSingle();
                    float radius = tree ? reader.ReadSingle() : 0;
                    var variant = reader.ReadUInt32();
                    byte arch = (byte)variant;
                    float yaw = tree ? ((variant >> 8) & 255) * (360f / 255f) : value * Mathf.Rad2Deg;
                    entries.Add(new WorldManifest.Entry {
                        id = WorldManifest.InstanceId(dataset, i), kind = tree ? "Tree" : "Prop",
                        geometry = dataset + "/" + i, material = variant.ToString(), position = pos,
                        rotation = Quaternion.Euler(0, yaw, 0),
                        scale = tree ? CityLifeManager.TreeScale(ref arch, ref value, radius) : Vector3.one
                    });
                }
            }
            return new WorldManifest { contentVersion = version,
                elements = entries.OrderBy(e => e.id, System.StringComparer.Ordinal).ToArray() };
        }
    }
}




