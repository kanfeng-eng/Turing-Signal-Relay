using System;
using System.Collections.Generic;
using UnityEngine;
using UnityEngine.Rendering;

namespace TuringSignalRelay
{
    public sealed class ObserverWorld3D : MonoBehaviour
    {
        private sealed class Actor
        {
            public GameObject Root;
            public Animation Animation;
            public LineRenderer Pulse;
            public Vector3 LastPosition;
            public Vector3 From;
            public bool Positioned;
            public GameObject Bridge, Construction;
        }

        private GameObject sceneRoot, arena, scenery, backdropRoot, actorRoot;
        private Camera sceneCamera;
        private Light key;
        internal TableField Field { get; private set; }
        internal readonly ObserverQuality Quality = new ObserverQuality();
        public const float StageFitScale = 0.91f;
        private bool targetFinals;
        private int targetStep;
        internal bool UsingField { get; private set; }
        internal bool StageMode { get; private set; }
        internal float CurrentPitch => PitchForZoom(zoom, StageMode);

        internal static float PitchForZoom(float magnification, bool stage)
        {
            if (!stage) return 55f;
            float t = Mathf.SmoothStep(0f, 1f, Mathf.InverseLerp(1.35f, 3.30f, magnification));
            return Mathf.Lerp(53f, 33f, t);
        }

        internal static Quaternion RotationForZoom(float magnification, bool stage)
        {
            if (!stage) return Quaternion.Euler(55f, 8f, 0f);
            float t = Mathf.SmoothStep(0f, 1f, Mathf.InverseLerp(1.35f, 3.30f, magnification));
            return Quaternion.Euler(Mathf.Lerp(53f, 33f, t), Mathf.Lerp(8f, 14f, t), 0f);
        }

        internal void SetStageMode(bool enabled)
        {
            if (StageMode == enabled) return;
            StageMode = enabled;
            if (Field != null) Field.SetStageMode(enabled);
            if (UsingField && sceneCamera != null)
            {
                sceneCamera.transform.localRotation = RotationForZoom(zoom, StageMode);
                if (framing.width > 0) ApplyFraming();
            }
        }

        internal bool SyncRotation(float magnification)
        {
            if (!UsingField || sceneCamera == null) return false;
            Quaternion desired = RotationForZoom(magnification, StageMode);
            if (sceneCamera.transform.localRotation == desired) return false;
            sceneCamera.transform.localRotation = desired;
            if (framing.width > 0) ApplyFraming();
            return true;
        }

        internal void UseField(bool enabled)
        {
            if (UsingField == enabled) return;
            UsingField = enabled;
            if (enabled && Field == null)
            {
                Field = new TableField(sceneRoot.transform);
                Field.SetStageMode(StageMode);
            }
            if (Field != null)
            {
                Field.Invalidate();
                Field.Root.gameObject.SetActive(enabled);
            }
            arena.SetActive(!enabled);
            foreach (var link in links) link.gameObject.SetActive(!enabled);
            if (skyPlate != null) skyPlate.gameObject.SetActive(!enabled);
            key.transform.localRotation = enabled ? Quaternion.Euler(38, 135, 0) : Quaternion.Euler(43, -43, 0);
            key.shadows = enabled ? LightShadows.None : LightShadows.Soft;
            sceneCamera.backgroundColor = enabled ? BenchMesh.C(0xe6dfd3) : new Color32(158, 181, 176, 255);
            sceneCamera.farClipPlane = enabled ? 420f : 250f;
            if (!enabled && scenery != null)
            {
                sceneCamera.transform.localRotation = Quaternion.Euler(55, 20, 0);
                framing = legacyFraming;
                ApplyFraming();
            }
        }
        private Rect legacyFraming;
        private int[] fieldCells;
        private Rect fieldArea;

