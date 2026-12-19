using System;
using System.IO;
using System.Linq;
using UnityEditor;
using UnityEngine;

namespace TuringSignalRelay.Editor
{
    public static class Relay3DAssets
    {
        private const string Source = "Assets/Game/Art/Relay3D";
        private const string Destination = "Assets/Game/Resources/Relay3D";

        public static void Prepare()
        {
            Directory.CreateDirectory(Destination);
            AssetDatabase.Refresh();
            foreach (string path in Directory.GetFiles(Source, "*.png", SearchOption.AllDirectories))
            {
                string assetPath = path.Replace('\\', '/');
                AssetDatabase.ImportAsset(assetPath, ImportAssetOptions.ForceSynchronousImport | ImportAssetOptions.ForceUpdate);
                var importer = AssetImporter.GetAtPath(assetPath) as TextureImporter;
                if (importer == null) throw new InvalidOperationException("Expected texture importer for " + assetPath + ", got " + AssetImporter.GetAtPath(assetPath));
                importer.textureType = TextureImporterType.Default;
                importer.mipmapEnabled = true;
                importer.SaveAndReimport();
            }
            foreach (string guid in AssetDatabase.FindAssets("t:Model", new[] { Source }))
            {
                string path = AssetDatabase.GUIDToAssetPath(guid);
                var importer = (ModelImporter)AssetImporter.GetAtPath(path);
                importer.materialImportMode = ModelImporterMaterialImportMode.None;
                importer.importAnimation = path.EndsWith("Rogue.fbx");
                importer.animationType = path.EndsWith("Rogue.fbx") ? ModelImporterAnimationType.Legacy : ModelImporterAnimationType.None;
                if (path.EndsWith("Rogue.fbx"))
                {
                    importer.animationType = ModelImporterAnimationType.Legacy;
                    importer.importAnimation = true;
                    var clips = importer.defaultClipAnimations;
                    foreach (var clip in clips) clip.loopTime = true;
                    importer.clipAnimations = clips;
                }
                importer.SaveAndReimport();
                var original = AssetDatabase.LoadAssetAtPath<GameObject>(path);
                var instance = UnityEngine.Object.Instantiate(original);
                try
                {
                    bool character = path.EndsWith("Rogue.fbx");
                    string texturePath = character ? Source + "/Characters/rogue_texture.png" : Source + "/Environment/hexagons_medieval.png";
                    string materialPath = Destination + (character ? "/Character.mat" : "/Environment.mat");
                    var material = AssetDatabase.LoadAssetAtPath<Material>(materialPath);
                    if (material == null)
                    {
                        material = new Material(Shader.Find("Standard"));
                        AssetDatabase.CreateAsset(material, materialPath);
                    }
                    material.mainTexture = AssetDatabase.LoadAssetAtPath<Texture2D>(texturePath);
                    if (material.mainTexture == null) throw new InvalidOperationException("Missing asset texture " + texturePath);
                    material.SetFloat("_Glossiness", .12f);
                    EditorUtility.SetDirty(material);
                    foreach (var renderer in instance.GetComponentsInChildren<Renderer>())
                        renderer.sharedMaterials = Enumerable.Repeat(material, renderer.sharedMaterials.Length).ToArray();
                    if (character)
                    {
                        var clips = AnimationUtility.GetAnimationClips(original);
                        Debug.Log("RELAY_3D_CLIPS " + string.Join(",", clips.Select(clip => clip.name)));
                        var animation = instance.GetComponent<Animation>() ?? instance.AddComponent<Animation>();
                        foreach (var clip in clips) animation.RemoveClip(clip.name);
                        Add(animation, clips, "Idle", "idle");
                        Add(animation, clips, "Walk", "walking", "walk", "running");
                        Add(animation, clips, "Work", "interact", "use_item", "spellcasting", "punch");
                        Add(animation, clips, "React", "hit", "damage", "idle");
                        animation.playAutomatically = false;
                        animation.clip = animation.GetClip("Idle");
                    }
                    string name = character ? "Character" : Path.GetFileNameWithoutExtension(path);
                    PrefabUtility.SaveAsPrefabAsset(instance, Destination + "/" + name + ".prefab");
                    // RelayArenaArt replaces the legacy board key below. Preserve
                    // the unmodified imported FBX mesh under a distinct exterior key.
                    if (name == "mountain_A_grass")
                    {
                        const string stonePath = Destination + "/MountainSourceStone.mat";
                        var stone = AssetDatabase.LoadAssetAtPath<Material>(stonePath);
                        if (stone == null)
                        {
                            stone = new Material(material.shader);
                            AssetDatabase.CreateAsset(stone, stonePath);
                        }
                        stone.mainTexture = material.mainTexture;
                        stone.color = new Color32(105, 124, 100, 255);
                        stone.SetFloat("_Glossiness", .035f);
                        stone.SetFloat("_SpecularHighlights", 0);
                        stone.SetFloat("_GlossyReflections", 0);
                        stone.EnableKeyword("_SPECULARHIGHLIGHTS_OFF");
                        stone.EnableKeyword("_GLOSSYREFLECTIONS_OFF");
                        EditorUtility.SetDirty(stone);
                        foreach (var renderer in instance.GetComponentsInChildren<Renderer>())
                            renderer.sharedMaterials = Enumerable.Repeat(stone, renderer.sharedMaterials.Length).ToArray();
                        PrefabUtility.SaveAsPrefabAsset(instance, Destination + "/mountain_A_grass_cc0.prefab");
                    }
                }
                finally { UnityEngine.Object.DestroyImmediate(instance); }
            }
            AssetDatabase.SaveAssets();
            RelayArenaArt.Prepare();
            Debug.Log("RELAY_3D_ASSETS_PREPARED");
        }

        private static void Add(Animation animation, AnimationClip[] clips, string name, params string[] candidates)
        {
            AnimationClip clip = null;
            foreach (string candidate in candidates)
            {
                clip = clips.FirstOrDefault(value => value.name.IndexOf(candidate, StringComparison.OrdinalIgnoreCase) >= 0);
                if (clip != null) break;
            }
            if (clip == null) throw new InvalidOperationException("Missing character animation " + name);
            string destination = Destination + "/" + name + ".anim";
            var saved = AssetDatabase.LoadAssetAtPath<AnimationClip>(destination);
            if (saved == null)
            {
                saved = UnityEngine.Object.Instantiate(clip);
                saved.name = name;
                AssetDatabase.CreateAsset(saved, destination);
            }
            else
            {
                EditorUtility.CopySerialized(clip, saved);
                saved.name = name;
            }
            saved.legacy = true;
            saved.wrapMode = WrapMode.Loop;
            EditorUtility.SetDirty(saved);
            animation.AddClip(saved, name);
            animation[name].wrapMode = WrapMode.Loop;
        }
    }
}
