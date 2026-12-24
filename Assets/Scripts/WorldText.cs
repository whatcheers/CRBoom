using UnityEngine;

/// <summary>Gives a sign's WorldText material the font's atlas, which only exists while the game runs.</summary>
[ExecuteAlways, RequireComponent(typeof(TextMesh), typeof(MeshRenderer))]
public sealed class WorldText : MonoBehaviour
{
    static readonly int Atlas = Shader.PropertyToID("_MainTex");

    void OnEnable() { Font.textureRebuilt += Rebuilt; Apply(); }
    void Start() => Apply();
    void OnDisable() => Font.textureRebuilt -= Rebuilt;
    void Rebuilt(Font font) { if (font == GetComponent<TextMesh>().font) Apply(); }

    void Apply()
    {
        var font = GetComponent<TextMesh>().font;
        if (!font || !font.material || !font.material.mainTexture) return;
        var block = new MaterialPropertyBlock();
        block.SetTexture(Atlas, font.material.mainTexture);
        GetComponent<MeshRenderer>().SetPropertyBlock(block);
    }
}