        internal void DrawField(ObserverFrame frame, ObserverFrame next, int side, float fraction, int sourceVersion,
            float magnification, ObserverPlayback replay, bool motion, bool playing, bool live, bool hold, int seek)
        {
            UseField(true);
            bool duel = frame.rulesVersion.Contains(RelayDuelDefinition.FeatureSet);
            if (fieldCells != frame.terrain || !duel)
            {
                fieldCells = duel ? frame.terrain : null;
                fieldArea = duel ? ObserverValley.FrameArea(frame.width, frame.height, frame.terrain, true) :
                    new Rect(0, 0, frame.width, frame.height);
            }
            var area = fieldArea;
            Quaternion desiredRotation = RotationForZoom(magnification, StageMode);
            if (framing != area || sceneCamera.transform.localRotation != desiredRotation)
            {
                framing = area;
                sceneCamera.transform.localRotation = desiredRotation;
                ApplyFraming();
            }
            Field.ApplyQuality(Quality);
            Field.Sample(frame, next, side, fraction, sourceVersion, area, magnification, replay, motion, playing, live, hold, seek);
            if (StageMode && key != null)
            {
                Color baseKey = new Color(1f, .955f, .855f);
                Color stormKey = new Color(.88f, .93f, .98f);
                Color interfKey = new Color(.96f, .91f, .95f);
                key.color = Color.Lerp(Color.Lerp(baseKey, stormKey, Field.StormWeight * .55f), interfKey, Field.InterfWeight * .35f);
                sceneCamera.backgroundColor = Color.Lerp(
                    Color.Lerp(BenchMesh.C(0xe6dfd3), new Color(.765f, .798f, .828f), Field.StormWeight * .68f),
                    new Color(.852f, .822f, .836f), Field.InterfWeight * .34f);
            }
            else if (key != null && key.color != new Color(1f, .955f, .855f))
            {
                key.color = new Color(1f, .955f, .855f);
                sceneCamera.backgroundColor = BenchMesh.C(0xe6dfd3);
            }
        }
        private RenderTexture image;
        private Mesh terrain, backdropMesh, skyMesh, boardRelief;
        private Transform skyPlate;
        private Texture2D[] meadowSwatches;
        private Material estuaryPalette;
        private Rect framing;
        private float viewWidth = 96f, viewHeight = 96f;
        private float fitSize, zoom = 1, resizeSince;
        private Vector2 pan, screenPixels;
        private Vector2Int pendingSize;
        private readonly Dictionary<int, Actor> actors = new Dictionary<int, Actor>();
        private readonly HashSet<int> visibleActors = new HashSet<int>();
        private readonly List<LineRenderer> links = new List<LineRenderer>();
        private readonly List<Material> materials = new List<Material>();
        private GameObject character;
        internal bool LegacyAvailable => character != null;
        private Material red, blue, neutral, yellow, signal, linkMaterial;
        private Material[] terrainMaterials;
        private int width, height, mapSourceVersion;
        private int[] terrainCells;
        private static int sceneNumber;
        private int previousTick = -1;
        private ObserverFrame previousScene;
        private float liveReceivedAt, displayTime;
        public RenderTexture Image { get { return image; } }
        public float ProjectedUnitScale { get { return viewHeight / (sceneCamera.orthographicSize * 2); } }
        public float GroundForeshortening => Mathf.Abs(sceneCamera.transform.forward.y);

        public void Initialize()
        {
            character = Resources.Load<GameObject>("Relay3D/Character");
            sceneRoot = new GameObject("Relay 3D world");
            sceneRoot.transform.SetParent(transform.root, false);
            sceneRoot.transform.localPosition = new Vector3(10000 + 300 * sceneNumber++, 0, 0);
            sceneCamera = new GameObject("Tactical camera").AddComponent<Camera>();
            sceneCamera.transform.SetParent(sceneRoot.transform, false);
            sceneCamera.enabled = false;
            sceneCamera.orthographic = true;
            sceneCamera.clearFlags = CameraClearFlags.SolidColor;
            sceneCamera.backgroundColor = new Color32(158, 181, 176, 255);
            sceneCamera.cullingMask = 1 << 31;
            sceneCamera.nearClipPlane = .1f;
            sceneCamera.farClipPlane = 250;
            sceneCamera.aspect = 1f;
            var light = new GameObject("Long March | warm morning key").AddComponent<Light>();
            key = light;
            light.transform.SetParent(sceneRoot.transform, false);
            light.transform.localRotation = Quaternion.Euler(43, -43, 0);
            light.type = LightType.Directional;
            light.intensity = 1.12f;
            light.color = new Color(1, .955f, .855f);
            light.shadowStrength = .72f;
            light.cullingMask = 1 << 31;
            light.shadows = LightShadows.Soft;
            red = Material(new Color(.86f, .28f, .18f));
            blue = Material(new Color(.12f, .48f, .82f));
            neutral = Material(new Color(.43f, .47f, .42f));
            yellow = Material(new Color(.98f, .74f, .28f));
            signal = Material(new Color(.72f, .48f, .94f));
            terrainMaterials = new Material[4];
            meadowSwatches = new Texture2D[4];
            for (int i=0; i<4; i++) {
                terrainMaterials[i]=Material(Color.white);
                meadowSwatches[i]=EstuaryBackdrop.Swatch(i);
                terrainMaterials[i].mainTexture=meadowSwatches[i];
            }
            var palette=Resources.Load<Shader>("EstuaryPalette");
            if(palette!=null && palette.isSupported) {
                estuaryPalette=new Material(palette); materials.Add(estuaryPalette);
                skyPlate=new GameObject("Long March | distant mountain sky").transform;
                skyPlate.SetParent(sceneCamera.transform,false);
                skyPlate.localPosition=Vector3.forward*244;
                skyMesh=EstuaryBackdrop.BuildSky(skyPlate,estuaryPalette);
            }
            arena = new GameObject("Arena");
            arena.transform.SetParent(sceneRoot.transform, false);
            actorRoot = new GameObject("Actors");
            actorRoot.transform.SetParent(arena.transform, false);
            linkMaterial = new Material(Shader.Find("Sprites/Default"));
            materials.Add(linkMaterial);
        }

