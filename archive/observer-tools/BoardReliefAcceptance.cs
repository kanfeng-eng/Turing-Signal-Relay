using System;
using System.Linq;
using System.Reflection;
using UnityEngine;

namespace TuringSignalRelay.Editor
{
    public static class BoardReliefAcceptance
    {
        public static void Run()
        {
            var parent = new GameObject("isolated presentation acceptance");
            Material material = null;
            Mesh mesh = null;
            try
            {
                var c = parent.AddComponent<ObserverController>();
                c.enabled = false;
                c.LoadDemo();
                var frame = c.Frame;
                var map = (int[])frame.terrain.Clone();
                var model = typeof(ObserverWorld3D).Assembly.GetType("TuringSignalRelay.EstuaryBoardRelief", true);
                const BindingFlags hidden = BindingFlags.Static | BindingFlags.NonPublic;
                var treeFn = model.GetMethod("RetiredTree", hidden);
                var buildFn = model.GetMethod("Build", hidden);
                var retired = (Vector2Int)treeFn.Invoke(null, new object[] { frame });
                Assert(retired == new Vector2Int(28, 25), "Unexpected fixture retired tree: " + retired);
                int trees = 0, after = 0;
                for (int z = 0; z < frame.height; z++) for (int x = 0; x < frame.width; x++)
                    if (map[z * frame.width + x] == 0 && (17*x + 31*z) % 139 == 0)
                    { trees++; if (x != retired.x || z != retired.y) after++; }
                Assert(trees == 51 && after == 50, "Expected one quarantined decor tree");
                var shader = Resources.Load<Shader>("EstuaryPalette");
                Assert(shader != null, "A existing shader missing");
                material = new Material(shader);
                mesh = (Mesh)buildFn.Invoke(null, new object[] { parent.transform, frame, retired, material });
                Assert(mesh != null && mesh.vertexCount > 0 && mesh.subMeshCount == 1, "Expected one populated mesh");
                Assert(parent.GetComponentsInChildren<MeshRenderer>(true).Length == 1, "Mesh not batched");
                Assert(parent.GetComponentsInChildren<Collider>(true).Length == 0, "Decoration has a collider");
                Assert(map.SequenceEqual(frame.terrain), "Authoritative terrain changed");
                var tris = mesh.triangles;
                var vs = mesh.vertices;
                int samples = 0;
                for(int i=0; i<tris.Length; i+=3)
                {
                    var a=vs[tris[i]]; var b=vs[tris[i+1]]; var d=vs[tris[i+2]];
                    for (int k=0;k<=4;k++) for (int l=0;l+k<=4;l++)
                    {
                        var q=a+(b-a)*(k*.25f)+(d-a)*(l*.25f);
                        int x=Mathf.FloorToInt(q.x), z=Mathf.FloorToInt(q.z);
                        Assert(x>=0 && x<frame.width && z>=0 && z<frame.height, "Not inside board");
                        Assert(map[z*frame.width+x]!=1,"Overlay intersects existing road at "+x+","+z);
                        Assert(q.y<.74f,"Overlay taller than the low-profile limit");
                        samples++;
                    }
                }
                var publicMap=System.IO.Path.GetFullPath(System.IO.Path.Combine(Application.dataPath,"../../../../源码/fixtures/world/map-v1.json"));
                var actual=JsonUtility.FromJson<RelayMapData>(System.IO.File.ReadAllText(publicMap));
                var actualTerrain=actual.rows.SelectMany(row=>row.Select(ch=>ch-'0')).ToArray();
                var standard=new ObserverFrame {width=actual.width, height=actual.height, terrain=actualTerrain};
                var standardRetired=(Vector2Int)treeFn.Invoke(null,new object[]{standard});
                Assert(standardRetired == new Vector2Int(15,68),"Unexpected standard map retired tree");
                var more=(Mesh)buildFn.Invoke(null,new object[]{parent.transform,standard,standardRetired,material});
                try
                {
                    Assert(more!=null && more.triangles.Length/3==98,"Expected two low rocky caps on the dense-road standard map");
                    foreach(var q in more.vertices)
                    {
                        int x=Mathf.FloorToInt(q.x),z=Mathf.FloorToInt(q.z);
                        Assert(actualTerrain[z*standard.width+x]==3,"Standard map prop must stay on the mountain footprint");
                    }
                    Debug.Log("BOARD_RELIEF_STANDARD_MAP_PASS triangles=98 retired="+standardRetired);
                }
                finally { if(more!=null) UnityEngine.Object.DestroyImmediate(more); }

                var onlyRoad=new ObserverFrame { width=12, height=12, terrain=Enumerable.Repeat(1,144).ToArray() };
                var none=(Vector2Int)treeFn.Invoke(null,new object[]{onlyRoad});
                Assert(none == new Vector2Int(-1,-1),"Unexpected tree on empty board");
                Assert(buildFn.Invoke(null,new object[]{parent.transform,onlyRoad,none,material})==null,"No-valid-terrain fallback must add no mesh");
                Debug.Log("BOARD_RELIEF_GEOMETRY_PASS vertices="+vs.Length+" triangles="+(tris.Length/3)+
                          " samples="+samples+" boardTrees="+trees+"->"+after+" retired="+retired);
            }
            finally
            {
                if(mesh != null) UnityEngine.Object.DestroyImmediate(mesh);
                if(material != null) UnityEngine.Object.DestroyImmediate(material);
                UnityEngine.Object.DestroyImmediate(parent);
            }
        }
        private static void Assert(bool ok, string message) { if(!ok) throw new InvalidOperationException(message); }
    }
}
