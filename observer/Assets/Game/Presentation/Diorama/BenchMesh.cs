using System.Collections.Generic;
using UnityEngine;

namespace TuringSignalRelay
{
    // Faceted studio miniatures. One mesh per rigid part, with paint and finish carried by the vertices.
    internal sealed class BenchMesh
    {
        readonly List<Vector3> vertices = new List<Vector3>();
        readonly List<Color32> colors = new List<Color32>();
        readonly List<Vector2> uv = new List<Vector2>();
        readonly List<int> indices = new List<int>();
        public int Triangles => indices.Count / 3;
        public int VertexCount => vertices.Count;
        // Only the two static facility batches carry a displacement relative to each building's pivot.
        List<Vector3> offsets;
        public void MarkFacility(int first,Vector3 foot)
        {
            offsets??=new List<Vector3>();
            while(offsets.Count<first) offsets.Add(Vector3.zero);
            for(int i=first;i<vertices.Count;i++) offsets.Add(vertices[i]-foot);
        }

        public int Finish;
        public static Vector3 V(float x, float y, float z) => new Vector3(x, y, z);
        public static Color C(int rgb) => new Color32((byte)(rgb >> 16), (byte)(rgb >> 8), (byte)rgb, 255);
        public static Vector3 Rad(float a) => new Vector3(Mathf.Cos(a), 0, Mathf.Sin(a));
        void Vertex(Vector3 p, Color c, int finish)
        {
            vertices.Add(p);
            colors.Add(c);
            uv.Add(new Vector2(finish, 0));
        }

        public void Face(Vector3 a, Vector3 b, Vector3 c, Color color, int finish = -1)
        {
            int index = vertices.Count;
            int f = finish < 0 ? Finish : finish;
            Vertex(a, color, f); Vertex(b, color, f); Vertex(c, color, f);
            indices.Add(index); indices.Add(index + 1); indices.Add(index + 2);
        }

        public void Quad(Vector3 a, Vector3 b, Vector3 c, Vector3 d, Color color, int finish = -1)
        {
            int i = vertices.Count;
            int f = finish < 0 ? Finish : finish;
            Vertex(a, color, f); Vertex(b, color, f); Vertex(c, color, f); Vertex(d, color, f);
            indices.Add(i); indices.Add(i + 1); indices.Add(i + 2);
            indices.Add(i); indices.Add(i + 2); indices.Add(i + 3);
        }

        public void Box(Vector3 center, Vector3 size, Color color, int finish = -1, Quaternion? rotation = null)
        {
            var q = rotation ?? Quaternion.identity;
            Vector3 x = q * Vector3.right * size.x * .5f, y = q * Vector3.up * size.y * .5f, z = q * Vector3.forward * size.z * .5f;
            Vector3 a = center - x - y - z, b = a + x * 2, c = b + z * 2, d = a + z * 2;
            y *= 2;
            Quad(a,b,c,d,color,finish); Quad(a+y,d+y,c+y,b+y,color,finish);
            Quad(a,a+y,b+y,b,color,finish); Quad(b,b+y,c+y,c,color,finish);
            Quad(c,c+y,d+y,d,color,finish); Quad(d,d+y,a+y,a,color,finish);
        }

        public void Beam(Vector3 a, Vector3 b, float width, float depth, Color color, int finish = 3)
        {
            Vector3 axis = b - a;
            if (axis.sqrMagnitude < 1e-9f) return;
            Box((a+b)*.5f, V(width,depth,axis.magnitude), color, finish,
                Quaternion.LookRotation(axis, Mathf.Abs(axis.normalized.y) > .98f ? Vector3.forward : Vector3.up));
        }

        public void Rod(Vector3 a, Vector3 b, float r, Color color, int n = 6, int finish = -1, float end = -1)
        {
            if (end < 0) end = r;
            Vector3 axis = b - a;
            if (axis.sqrMagnitude < 1e-10f) return;
            Quaternion q = Quaternion.FromToRotation(Vector3.up, axis.normalized);
            var first = q * Vector3.right;
            var u = first;
            for (int i = 1; i <= n; i++)
            {
                Vector3 v = q * Rad(i * 2 * Mathf.PI / n);
                if (end < .0001f) Face(a + u*r, b, a + v*r, color, finish);
                else Quad(a+u*r, b+u*end, b+v*end, a+v*r, color, finish);
                if (i > 1 && i < n)
                {
                    Face(a+first*r,a+u*r,a+v*r,color,finish);
                    if (end > 0) Face(b+first*end,b+v*end,b+u*end,color,finish);
                }
                u = v;
            }
        }