        private void SetTarget(int pixelsX, int pixelsY)
        {
            if (image != null && image.width == pixelsX && image.height == pixelsY && targetFinals == Quality.Finals) return;
            targetFinals = Quality.Finals;
            if (image != null)
            {
                sceneCamera.targetTexture = null;
                image.Release();
                Dispose(image);
            }
            var descriptor = new RenderTextureDescriptor(pixelsX, pixelsY, RenderTextureFormat.Default, 24) {
                msaaSamples = Quality.Finals ? 4 : 2, useMipMap = false, autoGenerateMips = false
            };
            descriptor.msaaSamples = Mathf.Max(1, SystemInfo.GetRenderTextureSupportedMSAASampleCount(descriptor));
            image = new RenderTexture(descriptor) { name = "Relay 3D viewport", anisoLevel = Quality.Finals ? 16 : 1 };
            if (SystemInfo.graphicsDeviceType != GraphicsDeviceType.Null)
                while (!image.Create() && image.antiAliasing > 1) image.antiAliasing /= 2;
            sceneCamera.targetTexture = image;
        }

        public static Vector2Int TargetSize(Vector2 pixels, bool webGL, bool finals = false)
        {
            float limit = webGL ? 1920f : 2560f;
            float scale = Mathf.Min(1, limit / Mathf.Max(pixels.x, pixels.y));
            if (finals) scale = Mathf.Min(1, Mathf.Min(3840f / pixels.x, 2160f / pixels.y));
            else if (webGL) scale = Mathf.Min(scale, Mathf.Sqrt(2500000f / (pixels.x * pixels.y)));
            int Even(float n) => Mathf.Max(2, 2 * Mathf.FloorToInt(n * scale * .5f));
            return new Vector2Int(Even(pixels.x), Even(pixels.y));
        }

        // The canvas already includes OS scaling and the WebGL drawing buffer's DPR.
        public bool SetViewport(Vector2 size, Vector2 pixels)
        {
            if (size.x <= 0 || size.y <= 0 || pixels.x <= 0 || pixels.y <= 0 ||
                !float.IsFinite(size.x + size.y + pixels.x + pixels.y)) return false;
            bool changed = viewWidth != size.x || viewHeight != size.y || screenPixels != pixels;
            viewWidth = size.x;
            viewHeight = size.y;
            screenPixels = pixels;
            var target = TargetSize(pixels, Application.platform == RuntimePlatform.WebGLPlayer, Quality.Finals);
            if (Quality.Step > 0)
                target = Vector2Int.Max(new Vector2Int(2, 2), Vector2Int.FloorToInt((Vector2)target * (.5f * Quality.Scale)) * 2);
            bool profile = targetFinals != Quality.Finals || targetStep != Quality.Step;
            targetStep = Quality.Step;
            if (target != pendingSize)
            {
                pendingSize = target;
                resizeSince = Time.realtimeSinceStartup;
            }
            if (profile || image == null || image.width != target.x || image.height != target.y)
            {
                // Reframe immediately, but reuse the existing texture through small resize steps.
                if (profile || image == null || Mathf.Abs(image.width - target.x) >= Mathf.Max(64, image.width / 4) ||
                    Mathf.Abs(image.height - target.y) >= Mathf.Max(64, image.height / 4) ||
                    Time.realtimeSinceStartup - resizeSince >= .12f)
                {
                    SetTarget(target.x, target.y);
                    changed = true;
                }
            }
            if (!changed) return false;
            sceneCamera.aspect = viewWidth / viewHeight;
            if (framing.width > 0) ApplyFraming();
            return true;
        }

