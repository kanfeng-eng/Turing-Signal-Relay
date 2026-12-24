using UnityEngine;

namespace TuringSignalRelay
{
    [ExecuteAlways]
    public sealed class DioramaOptics : MonoBehaviour
    {
        public Material Lens;
        void OnRenderImage(RenderTexture source, RenderTexture destination)
        {
            if (Lens != null) Graphics.Blit(source, destination, Lens);
            else Graphics.Blit(source, destination);
        }
    }
}
