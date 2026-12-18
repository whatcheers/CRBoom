using UnityEngine;
using UnityEngine.Rendering;

namespace CedarRally
{
    // Keep UI at desktop resolution. Only the wide panorama gets upscaled.
    sealed class SummitPanorama
    {
        Camera source, output;
        RenderTexture scene;
        CommandBuffer present;

        public void Show(Camera lens, bool wide)
        {
            if (!wide || Screen.height <= 1440) { Release(); return; }
            int width = Mathf.RoundToInt(Screen.width * (1440f / Screen.height));
            if (scene && scene.width == width) return;
            Release();
            if (lens.targetTexture) return;
            source = lens;
            scene = new RenderTexture(width,1440,24,
                lens.allowHDR ? RenderTextureFormat.DefaultHDR : RenderTextureFormat.Default)
                { name = "Summit wide view", filterMode = FilterMode.Bilinear };
            scene.Create();
            source.targetTexture = scene;
            output = new GameObject("Summit display").AddComponent<Camera>();
            output.depth = source.depth + 1;
            output.cullingMask = 0;
            output.clearFlags = CameraClearFlags.Nothing;
            output.allowHDR = output.allowMSAA = false;
            output.useOcclusionCulling = false;
            present = new CommandBuffer { name = "Present summit view" };
            present.Blit(scene, BuiltinRenderTextureType.CameraTarget);
            output.AddCommandBuffer(CameraEvent.AfterEverything, present);
        }

        public void Release()
        {
            if (!scene) return;
            if (source && source.targetTexture == scene) source.targetTexture = null;
            if (output)
            {
                output.enabled = false;
                output.RemoveCommandBuffer(CameraEvent.AfterEverything, present);
                Object.Destroy(output.gameObject);
            }
            present.Release();
            scene.Release();
            Object.Destroy(scene);
            scene = null;
        }
    }
}