        private void ApplyFraming()
        {
            var center = new Vector3(framing.center.x, 0, framing.center.y);
            if (UsingField && StageMode)
            {
                fitSize = ObserverValley.FitAtRotation(Quaternion.Euler(53f, 8f, 0f), sceneCamera.aspect, center, framing.width, framing.height) * StageFitScale;
                if (framing.width > 40f && sceneCamera.aspect > .01f)
                    fitSize = Mathf.Max(fitSize, 78.0f / sceneCamera.aspect);
            }
            else
            {
                fitSize = ObserverValley.Fit(sceneCamera, center, framing.width, framing.height);
            }
            sceneCamera.farClipPlane = UsingField ? 420f : 250f;
            float pullBack = UsingField ? 180f : 130f;
            var focal = center + new Vector3(pan.x, 0, pan.y);
            sceneCamera.transform.localPosition = focal + sceneCamera.transform.localRotation * Vector3.back * pullBack;
            sceneCamera.orthographicSize = fitSize / zoom;
            if(skyPlate!=null) skyPlate.localScale = new Vector3(sceneCamera.orthographicSize*sceneCamera.aspect*1.005f,sceneCamera.orthographicSize*1.005f,1f);
        }

        // Intersect a parallel camera ray with the board in scene-local coordinates.
        private static Vector2 OnBoard(Vector3 point, Quaternion rotation)
        {
            Vector3 forward = rotation * Vector3.forward;
            point -= forward * (point.y / forward.y);
            return new Vector2(point.x, point.z);
        }

        private Vector2 OnBoard(Vector3 point) => OnBoard(point, sceneCamera.transform.localRotation);

        internal Vector2 GroundDelta(Vector2 local, float magnification)
        {
            if (fitSize == 0) return Vector2.zero;
            Quaternion rot = UsingField ? RotationForZoom(magnification, StageMode) : sceneCamera.transform.localRotation;
            return OnBoard(rot * (Vector3)local, rot) * (2 * fitSize / (viewHeight * magnification));
        }

        internal Vector2 FocusOffset(ObserverEntity entity)
        {
            Vector3 position = UsingField ? Field.Position(entity) : actors[entity.id].LastPosition;
            position.y = entity.kind <= 2 ? 1.6f : 0;
            return OnBoard(position) - framing.center;
        }

        internal Vector2 BoardCenter => framing.center;

        internal bool SetCamera(float magnification, Vector2 offset)
        {
            Quaternion desired = UsingField ? RotationForZoom(magnification, StageMode) : sceneCamera.transform.localRotation;
            if (zoom == magnification && pan == offset && sceneCamera.transform.localRotation == desired) return false;
            zoom = magnification;
            pan = offset;
            sceneCamera.transform.localRotation = desired;
            ApplyFraming();
            return true;
        }

        internal void RenderCamera()
        {
            if (SystemInfo.graphicsDeviceType != GraphicsDeviceType.Null) sceneCamera.Render();
        }

        public void Draw(ObserverFrame frame, ObserverFrame next, int side, float fraction, int sourceVersion, bool animateLive = false, bool hold = false)
        {
            UpdateScene(frame, next, side, fraction, sourceVersion, animateLive, hold);
            RenderCamera();
        }

