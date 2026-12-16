
using System.Collections.Generic;
using System.Linq;
using UnityEditor;
using UnityEngine;

namespace RelayArenaArtPreview
{
    // Pure editor-time authoring. Models keep the same runtime keys, feet on Y=0,
    // and have no scripts, colliders, new textures, animation, or gameplay components.
    public static class RelayArenaArt
    {
        private const string Destination = "Assets/RelayArenaArtPreview/Prefabs";
        private const string Meshes = "Assets/RelayArenaArtPreview/Meshes";
        private struct Part
        {
            public PrimitiveType kind;
            public Vector3 at, size, rotation;
            public int paint;
        }
        private static Part P(PrimitiveType kind, float x, float y, float z, float sx, float sy, float sz,
            int paint, float rx = 0, float ry = 0, float rz = 0) => new Part {
            kind = kind, at = new Vector3(x, y, z), size = new Vector3(sx, sy, sz),
            rotation = new Vector3(rx, ry, rz), paint = paint
        };
        private const PrimitiveType Box = PrimitiveType.Cube, Tube = PrimitiveType.Cylinder;
        [MenuItem("Tools/Relay Arena Art/Generate Preview Prefabs")]
        public static void Prepare()
        {
            const string root = "Assets/RelayArenaArtPreview";
            if (!AssetDatabase.IsValidFolder(root)) AssetDatabase.CreateFolder("Assets", "RelayArenaArtPreview");
            if (!AssetDatabase.IsValidFolder(Meshes)) AssetDatabase.CreateFolder(root, "Meshes");
            if (!AssetDatabase.IsValidFolder(Destination)) AssetDatabase.CreateFolder(root, "Prefabs");
            var material = new[] {
                Paint("PineTeal",new Color32(50,82,78,255)), Paint("PineSun",new Color32(78,121,110,255)),
                Paint("Basalt",new Color32(84,106,114,255)), Paint("PaleStone",new Color32(137,161,159,255)),
                Paint("Slate",new Color32(45,59,68,255)), Paint("RadioIvory",new Color32(204,192,154,255)),
                Paint("OchreStripe",new Color32(215,150,65,255)), Paint("AquaBeacon",new Color32(103,204,184,255))
            };
            Save("tree_single_A", material, P(Tube,0,.36f,0,.25f,.36f,.25f,4),
                P(Box,0,.95f,0,.69f,.69f,.69f,0,12,43,9), P(Box,0,1.40f,0,.57f,.63f,.57f,0,-12,34,-9),
                P(Box,.04f,1.85f,0,.34f,.54f,.34f,1,15,43,6));
            Save("mountain_A_grass", material, P(Box,-.27f,.50f,0,1.03f,.94f,1.30f,2,12,18,-15),
                P(Box,.37f,.38f,.14f,.81f,.72f,.89f,2,-13,36,18),
                P(Box,-.34f,1.03f,0,.58f,.44f,.67f,3,12,18,-15));
            Save("rock_single_A", material,
                P(Box,0,.47f,0,1.06f,.80f,.85f,2,10,26,-10), P(Box,-.16f,.78f,-.07f,.69f,.28f,.60f,3,12,32,-14));
            Save("crate_A_big", material, P(Box,0,.18f,0,1.36f,.33f,1.04f,4),
                P(Box,0,.55f,0,1.20f,.52f,.91f,0), P(Box,0,.85f,0,1.27f,.13f,1.00f,5),
                P(Box,-.35f,.54f,.47f,.15f,.52f,.06f,6), P(Box,.35f,.54f,.47f,.15f,.52f,.06f,6),
                P(Box,0,.62f,.485f,.32f,.16f,.05f,7));
            Save("building_bridge_A", material, P(Box,0,.16f,0,1.52f,.31f,2.95f,4),
                P(Box,0,.34f,0,1.39f,.10f,2.80f,3), P(Box,-.68f,.50f,0,.13f,.24f,2.60f,0),
                P(Box,.68f,.50f,0,.13f,.24f,2.60f,0),
                P(Box,-.67f,.61f,-1.19f,.18f,.17f,.26f,6), P(Box,.67f,.61f,-1.19f,.18f,.17f,.26f,6),
                P(Box,-.67f,.61f,1.19f,.18f,.17f,.26f,6), P(Box,.67f,.61f,1.19f,.18f,.17f,.26f,6));
            Save("tent", material, P(Box,0,.12f,0,2.35f,.24f,1.57f,4),
                P(Box,0,.67f,0,2.11f,1.0f,1.37f,0),
                P(Box,0,1.31f,.37f,2.24f,.13f,.84f,5,21),
                P(Box,0,1.31f,-.37f,2.24f,.13f,.84f,5,-21),
                P(Box,0,.58f,.72f,.60f,.91f,.08f,4),
                P(Box,-.65f,.81f,.72f,.38f,.23f,.08f,7),
                P(Box,.65f,.81f,.72f,.38f,.23f,.08f,7),
                P(Box,0,1.05f,.72f,1.88f,.055f,.08f,6),
                P(Tube,.81f,1.68f,-.38f,.10f,.58f,.10f,4),
                P(Box,.81f,2.02f,-.38f,.60f,.08f,.10f,3,0,18),
                P(Box,.81f,2.16f,-.38f,.16f,.14f,.16f,7));
            AssetDatabase.SaveAssets();
            Debug.Log("RELAY_ARENA_ART_AUTHORED six prop mesh sets; shared 8 color materials");
        }
        private static Material Paint(string name, Color color)
        {
            var path = Meshes + "/" + name + ".mat";
            var m = AssetDatabase.LoadAssetAtPath<Material>(path);
            if (m == null) {
                m = new Material(Shader.Find("Standard"));
                AssetDatabase.CreateAsset(m, path);
            }
            m.color = color;
            m.SetFloat("_Glossiness", .08f);
            EditorUtility.SetDirty(m);
            return m;
        }
        private static void Save(string key, Material[] materials, params Part[] parts)
        {
            var root = new GameObject(key);
            var staging = new List<GameObject>();
            var submeshes = new List<Mesh>();
            try
            {
                var paints = parts.Select(x => x.paint).Distinct().OrderBy(x => x).ToArray();
                foreach (int paint in paints)
                {
                    var group = new List<CombineInstance>();
                    foreach (var part in parts.Where(x => x.paint == paint))
                    {
                        var temp = GameObject.CreatePrimitive(part.kind);
                        staging.Add(temp);
                        group.Add(new CombineInstance {
                            mesh = temp.GetComponent<MeshFilter>().sharedMesh,
                            transform = Matrix4x4.TRS(part.at, Quaternion.Euler(part.rotation), part.size)
                        });
                    }
                    var submesh = new Mesh();
                    submesh.CombineMeshes(group.ToArray(), true, true);
                    submeshes.Add(submesh);
                }
                var baked = new Mesh { name = "Arena " + key };
                baked.CombineMeshes(submeshes.Select(x => new CombineInstance { mesh = x, transform = Matrix4x4.identity }).ToArray(), false, false);
                baked.RecalculateBounds();
                var path = Meshes + "/" + key + ".asset";
                var asset = AssetDatabase.LoadAssetAtPath<Mesh>(path);
                if (asset == null) { AssetDatabase.CreateAsset(baked, path); asset = baked; }
                else { EditorUtility.CopySerialized(baked, asset); Object.DestroyImmediate(baked); EditorUtility.SetDirty(asset); }
                root.AddComponent<MeshFilter>().sharedMesh = asset;
                root.AddComponent<MeshRenderer>().sharedMaterials = paints.Select(x => materials[x]).ToArray();
                PrefabUtility.SaveAsPrefabAsset(root, Destination + "/" + key + ".prefab");
                if (root.GetComponentsInChildren<Collider>().Length != 0 || asset.vertexCount > 1000)
                    throw new System.InvalidOperationException("Arena model budget failed: " + key);
            }
            finally
            {
                foreach (var temp in staging) Object.DestroyImmediate(temp);
                foreach (var mesh in submeshes) Object.DestroyImmediate(mesh);
                Object.DestroyImmediate(root);
            }
        }
    }
}
