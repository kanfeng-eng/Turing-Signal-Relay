using System;
using System.Linq;
using System.Reflection;
using UnityEngine;

namespace TuringSignalRelay.Editor
{
    public static class MarchMountainAcceptance
    {
        public static void Run()
        {
            ObserverInteractionChecks.Run();
            BoardReliefAcceptance.Run();
            var root=new GameObject("mountain exterior acceptance");
            Mesh mesh=null; Material material=null;
            try
            {
                var shader=Resources.Load<Shader>("EstuaryPalette");
                Need(shader!=null,"Mountain shader asset missing");
                material=new Material(shader);
                var type=typeof(ObserverWorld3D).Assembly.GetType("TuringSignalRelay.EstuaryBackdrop",true);
                var build=type.GetMethod("Build",BindingFlags.Static|BindingFlags.NonPublic,null,new[] {typeof(Transform),typeof(float),typeof(float),typeof(Material)},null);
                mesh=(Mesh)build.Invoke(null,new object[]{root.transform,96f,96f,material});
                Need(mesh!=null && mesh.triangles.Length/3>=768 && mesh.triangles.Length/3<=4096,"Unexpected connected ridge mesh");
                var prefab=Resources.Load<GameObject>("Relay3D/mountain_A_grass_cc0");
                Need(prefab!=null,"KayKit mountain prefab missing");
                var assets=prefab.GetComponentsInChildren<MeshFilter>(true).Select(x=>x.sharedMesh).Where(x=>x!=null).ToArray();
                var children=root.GetComponentsInChildren<Transform>(true)
                    .Where(x=>x.name.StartsWith("KayKit mountain_A_grass #",StringComparison.Ordinal)).ToArray();
                Need(children.Length==4,"Expected all four source-model mountain instances");
                int totalImported=0;
                foreach(var child in children)
                {
                    Need(child.gameObject.activeInHierarchy,"Imported mountain is inactive");
                    var matched=child.GetComponentsInChildren<MeshFilter>(true)
                        .Where(x=>x.sharedMesh!=null && assets.Contains(x.sharedMesh) && UnityEditor.AssetDatabase.GetAssetPath(x.sharedMesh)=="Assets/Game/Art/Relay3D/Environment/mountain_A_grass.fbx").ToArray();
                    Need(matched.Length>0,"Mountain geometry does not reference source prefab");
                    totalImported += matched.Sum(x=>Enumerable.Range(0,x.sharedMesh.subMeshCount).Sum(sub=>(int)x.sharedMesh.GetIndexCount(sub)/3));
                    var rs=child.GetComponentsInChildren<Renderer>();
                    Need(rs.Length>0,"Mountain not rendered");
                    Bounds b=rs[0].bounds;
                    foreach(var r in rs) b.Encapsulate(r.bounds);
                    Need(b.max.x<=.01f || b.max.z<=.01f || b.min.x>=95.99f || b.min.z>=95.99f,
                         "Imported exterior prop footprint would overlap the board: "+child.name+" "+b);
                }
                Need(!root.GetComponentsInChildren<Collider>(true).Any(x=>x.enabled),"Exterior collider enabled");
                Debug.Log("MARCH_MOUNTAIN_GEOMETRY_PASS continuousTriangles="+mesh.triangles.Length/3+
                          " KayKitInstances="+children.Length+" importedTriangles="+totalImported);
            }
            finally
            {
                if(mesh!=null) UnityEngine.Object.DestroyImmediate(mesh);
                if(material!=null) UnityEngine.Object.DestroyImmediate(material);
                UnityEngine.Object.DestroyImmediate(root);
            }
        }
        private static void Need(bool ok, string s) { if(!ok) throw new InvalidOperationException(s); }
    }
}