        internal void UpdateScene(ObserverFrame frame, ObserverFrame next, int side, float fraction, int sourceVersion, bool animateLive, bool hold)
        {
            if (!LegacyAvailable) throw new InvalidOperationException("Prepare Relay3D assets before rendering the legacy scene.");
            UseField(false);
            if (scenery == null || mapSourceVersion != sourceVersion ||
                width != frame.width || height != frame.height || terrainCells != frame.terrain)
            {
                ClearWorld();
                BuildTerrain(frame);
                mapSourceVersion = sourceVersion;
                terrainCells = frame.terrain;
            }
            visibleActors.Clear();
            bool changed = frame.tick != previousTick;
            if (changed) liveReceivedAt = Time.realtimeSinceStartup;
            float time = hold ? displayTime : (frame.tick + fraction) / 10f;
            if (animateLive) time += Mathf.Min(.5f, Time.realtimeSinceStartup - liveReceivedAt);
            foreach (var entity in frame.entities)
            {
                if (!frame.Visible(entity, side)) continue;
                visibleActors.Add(entity.id);
                Actor actor;
                if (!actors.TryGetValue(entity.id, out actor))
                {
                    actor = CreateActor(entity);
                    actors.Add(entity.id, actor);
                }
                Vector3 position = Position(entity);
                if (!actor.Positioned)
                {
                    actor.From = actor.LastPosition = position;
                    actor.Positioned = true;
                }
                else if (changed) actor.From = animateLive && ObserverMotion.Connected(previousScene,
                    TableField.Lookup(previousScene, entity.id), frame, entity, side) ? actor.LastPosition : position;
                var following = TableField.Lookup(next, entity.id);
                if (!ObserverMotion.Connected(frame, entity, next, following, side)) following = null;
                if (following != null)
                    position = Vector3.Lerp(position, Position(following), fraction);
                if (animateLive)
                    position = Vector3.Lerp(actor.From, position, Mathf.Clamp01((Time.realtimeSinceStartup - liveReceivedAt) / .35f));
                if (hold) position = actor.LastPosition;
                Vector3 direction = position - actor.LastPosition;
                direction.y = 0;
                if (direction.sqrMagnitude > .0001f && Math.Abs(frame.tick - previousTick) <= 30)
                    actor.Root.transform.localRotation = Quaternion.LookRotation(direction);
                actor.LastPosition = position;
                actor.Root.transform.localPosition = position;
                if (!actor.Root.activeSelf) actor.Root.SetActive(true);
                if (actor.Bridge != null)
                {
                    bool available = (entity.activity ?? "").EndsWith(":available", StringComparison.Ordinal) ||
                        (entity.label ?? "").Contains("可通行") || ((entity.label ?? "").Contains("available") && !(entity.label ?? "").Contains("unbuilt"));
                    actor.Bridge.SetActive(available);
                    actor.Construction.SetActive(!available);
                }
                if (actor.Animation != null)
                {
                    string label = ((entity.activity ?? "") + " " + (entity.label ?? "")).ToLowerInvariant();
                    bool moving = label.Contains("move") || label.Contains("前往目标") || (following != null && (following.x != entity.x || following.y != entity.y));
                    bool working = label.Contains("build") || label.Contains("setup") || label.Contains("decode") ||
                        label.Contains("正在架") || label.Contains("正在建") || label.Contains("正在译") || label.Contains("suppress");
                    string pose = entity.suppressed ? "React" : moving ? "Walk" : working ? "Work" : "Idle";
                    if (!actor.Animation.IsPlaying(pose)) actor.Animation.Play(pose);
                    actor.Animation[pose].speed = 0;
                    actor.Animation[pose].time = time;
                    actor.Animation.Sample();
                }
                actor.Pulse.enabled = entity.zoneWidth > 0 || entity.suppressed || entity.activity == "suppress" || (entity.kind == 0 &&
                    ((entity.label ?? "").Contains("radio=True") || (entity.label ?? "").Contains("台站已架设")));
                if (entity.zoneWidth > 0)
                {
                    actor.Pulse.startColor = actor.Pulse.endColor = entity.side == 0 ? new Color(1, .42f, .34f) :
                        entity.side == 1 ? new Color(.35f, .75f, 1) : new Color(1, .81f, .36f);
                    ZoneOutline(actor.Pulse, actor.Root.transform.position, entity.zoneWidth, entity.zoneHeight);
                }
                else if (actor.Pulse.enabled)
                {
                    float radius = entity.suppressed ? 1.5f : 1.2f + (time % 1.2f) * 2;
                    actor.Pulse.startColor = actor.Pulse.endColor = entity.suppressed ? new Color(.88f, .48f, 1) : new Color(.45f, 1, .82f);
                    Circle(actor.Pulse, actor.Root.transform.position + Vector3.up * .12f, radius);
                }
            }
            foreach (var pair in actors)
                if (pair.Value.Root.activeSelf && !visibleActors.Contains(pair.Key)) pair.Value.Root.SetActive(false);
            while (links.Count < frame.links.Length) links.Add(Line("Radio link", .1f));
            for (int i = 0; i < links.Count; i++)
            {
                links[i].enabled = false;
                if (i >= frame.links.Length) continue;
                var link = frame.links[i];
                if (!visibleActors.Contains(link.from) || !visibleActors.Contains(link.to)) continue;
                var line = links[i];
                line.enabled = true;
                line.positionCount = 2;
                line.SetPosition(0, actors[link.from].Root.transform.position + Vector3.up * 3);
                line.SetPosition(1, actors[link.to].Root.transform.position + Vector3.up * 3);
                line.startColor = line.endColor = link.connected ? new Color(.4f, .95f, .77f) : Color.gray;
            }
            previousTick = frame.tick;
            previousScene = frame;
            displayTime = time;
            terrainMaterials[2].mainTextureOffset = new Vector2(time*.0045f,-time*.003f);
        }

