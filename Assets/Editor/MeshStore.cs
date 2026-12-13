using UnityEngine;

namespace AlliantTower.EditorTools
{
    /// <summary>One binary file holding all the meshes the scene builder makes. As text they would be several times larger.</summary>
    [PreferBinarySerialization]
    public class MeshStore : ScriptableObject { }
}
