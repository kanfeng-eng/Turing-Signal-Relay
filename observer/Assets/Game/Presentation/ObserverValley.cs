using UnityEngine;
using UnityEngine.Rendering;

namespace TuringSignalRelay
{
    // No colliders, game data, selection targets or per-frame allocations.
    public static class ObserverValley
    {
        public static Rect FrameArea(int width, int height, int[] surface, bool duel)
        {
            var whole = new Rect(0,0,width,height);
            if (!duel || surface == null || surface.Length != width * height) return whole;
            int x0 = width, z0 = height, x1 = 0, z1 = 0;
            for (int z = 0; z < height; z++) for (int x = 0; x < width; x++)
            {
                if (surface[z * width + x] == 2) continue;
                x0 = Mathf.Min(x0,x); z0 = Mathf.Min(z0,z);
                x1 = Mathf.Max(x1,x+1); z1 = Mathf.Max(z1,z+1);
            }
            if (x0 >= x1 || z0 >= z1) return whole;
            // Narrow the spectator camera, never the authoritative board. Keep a two-cell water shoulder.
            return Rect.MinMaxRect(Mathf.Max(0,x0-2),Mathf.Max(0,z0-2),Mathf.Min(width,x1+2),Mathf.Min(height,z1+2));
        }

        internal static float Fit(Camera camera, Vector3 center, float width, float height)
        {
            return FitAtRotation(camera.transform.localRotation, camera.aspect, center, width, height);
        }

        internal static float FitAtRotation(Quaternion rotation, float aspect, Vector3 center, float width, float height)
        {
            Quaternion inverse = Quaternion.Inverse(rotation);
            float horizontal = 0, vertical = 0;
            for (int x = -1; x <= 1; x += 2)
                for (int z = -1; z <= 1; z += 2)
                    for (int y = 0; y <= 1; y++)
                    {
                        Vector3 corner = inverse * (new Vector3(center.x + x * width / 2, y * 3f, center.z + z * height / 2) - center);
                        horizontal = Mathf.Max(horizontal, Mathf.Abs(corner.x));
                        vertical = Mathf.Max(vertical, Mathf.Abs(corner.y));
                    }
            return Mathf.Max(vertical, horizontal / Mathf.Max(.01f, aspect)) / .9f;
        }

        internal static Mesh Build(Transform backdrop, float width, float height, bool duel, Material ground, Material foothills, Material peaks)
        {
            // A continuous strip of exterior earth with a dark river-blue sky beyond.
            // Each of the strips starts exactly outside its preceding ring.
            const int sides = 24;
            var coefficients = new[] {0f, 4f, 13f, 26f, 45f};
            var vertex = new Vector3[sides * coefficients.Length];
            for (int ring = 0; ring < coefficients.Length; ring++)
                for (int j = 0; j < sides; j++)
                {
                    int face = j / (sides / 4);
                    float f = (j % (sides / 4)) / (sides / 4f);
                    float radius = coefficients[ring];
                    float x = width / 2 + radius, z = height / 2 + radius;
                    Vector3 pos;
                    switch (face)
                    {
                        case 0: pos = new Vector3(Mathf.Lerp(-x,x,f),0,-z); break;
                        case 1: pos = new Vector3(x,0,Mathf.Lerp(-z,z,f)); break;
                        case 2: pos = new Vector3(Mathf.Lerp(x,-x,f),0,z); break;
                        default: pos = new Vector3(-x,0,Mathf.Lerp(z,-z,f)); break;
                    }
                    float noise = ((j * 37 + 11) % 17) / 16f;
                    // Tall terrain stays behind the arena in screen depth; lower foreground cannot obscure a route.
                    float depth = pos.x * .342f + pos.z * .94f;
                    float rise = depth > height * .37f ? (duel ? .6f : 1f) : .13f;
                    pos.y = ring < 2 ? -.6f : -.6f + rise * Mathf.Lerp(.36f, 1f, noise) * (ring - 1) * 2.8f;
                    vertex[ring * sides + j] = pos + new Vector3(width / 2,0,height / 2);
                }
            var mesh = new Mesh {name = "Valley exterior (presentation only)", vertices = vertex, subMeshCount = 3};
            var indices = new[] {new System.Collections.Generic.List<int>(),new System.Collections.Generic.List<int>(),new System.Collections.Generic.List<int>()};
            for (int ring = 0; ring < coefficients.Length - 1; ring++)
                for (int j = 0; j < sides; j++)
                {
                    int p=ring*sides+j, q=ring*sides+(j+1)%sides;
                    indices[Mathf.Min(ring,2)].AddRange(new[]{p,q,p+sides,q,q+sides,p+sides});
                }
            for (int i=0; i<indices.Length;i++) mesh.SetTriangles(indices[i],i);
            mesh.RecalculateNormals();
            mesh.RecalculateBounds();
            backdrop.gameObject.AddComponent<MeshFilter>().sharedMesh=mesh;
            var render=backdrop.gameObject.AddComponent<MeshRenderer>();
            render.sharedMaterials=new[]{ground,foothills,peaks};
            render.shadowCastingMode=ShadowCastingMode.Off;
            render.receiveShadows=false;
            return mesh;
        }

        internal static void AddProps(Transform backdrop, float width, float height, bool duel, Material material)
        {
            // The graybox works without downloaded art. Never fail replay because nature models are absent.
            if (QualitySettings.GetQualityLevel() == 0 || Application.isMobilePlatform || material.mainTexture == null) return;
            void Place(string name, float u, float v, float span, float angle)
            {
                var asset = Resources.Load<GameObject>("RelayValley/" + name);
                if (asset == null) return;
                var item = Object.Instantiate(asset, backdrop, false);
                item.name = name;
                item.transform.localRotation = Quaternion.Euler(0, angle, 0);
                var renderers = item.GetComponentsInChildren<Renderer>();
                if (renderers.Length == 0)
                {
                    item.SetActive(false);
                    return;
                }
                var bounds = renderers[0].bounds;
                foreach (var renderer in renderers)
                {
                    bounds.Encapsulate(renderer.bounds);
                    renderer.shadowCastingMode = ShadowCastingMode.Off;
                    renderer.receiveShadows = false;
                    var slots = renderer.sharedMaterials;
                    for (int i = 0; i < slots.Length; i++) slots[i] = material;
                    renderer.sharedMaterials = slots;
                }
                foreach (var collider in item.GetComponentsInChildren<Collider>()) collider.enabled = false;
                var offset = bounds.center - item.transform.position;
                offset.y = bounds.min.y - item.transform.position.y;
                float horizontal = Mathf.Max(bounds.size.x, bounds.size.z);
                if (horizontal < .001f)
                {
                    item.SetActive(false);
                    return;
                }
                float scale = span / horizontal;
                item.transform.localScale *= scale;
                item.transform.localPosition = new Vector3(u, -.16f, v) - offset * scale;
            }

            // Far edge staging: allow no mesh footprint within the authoritative square.
            float size = duel ? 6 : 13;
            Place("mountain_B_grass", width * .35f, height + size * 1.08f, size, 12);
            Place("mountain_C_grass_trees", width * .79f, height + size * 1.2f, size * 1.14f, 58);
            Place("hills_A_trees", width * .65f, height + size * .58f, size * .68f, 33);
            Place("trees_B_small", width + 3.5f, height * .85f, 2.8f, 41);
            Place("rock_single_C", width + 1.8f, height * .69f, 1.3f, 121);
            // cloud_small is an attributed optional study asset deliberately off in the default camera.
        }
    }
}