        public Vector2 Project(float x, float y, float elevation = 0)
        {
            Vector3 point = sceneCamera.WorldToViewportPoint(sceneRoot.transform.position + new Vector3(x + .5f, elevation, y + .5f));
            return new Vector2((point.x - .5f) * viewWidth, (point.y - .5f) * viewHeight);
        }

        public Vector2 Project(ObserverEntity entity, float elevation)
        {
            if (UsingField)
            {
                var p = Field.Position(entity);
                return Project(p.x - .5f, p.z - .5f, elevation);
            }
            if (!actors.TryGetValue(entity.id, out var actor)) return Project(entity.x, entity.y, elevation);
            Vector3 position = actor.Root.transform.localPosition;
            return Project(position.x - .5f, position.z - .5f, elevation);
        }

        private void BuildTerrain(ObserverFrame frame)
        {
            width = frame.width; height = frame.height;
            scenery = new GameObject("Gameplay");
            scenery.transform.SetParent(arena.transform, false);
            var center = new Vector3(width / 2f, 0, height / 2f);
            sceneCamera.transform.localRotation = Quaternion.Euler(55, 20, 0);
            bool duel = frame.rulesVersion.Contains(RelayDuelDefinition.FeatureSet);
            legacyFraming = framing = ObserverValley.FrameArea(width, height, frame.terrain, duel);
            ApplyFraming();
            backdropRoot = new GameObject("Backdrop");
            backdropRoot.transform.SetParent(arena.transform, false);
            // Fallback keeps the original renderable land and every game object if the optional shader is unavailable.
            if(estuaryPalette!=null)
                backdropMesh=EstuaryBackdrop.Build(backdropRoot.transform,width,height,estuaryPalette);
            else
                backdropMesh=ObserverValley.Build(backdropRoot.transform,width,height,duel,
                    terrainMaterials[0],terrainMaterials[3],terrainMaterials[0]);
            Primitive("Earth bank", PrimitiveType.Cube, scenery.transform, center + Vector3.down * .9f, new Vector3(width, 1.3f, height), neutral);
            var retiredTree = EstuaryBoardRelief.RetiredTree(frame);
            var vertices = new List<Vector3>();
            var triangles = new[] { new List<int>(), new List<int>(), new List<int>(), new List<int>() };
            for (int y = 0; y < height; y++) for (int x = 0; x < width; x++)
            {
                int kind = frame.terrain[y * width + x], start = vertices.Count;
                float level = kind == 2 ? -.1f : kind == 3 ? .12f : .01f;
                vertices.Add(new Vector3(x, level, y)); vertices.Add(new Vector3(x, level, y + 1));
                vertices.Add(new Vector3(x + 1, level, y + 1)); vertices.Add(new Vector3(x + 1, level, y));
                triangles[kind].AddRange(new[] { start, start + 1, start + 2, start, start + 2, start + 3 });
                if (kind == 3 && (x * 17 + y * 31) % 37 == 0)
                    Prop("mountain_A_grass", scenery.transform, new Vector3(x + .5f, .13f, y + .5f), 3.2f);
                else if (kind == 0 && (x * 17 + y * 31) % 139 == 0 && (x != retiredTree.x || y != retiredTree.y))
                    Prop("tree_single_A", scenery.transform, new Vector3(x + .5f, .02f, y + .5f), 2.6f);
            }
            terrain = new Mesh { name = "Authoritative terrain", subMeshCount = 4 };
            terrain.SetVertices(vertices);
            var textureCoords=new List<Vector2>(vertices.Count);
            foreach(var v in vertices) textureCoords.Add(new Vector2(v.x*.102f+v.z*.012f,v.z*.093f));
            terrain.SetUVs(0,textureCoords);
            for (int i = 0; i < 4; i++) terrain.SetTriangles(triangles[i], i);
            terrain.RecalculateNormals(); terrain.RecalculateBounds();
            var ground = new GameObject("Terrain surface", typeof(MeshFilter), typeof(MeshRenderer));
            ground.transform.SetParent(scenery.transform, false);
            ground.GetComponent<MeshFilter>().sharedMesh = terrain;
            ground.GetComponent<MeshRenderer>().sharedMaterials = terrainMaterials;
            if (estuaryPalette != null)
                boardRelief = EstuaryBoardRelief.Build(scenery.transform, frame, retiredTree, estuaryPalette);
            Layer(scenery);
            Layer(backdropRoot);
        }