        public void Oval(Vector3 center, Vector3 radii, Color color, int sides = 7, int bands = 4, int finish = -1, float phase = 0)
        {
            Vector3 At(int row, int col)
            {
                float lat = Mathf.PI * (row / (float)bands - .5f);
                var radial = Rad(phase + col * Mathf.PI * 2 / sides);
                return center + Vector3.Scale(radii, radial * Mathf.Cos(lat) + Vector3.up * Mathf.Sin(lat));
            }
            for (int i = 0; i < bands; i++)
            for (int j = 0; j < sides; j++)
            {
                var a = At(i,j); var b = At(i+1,j); var c = At(i+1,j+1); var d = At(i,j+1);
                if (i == 0) Face(a,b,c,color,finish);
                else if (i == bands-1) Face(a,b,d,color,finish);
                else Quad(a,b,c,d,color,finish);
            }
        }

        // Interpolate the distance to a real grass verge, without creating a strip of extra triangles.
        public void Meadow(int x,int z,int length,Color c,bool south,bool north)
        {
            c.a=length/255f;
            int f=14+(south?1:0)+(north?2:0);
            Quad(V(x,0,z),V(x,0,z+1),V(x+length,0,z+1),V(x+length,0,z),c,f);
            for(int j=0;j<4;j++) uv[uv.Count-4+j]=new Vector2(f,j<2?0:length);
        }

        // The tabletop camera looks north at 55 degrees, yaw 8. Reserve a little extra for GPU wind.
        public void FitPatch(int firstIndex,Vector3 tile,bool clearNorth)
        {
            if(firstIndex==indices.Count) return;
            for(int i=indices[firstIndex];i<vertices.Count;i++)
            {
                var v=vertices[i];
                float h=Mathf.Max(0,v.y);
                v.x=Mathf.Clamp(v.x,tile.x-.452f,tile.x+.452f-.099f*h);
                v.z=Mathf.Clamp(v.z,tile.z-.479f,tile.z+.479f-(clearNorth?.699f*h:0));
                vertices[i]=v;
            }
        }

        public void SetLastQuadUV()
        {
            int n = uv.Count;
            if (n < 4) return;
            uv[n - 4] = new Vector2(-1f, -1f);
            uv[n - 3] = new Vector2(-1f, 1f);
            uv[n - 2] = new Vector2(1f, 1f);
            uv[n - 1] = new Vector2(1f, -1f);
        }

        public void Shadow(Vector3 p, float rx, float rz, float strength)
        {
            int i = vertices.Count;
            for (int j=0;j<4;j++)
            {
                Vector2 point=new Vector2(j<2?-1:1,j==0 || j==3?-1:1);
                vertices.Add(p+V(point.x*rx,0,point.y*rz));
                colors.Add(new Color(.11f,.115f,.085f,strength));
                uv.Add(point);
            }
            indices.Add(i); indices.Add(i+1); indices.Add(i+2);
            indices.Add(i); indices.Add(i+2); indices.Add(i+3);
        }

        public void Clear()
        {
            vertices.Clear(); indices.Clear(); colors.Clear(); uv.Clear(); offsets?.Clear();
        }

        public void Upload(Mesh mesh)
        {
            mesh.Clear();
            if (vertices.Count > 65000) mesh.indexFormat = UnityEngine.Rendering.IndexFormat.UInt32;
            mesh.SetVertices(vertices); mesh.SetColors(colors); mesh.SetUVs(0, uv);
            if(offsets!=null)
            {
                while(offsets.Count<vertices.Count) offsets.Add(Vector3.zero);
                mesh.SetUVs(1,offsets);
            }
            mesh.SetTriangles(indices, 0);
            mesh.RecalculateNormals();
            mesh.RecalculateBounds();
        }

        public GameObject Bake(Transform parent, string name, Material paint)
        {
            var mesh = new Mesh { name = name };
            Upload(mesh);
            var go = new GameObject(name, typeof(MeshFilter), typeof(MeshRenderer));
            go.layer = parent.gameObject.layer;
            go.transform.SetParent(parent, false);
            go.GetComponent<MeshFilter>().sharedMesh = mesh;
            go.GetComponent<MeshRenderer>().sharedMaterial = paint;
            return go;
        }
    }
}
