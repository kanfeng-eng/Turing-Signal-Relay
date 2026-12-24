using System.IO;
using UnityEngine;
using UnityEditor;

namespace TuringSignalRelay.Editor
{
    public static class WorkshopAtlas
    {
        // RGB grain modulates the miniature's paint. Alpha is roughness. The brass swatch selects metal.
        [MenuItem("Turing Signal Relay/Diorama/Bake workshop atlas")]
        public static void Bake()
        {
            const string file = "Assets/Game/Resources/Relay3D_Diorama/Workshop.png";
            var tex = new Texture2D(1024,1024,TextureFormat.RGBA32,false);
            var pixels = new Color32[1024*1024];
            var rng = new System.Random(307);
            float[] finish = { .82f, .27f, .54f, .44f, .91f, .25f, .7f, .84f };
            for (int y=0; y<1024; y++)
            for (int x=0; x<1024; x++)
            {
                int f = x/256 + y/512*4;
                float u=(x%256)/256f, v=(y%512)/512f;
                float variation = Mathf.PerlinNoise(u*12,v*16) - .5f;
                float grain = (float)rng.NextDouble()-.5f;
                float detail = variation*.11f + grain*.085f;
                if(f==0) detail += .045f*Mathf.Sin(x*1.57f)*Mathf.Sin(y*1.57f);
                if(f==1) detail += .036f*Mathf.Sin(y*1.7f+u*7);
                if(f==3)
                {
                    float vein = v + .038f*Mathf.PerlinNoise(u*4,v*9);
                    detail += .1f*Mathf.Sin(vein*244) + .058f*Mathf.Sin(vein*580);
                }
                if(f==7 || f==4) detail += .17f*variation + .092f*grain;
                float grey=.89f+detail;
                pixels[y*1024+x]=new Color(grey,grey,grey,Mathf.Clamp01(finish[f]+detail*.42f));
            }
            tex.SetPixels32(pixels);
            File.WriteAllBytes(file,tex.EncodeToPNG());
            Object.DestroyImmediate(tex);
            AssetDatabase.ImportAsset(file, ImportAssetOptions.ForceSynchronousImport);
            var importer = (TextureImporter)AssetImporter.GetAtPath(file);
            importer.textureCompression = TextureImporterCompression.CompressedHQ;
            importer.alphaIsTransparency = false;
            importer.sRGBTexture = false;
            importer.mipmapEnabled = true;
            importer.maxTextureSize = 1024;
            importer.SaveAndReimport();
            Debug.Log("DIORAMA_ATLAS_OK");
        }
    }
}