        private Actor CreateActor(ObserverEntity entity)
        {
            var actor = new Actor { Root = new GameObject("Entity " + entity.id) };
            actor.Root.transform.SetParent(actorRoot.transform, false);
            Material team = entity.side == 0 ? red : entity.side == 1 ? blue : neutral;
            Primitive("Team marker", PrimitiveType.Cylinder, actor.Root.transform, Vector3.up * .06f, new Vector3(1.15f, .06f, 1.15f), team);
            if (entity.zoneWidth > 0)
                Primitive("Frontline marker", PrimitiveType.Cube, actor.Root.transform, Vector3.up * .4f, new Vector3(.7f, .65f, .7f), yellow);
            else if (entity.kind <= 2)
            {
                var visual = new GameObject("Person");
                visual.transform.SetParent(actor.Root.transform, false);
                var body = Instantiate(character, visual.transform, false);
                Fit(visual, 3.1f);
                actor.Animation = body.GetComponent<Animation>();
                Primitive("Equipment pack", PrimitiveType.Cube, actor.Root.transform, new Vector3(0, 1.7f, -.5f), new Vector3(.90f, 1.05f, .52f), entity.kind == 2 ? neutral : team);
                if (entity.kind == 1)
                    Primitive("Engineer helmet", PrimitiveType.Sphere, actor.Root.transform, new Vector3(0, 2.8f, 0), new Vector3(1.30f, .49f, 1.22f), yellow);
                if (entity.kind == 0)
                    Primitive("Radio antenna", PrimitiveType.Cylinder, actor.Root.transform, new Vector3(.3f, 2.8f, -.55f), new Vector3(.065f, 1.04f, .065f), neutral);
            }
            else if (entity.kind == 3)
            {
                Primitive("Message case", PrimitiveType.Cube, actor.Root.transform, Vector3.up * .6f, new Vector3(.9f, .8f, .6f), yellow);
            }
            else
            {
                string label = (entity.activity ?? "") + " " + (entity.label ?? "");
                if (label.Contains("headquarters") || label.Contains("report") || label.Contains("指挥所") || label.Contains("前沿报点"))
                    Prop("tent", actor.Root.transform, Vector3.zero, label.Contains("headquarters") || label.Contains("指挥所") ? 4 : 2);
                else if (label.Contains("Bridge") || label.Contains("Ferry"))
                {
                    actor.Bridge = Prop("building_bridge_A", actor.Root.transform, Vector3.zero, .8f);
                    actor.Construction = Primitive("Construction marker", PrimitiveType.Cube, actor.Root.transform,
                        Vector3.up * .35f, new Vector3(1.4f, .7f, .7f), yellow);
                }
                else if (label.Contains("depot") || label.Contains("airdrop") || label.Contains("兵站") || label.Contains("空投"))
                    Prop("crate_A_big", actor.Root.transform, Vector3.zero, 1.5f);
                else
                {
                    Primitive("Relay base", PrimitiveType.Cube, actor.Root.transform, Vector3.up * .45f, new Vector3(1.33f, .9f, 1.33f), team);
                    Primitive("Mast", PrimitiveType.Cylinder, actor.Root.transform, Vector3.up * 2, new Vector3(.15f, 2, .15f), neutral);
                    Primitive("Beacon", PrimitiveType.Sphere, actor.Root.transform, Vector3.up * 4, new Vector3(.62f, .44f, .62f), signal);
                }
            }
            actor.Pulse = Line("Signal pulse", entity.zoneWidth > 0 ? .23f : .12f);
            actor.Pulse.transform.SetParent(actor.Root.transform, false);
            actor.Pulse.enabled = false;
            Layer(actor.Root);
            return actor;
        }

        private Vector3 Position(ObserverEntity entity)
        {
            return new Vector3(entity.x + .5f, .16f, entity.y + .5f);
        }

        private static void Fit(GameObject instance, float height)
        {
            var renderers = instance.GetComponentsInChildren<Renderer>();
            if (renderers.Length == 0) throw new InvalidOperationException("3D asset has no renderer.");
            var bounds = renderers[0].bounds;
            foreach (var renderer in renderers) bounds.Encapsulate(renderer.bounds);
            float scale = height / bounds.size.y;
            Vector3 offset = bounds.center - instance.transform.position;
            offset.y = bounds.min.y - instance.transform.position.y;
            instance.transform.localScale *= scale;
            instance.transform.localPosition -= offset * scale;
        }

        private static GameObject Prop(string name, Transform parent, Vector3 position, float height)
        {
            var prefab = Resources.Load<GameObject>("Relay3D/" + name);
            if (prefab == null) throw new InvalidOperationException("Missing landscape asset " + name);
            var instance = Instantiate(prefab, parent, false);
            Fit(instance, height);
            instance.transform.localPosition += position;
            return instance;
        }

        private Material Material(Color color)
        {
            var result = new Material(Shader.Find("Standard")) { color = color };
            result.SetFloat("_Glossiness", .1f);
            materials.Add(result);
            return result;
        }

        private static GameObject Primitive(string name, PrimitiveType type, Transform parent, Vector3 position, Vector3 scale, Material material)
        {
            var instance = GameObject.CreatePrimitive(type);
            instance.name = name;
            instance.transform.SetParent(parent, false);
            instance.transform.localPosition = position;
            instance.transform.localScale = scale;
            instance.GetComponent<Renderer>().sharedMaterial = material;
            Dispose(instance.GetComponent<Collider>());
            return instance;
        }

        private LineRenderer Line(string name, float width)
        {
            var line = new GameObject(name).AddComponent<LineRenderer>();
            line.transform.SetParent(sceneRoot.transform, false);
            line.gameObject.layer = 31;
            line.sharedMaterial = linkMaterial;
            line.startWidth = line.endWidth = width;
            line.shadowCastingMode = ShadowCastingMode.Off;
            return line;
        }

        private static void Circle(LineRenderer line, Vector3 center, float radius)
        {
            line.positionCount = 49;
            for (int i = 0; i <= 48; i++)
            {
                float angle = i * Mathf.PI * 2 / 48;
                line.SetPosition(i, center + new Vector3(Mathf.Cos(angle), 0, Mathf.Sin(angle)) * radius);
            }
        }

        private static void ZoneOutline(LineRenderer line, Vector3 center, int width, int height)
        {
            float x = width * .5f, z = height * .5f;
            line.positionCount = 5;
            line.SetPosition(0, center + new Vector3(-x, .18f, -z));
            line.SetPosition(1, center + new Vector3(x, .18f, -z));
            line.SetPosition(2, center + new Vector3(x, .18f, z));
            line.SetPosition(3, center + new Vector3(-x, .18f, z));
            line.SetPosition(4, center + new Vector3(-x, .18f, -z));
        }

        private static void Layer(GameObject root)
        {
            foreach (var child in root.GetComponentsInChildren<Transform>(true)) child.gameObject.layer = 31;
        }

        private void ClearWorld()
        {
            foreach (var actor in actors.Values) Dispose(actor.Root);
            actors.Clear();
            foreach (var link in links) Dispose(link.gameObject);
            links.Clear();
            Dispose(scenery); Dispose(backdropRoot); Dispose(terrain); Dispose(backdropMesh); Dispose(boardRelief);
            boardRelief = null;
            previousTick = -1;
            previousScene = null;
        }

        private static void Dispose(UnityEngine.Object value)
        {
            if (value == null) return;
            var root = value as GameObject;
            if (root != null) root.SetActive(false);
            if (Application.isPlaying) Destroy(value);
            else DestroyImmediate(value);
        }

        private void OnDestroy()
        {
            Field?.Dispose();
            Dispose(sceneRoot); Dispose(terrain); Dispose(backdropMesh); Dispose(skyMesh); Dispose(boardRelief);
            if(meadowSwatches!=null) foreach(var tex in meadowSwatches) Dispose(tex);
            foreach (var material in materials) Dispose(material);
            if (image != null) { image.Release(); Dispose(image); }
        }
    }
}
