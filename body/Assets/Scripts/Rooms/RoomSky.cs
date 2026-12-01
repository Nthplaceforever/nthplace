using System.Collections;
using System.Collections.Generic;
using UnityEngine;
using UnityEngine.Rendering;

namespace Nthplace
{
    // The sky of a room, built from the recipe's `sky` section (docs/rooms-plan.md
    // 1.4): a base colour (flat, a gradient, or a glow at the horizon), soft
    // clouds, stars all round, a band of stars like a galaxy seen edge-on, a few
    // bright stars, and now and then a shooting star.
    //
    // It is drawn before everything else and writes no depth, so whatever else is
    // in the scene covers it. It stays centred on the head, so it can never be
    // walked up to, and faces the way the agents do. Stars, band and clouds turn
    // slowly together about the band's own axis. In Desk mode it is off: anything
    // drawn there would cover the real room.
    //
    // The generator is part of the format. The same recipe must always give the
    // same sky, so the random numbers are drawn in a fixed order: field stars,
    // then the band, then the bright ones, from System.Random(seed); cloud noise
    // and dither from seed + 1; shooting stars from seed + 2. Do not reorder a
    // draw. `RoomSkyCheck` (an editor check) compares the Nebula recipe with the
    // sky this replaced.
    public class RoomSky : MonoBehaviour
    {
        public const float Radius = 70f;        // metres; inside the camera's far plane (100)
        public const int CloudWidth = 512;      // texels around the horizon
        public const int CloudHeight = 256;     // texels from straight down to straight up

        const int GlowRings = 14;               // even, so that one ring lies on the horizon
        const int GlowSides = 64;
        const int CloudSides = 96;
        const int CloudRings = 48;
        const int RampWidth = 256;
        const int GradientWidth = 64;           // wide enough to dither
        const float BuildSecondsPerFrame = 0.003f;

        static readonly int BaseColor = Shader.PropertyToID("_BaseColor");

        public struct MeshData
        {
            public Vector3[] vertices;
            public Vector2[] uvs;
            public int[] triangles;
        }

        // True once everything that takes time (the clouds) is built.
        public bool Ready => built && (vista == null || vista.Ready);
        bool built;
        RoomVista vista;                        // the painted nebula, sun, planets and platform, if any

        // Hidden while the room it replaces is still showing.
        public bool Hidden;

        RoomRecipe recipe;
        ModeSwitch mode;
        MeshRenderer backdrop;                  // gradient or horizon glow; null if neither
        MeshRenderer stars, clouds, streak;     // clouds is null until its texture is built
        Material streakMaterial;
        Transform turning;                      // holds what drifts: the stars and clouds
        Vector3 pole;
        readonly List<Object> made = new List<Object>();    // to destroy with the sky
        float angle;

        // The shooting star: how long until the next, and how far through this one
        // (below 0 while there is none).
        System.Random chance;
        float wait, progress = -1f;
        Quaternion streakStart;

        public static RoomSky Build(RoomRecipe recipe, ModeSwitch mode, bool hidden)
        {
            Shader shader = Shader.Find("Universal Render Pipeline/Unlit");
            if (shader == null || mode == null || mode.viewCamera == null)
            {
                Debug.LogWarning("[Nthplace] No sky: the shader or the camera is missing.");
                return null;
            }
            var sky = new GameObject("Room Sky (" + recipe.id + ")").AddComponent<RoomSky>();
            sky.recipe = recipe;
            sky.mode = mode;
            sky.Hidden = hidden;
            sky.Make(shader);
            return sky;
        }

        void Make(Shader shader)
        {
            RoomSkyRecipe sky = recipe.sky;
            chance = new System.Random(recipe.seed + 2);
            pole = BandPole(sky.band);
            turning = new GameObject("Turning").transform;
            turning.SetParent(transform, false);

            Texture2D colours = MakeRamp(recipe);
            made.Add(colours);
            // The queue sets the order: the stars come after the backdrop or the clouds.
            const int back = (int)RenderQueue.Background;
            if (sky.gradient.Length > 0)
            {
                Texture2D gradient = MakeGradient(recipe);
                made.Add(gradient);
                Mesh sphere = Finish("Sky Gradient", SphereBand(8, 24, 0f, 1f, (u, up) => new Vector2(0.5f, up)));
                backdrop = AddLayer(shader, transform, "Gradient", sphere, gradient, back, false);
            }
            else if (sky.glow.heightDeg > 0f)
                backdrop = AddLayer(shader, transform, "Glow", Finish("Sky Glow", GlowData(recipe)), colours, back, false);

            stars = AddLayer(shader, turning, "Stars", Finish("Sky Stars", StarData(recipe)), colours, back + 1, true);
            if (sky.shooting.enabled)
            {
                streak = AddLayer(shader, transform, "Shooting Star", Finish("Sky Streak", StreakData(recipe)), colours, back + 2, true);
                streakMaterial = streak.sharedMaterial;
                wait = NextWait();
            }
            if (RoomVista.Wanted(recipe)) vista = RoomVista.Build(recipe, mode, transform, turning);
            if (sky.clouds.brightness > 0f) StartCoroutine(BuildClouds(shader));
            else built = true;
        }

        // One part of the sky: a mesh with its own unlit material, switched off
        // until LateUpdate knows the mode. One that adds puts its light on top of
        // what is behind it, so it can never show as a dark mark.
        MeshRenderer AddLayer(Shader shader, Transform parent, string name, Mesh mesh, Texture2D texture,
            int queue, bool adds)
        {
            var material = new Material(shader);
            material.SetTexture("_BaseMap", texture);
            material.SetColor(BaseColor, Color.white);
            material.SetFloat("_Cull", (float)CullMode.Off);
            material.SetFloat("_ZWrite", 0f);
            if (adds) material.SetFloat("_DstBlend", (float)BlendMode.One);
            material.renderQueue = queue;
            made.Add(mesh);
            made.Add(material);

            var part = new GameObject(name);
            part.transform.SetParent(parent, false);
            part.AddComponent<MeshFilter>().sharedMesh = mesh;
            var layer = part.AddComponent<MeshRenderer>();
            layer.sharedMaterial = material;
            layer.shadowCastingMode = ShadowCastingMode.Off;
            layer.receiveShadows = false;
            layer.lightProbeUsage = LightProbeUsage.Off;
            layer.reflectionProbeUsage = ReflectionProbeUsage.Off;
            layer.enabled = false;
            return layer;
        }

        // After every Start and Update, so a change of mode takes effect in the
        // same frame, before anything is drawn.
        void LateUpdate()
        {
            if (stars == null) return;
            bool show = !Hidden && mode != null && !mode.Desk && mode.viewCamera != null;
            stars.enabled = show;
            // The clouds' texture holds the base colour too, so they replace the backdrop.
            if (backdrop != null) backdrop.enabled = show && clouds == null && (vista == null || !vista.HasNebula);
            if (clouds != null) clouds.enabled = show;
            if (!show)
            {
                if (vista != null) vista.Show(false, Vector3.forward);
                if (streak != null) streak.enabled = false;
                progress = -1f;
                return;
            }

            // "Ahead" is where the agents are, which Recenter decides.
            float ahead = 0f;
            if (mode.field != null && mode.field.content != null)
            {
                Vector3 forward = mode.field.content.forward;
                ahead = Mathf.Atan2(forward.x, forward.z) * Mathf.Rad2Deg;
            }
            transform.SetPositionAndRotation(mode.viewCamera.transform.position, Quaternion.Euler(0f, ahead, 0f));
            angle = Mathf.Repeat(angle + recipe.sky.turnDegPerSecond * Time.unscaledDeltaTime, 360f);
            turning.localRotation = Quaternion.AngleAxis(angle, pole);
            if (vista != null) vista.Show(true, transform.forward);

            if (streak != null) Shoot(Time.unscaledDeltaTime);
        }

        // Waits for the next shooting star, or moves and fades the one in flight.
        void Shoot(float seconds)
        {
            RoomShooting shooting = recipe.sky.shooting;
            if (progress < 0f)
            {
                wait -= seconds;
                if (wait > 0f) return;
                wait = NextWait();
                progress = 0f;
                // Anywhere but ahead, above eye level, heading downwards.
                float bearing = Between(shooting.clearAheadDeg, 360f - shooting.clearAheadDeg);
                streakStart = Quaternion.Euler(-Between(15f, 60f), bearing, Between(-150f, -30f));
            }
            else progress += seconds / shooting.seconds;

            if (progress >= 1f)
            {
                progress = -1f;
                streak.enabled = false;
                return;
            }
            float strength = Mathf.Min(1f, progress * 6f) * (1f - progress);    // quick to come, slow to go
            streakMaterial.SetColor(BaseColor, new Color(strength, strength, strength, 1f));
            streak.transform.localRotation = streakStart * Quaternion.AngleAxis(shooting.travelDeg * progress, Vector3.up);
            streak.enabled = true;
        }

        float Between(float low, float high) => Mathf.Lerp(low, high, (float)chance.NextDouble());
        float NextWait() => Between(recipe.sky.shooting.waitMin, recipe.sky.shooting.waitMax);

        void OnDestroy()
        {
            foreach (Object thing in made) Destroy(thing);
        }

        // ---- colours ----

        // The stars' texture: one row for each tint, from black to the ceiling,
        // and a last row from the background colour to the glow's peak.
        static Texture2D MakeRamp(RoomRecipe recipe)
        {
            RoomTint[] tints = recipe.sky.stars.tints;
            int rows = tints.Length + 1;
            var texture = new Texture2D(RampWidth, rows, TextureFormat.RGBA32, false)
            {
                wrapMode = TextureWrapMode.Clamp,
                filterMode = FilterMode.Bilinear,
            };
            Color background = recipe.Background;
            Color peak = recipe.grade.Apply(RoomRead.Colour(recipe.sky.glow.color, RoomGlow.DefaultColour));
            for (int x = 0; x < RampWidth; x++)
            {
                float t = x / (RampWidth - 1f);
                for (int row = 0; row < tints.Length; row++)
                {
                    Color colour = recipe.grade.Apply(RoomRead.Colour(tints[row].color, Color.white)) * (t * RoomRecipe.StarCeiling);
                    colour.a = 1f;
                    texture.SetPixel(x, row, colour);
                }
                texture.SetPixel(x, tints.Length, Color.Lerp(background, peak, t));
            }
            texture.Apply(false, true);
            return texture;
        }

        // The middle of a texel up and down, so neighbouring rows do not mix in.
        static Vector2 Ramp(float t, int row, int rows) =>
            new Vector2((Mathf.Clamp01(t) * (RampWidth - 1) + 0.5f) / RampWidth, (row + 0.5f) / rows);

        // The colour behind everything in a direction: the gradient or the flat
        // background, with the horizon glow mixed in. Used where the glow has no
        // mesh of its own (under clouds, or over a gradient).
        static Color Base(RoomRecipe recipe, Color background, Color[] gradient, Color glow, float elevation)
        {
            RoomStop[] stops = recipe.sky.gradient;
            Color colour = background;
            if (stops.Length > 0)
            {
                colour = gradient[stops.Length - 1];
                for (int i = 0; i < stops.Length; i++)
                {
                    if (elevation > stops[i].at) continue;
                    colour = i == 0 ? gradient[0]
                        : Color.Lerp(gradient[i - 1], gradient[i], Mathf.InverseLerp(stops[i - 1].at, stops[i].at, elevation));
                    break;
                }
            }
            float height = recipe.sky.glow.heightDeg;
            if (height > 0f)
            {
                float fade = 1f - Mathf.Abs(elevation) / height;
                if (fade > 0f) colour = Color.Lerp(colour, glow, fade * fade);
            }
            return colour;
        }

        static Color[] Graded(RoomRecipe recipe, RoomStop[] stops)
        {
            var colours = new Color[stops.Length];
            for (int i = 0; i < stops.Length; i++)
                colours[i] = recipe.grade.Apply(RoomRead.Colour(stops[i].color, Color.black));
            return colours;
        }

        // The gradient from straight down to straight up, with the glow in it.
        static Texture2D MakeGradient(RoomRecipe recipe)
        {
            var random = new System.Random(recipe.seed + 1);
            Color background = recipe.Background;
            Color[] gradient = Graded(recipe, recipe.sky.gradient);
            Color glow = recipe.grade.Apply(RoomRead.Colour(recipe.sky.glow.color, RoomGlow.DefaultColour));
            var pixels = new Color32[GradientWidth * CloudHeight];
            for (int y = 0; y < CloudHeight; y++)
            {
                Color colour = Base(recipe, background, gradient, glow, ((y + 0.5f) / CloudHeight - 0.5f) * 180f);
                for (int x = 0; x < GradientWidth; x++)
                    pixels[y * GradientWidth + x] = new Color32(
                        Dithered(colour.r, random, 255), Dithered(colour.g, random, 255), Dithered(colour.b, random, 255), 255);
            }
            var texture = new Texture2D(GradientWidth, CloudHeight, TextureFormat.RGBA32, false)
            {
                wrapModeU = TextureWrapMode.Repeat,
                wrapModeV = TextureWrapMode.Clamp,
                filterMode = FilterMode.Bilinear,
            };
            texture.SetPixels32(pixels);
            texture.Apply(false, true);
            return texture;
        }

        // ---- directions ----

        // A point on the unit sphere: u goes once around, v from straight down to
        // straight up. The sphere's mesh and the cloud texture both use it.
        static Vector3 Direction(float u, float v)
        {
            float around = u * 2f * Mathf.PI;
            float elevation = (v - 0.5f) * Mathf.PI;
            return new Vector3(
                Mathf.Cos(elevation) * Mathf.Sin(around),
                Mathf.Sin(elevation),
                Mathf.Cos(elevation) * Mathf.Cos(around));
        }

        // A direction from degrees right of straight ahead and degrees above the horizon.
        static Vector3 Bearing(float right, float up) => Direction(right / 360f, up / 180f + 0.5f);

        // The galaxy's own directions: to its highest point, along it to where it
        // meets the horizon, and square to both.
        static Vector3 BandTop(RoomBand band) => Bearing(band.bearingDeg, band.tiltDeg);
        static Vector3 BandSide(RoomBand band) => Bearing(band.bearingDeg + 90f, 0f);
        static Vector3 BandPole(RoomBand band) => Vector3.Cross(BandTop(band), BandSide(band)).normalized;

        // ---- meshes ----

        // A band of the sphere between two heights (v, as above). uv is asked for
        // each vertex, given u and how far up the band it is (0 to 1).
        static MeshData SphereBand(int rings, int sides, float bottom, float top, System.Func<float, float, Vector2> uv)
        {
            var vertices = new Vector3[(rings + 1) * (sides + 1)];
            var uvs = new Vector2[vertices.Length];
            var triangles = new int[rings * sides * 6];
            int n = 0, i = 0;

            for (int ring = 0; ring <= rings; ring++)
            {
                float up = ring / (float)rings;
                for (int side = 0; side <= sides; side++)
                {
                    float u = side / (float)sides;
                    vertices[n] = Radius * Direction(u, Mathf.Lerp(bottom, top, up));
                    uvs[n++] = uv(u, up);
                }
            }
            for (int ring = 0; ring < rings; ring++)
                for (int side = 0; side < sides; side++)
                {
                    int a = ring * (sides + 1) + side;
                    int b = a + sides + 1;
                    triangles[i++] = a; triangles[i++] = b; triangles[i++] = a + 1;
                    triangles[i++] = a + 1; triangles[i++] = b; triangles[i++] = b + 1;
                }
            return new MeshData { vertices = vertices, uvs = uvs, triangles = triangles };
        }

        public static MeshData GlowData(RoomRecipe recipe)
        {
            int rows = recipe.sky.stars.tints.Length + 1;
            float half = recipe.sky.glow.heightDeg / 180f;
            return SphereBand(GlowRings, GlowSides, 0.5f - half, 0.5f + half, (u, up) =>
            {
                float fade = 1f - Mathf.Abs(up * 2f - 1f);
                return Ramp(fade * fade, rows - 1, rows);       // soft edges, brightest at eye level
            });
        }

        // The directions of a bright star's rings, in each quarter turn: an arm of
        // the cross, its shoulder, the diagonal, the next arm's shoulder.
        static readonly float[] Quarter = { 0f, 9f, 45f, 81f };
        const int Points = 16;

        // Every star in one mesh: those all over, those of the band, the bright ones.
        public static MeshData StarData(RoomRecipe recipe)
        {
            RoomStars field = recipe.sky.stars;
            RoomBand band = recipe.sky.band;
            RoomBright bright = recipe.sky.bright;
            RoomTint[] tints = field.tints;
            int rows = tints.Length + 1;
            Vector3 bandTop = BandTop(band), bandSide = BandSide(band), bandPole = BandPole(band);

            int squares = field.count + band.count;
            // At the caps about 41,200 vertices, within what 16-bit indices reach (65,536).
            var vertices = new Vector3[squares * 4 + bright.count * (1 + 3 * Points)];
            var uvs = new Vector2[vertices.Length];
            var triangles = new int[squares * 6 + bright.count * Points * 5 * 3];
            int v = 0, i = 0;

            var random = new System.Random(recipe.seed);
            float Next01() => (float)random.NextDouble();
            Vector2 StarColour(float level, int tint) => Ramp(level / RoomRecipe.StarCeiling, tint, rows);
            // The first tint takes what the others leave.
            float second = tints.Length > 1 ? tints[1].share : 0f;
            float third = tints.Length > 2 ? second + tints[2].share : second;
            int Tint()
            {
                float pick = Next01();
                return pick < second ? 1 : pick < third ? 2 : 0;
            }
            // Even over the sphere: height and bearing both uniform.
            Vector3 Anywhere()
            {
                float y = Next01() * 2f - 1f;
                float bearing = Next01() * 2f * Mathf.PI;
                float flat = Mathf.Sqrt(1f - y * y);
                return new Vector3(flat * Mathf.Cos(bearing), y, flat * Mathf.Sin(bearing));
            }
            Quaternion Facing(Vector3 direction) =>
                Quaternion.LookRotation(direction) * Quaternion.Euler(0f, 0f, Next01() * 90f);
            // A small square facing the centre, turned by a random amount.
            void Square(Vector3 direction, float size, Vector2 uv)
            {
                Quaternion facing = Facing(direction);
                Vector3 right = facing * Vector3.right * (size * 0.5f);
                Vector3 up = facing * Vector3.up * (size * 0.5f);
                Vector3 centre = direction * Radius;
                int first = v;
                vertices[v] = centre - right - up; uvs[v++] = uv;
                vertices[v] = centre - right + up; uvs[v++] = uv;
                vertices[v] = centre + right + up; uvs[v++] = uv;
                vertices[v] = centre + right - up; uvs[v++] = uv;
                triangles[i++] = first; triangles[i++] = first + 1; triangles[i++] = first + 2;
                triangles[i++] = first; triangles[i++] = first + 2; triangles[i++] = first + 3;
            }
            // How large a star of this brightness is. With `follows` at 1 the size
            // is the brightness alone, and no random number is drawn for it.
            float Size(float low, float high, float follows, float brightness) =>
                Mathf.Lerp(low, high, follows >= 1f ? brightness : follows * brightness + (1f - follows) * Next01());

            for (int star = 0; star < field.count; star++)
            {
                Vector3 direction = Anywhere();
                // Mostly faint, a few brighter; the brighter ones tend to be larger.
                float brightness = Mathf.Pow(Next01(), 3f);
                float size = Size(field.sizeMin, field.sizeMax, field.sizeFollowsBrightness, brightness);
                Square(direction, size, StarColour(Mathf.Lerp(field.levelMin, field.levelMax, brightness), Tint()));
            }

            for (int star = 0; star < band.count; star++)
            {
                // Evenly along the circle; off it by a bell curve, some of them further.
                float along = Next01() * 2f * Mathf.PI;
                float bell = Mathf.Sqrt(-2f * Mathf.Log(1f - Next01())) * Mathf.Cos(2f * Mathf.PI * Next01());
                float off = bell * band.spreadDeg * (Next01() < band.wideShare ? band.wideFactor : 1f) * Mathf.Deg2Rad;
                Vector3 onCircle = bandTop * Mathf.Cos(along) + bandSide * Mathf.Sin(along);
                Vector3 direction = onCircle * Mathf.Cos(off) + bandPole * Mathf.Sin(off);

                float brightness = Mathf.Pow(Next01(), 3f);
                Square(direction, Mathf.Lerp(band.sizeMin, band.sizeMax, brightness),
                    StarColour(Mathf.Lerp(band.levelMin, band.levelMax, brightness), Tint()));
            }

            // The bright ones, kept well apart from each other. If there is no room
            // for them all, the rest are left out (their squares stay empty).
            var placed = new List<Vector3>();
            for (int tries = 0; placed.Count < bright.count && tries < 1000; tries++)
            {
                Vector3 direction = Anywhere();
                if (placed.Exists(other => Vector3.Angle(other, direction) < bright.apartDeg)) continue;
                placed.Add(direction);
                Quaternion facing = Facing(direction);
                float scale = Mathf.Lerp(bright.scaleMin, bright.scaleMax, Next01());
                float level = Mathf.Lerp(bright.levelMin, bright.levelMax, Next01());
                int tint = Tint();

                // A solid middle, then a soft glow that reaches further along four
                // arms. Nothing overlaps, so the middle is as bright as it ever gets.
                float metres = Radius * Mathf.Deg2Rad * scale;      // to a degree
                Vector3 centre = direction * Radius;
                Vector3 right = facing * Vector3.right * metres;
                Vector3 up = facing * Vector3.up * metres;
                int middle = v;
                vertices[v] = centre; uvs[v++] = StarColour(level, tint);

                // Three rings: the edge of the middle, the glow, and where it ends.
                for (int ring = 0; ring < 3; ring++)
                    for (int point = 0; point < Points; point++)
                    {
                        float turn = (point / 4 * 90f + Quarter[point % 4]) * Mathf.Deg2Rad;
                        bool arm = point % 4 == 0;
                        float reach = ring == 0 ? 0.07f : ring == 1 ? (arm ? 0.4f : 0.17f) : (arm ? 1.4f : 0.45f);
                        float share = ring == 0 ? 1f : ring == 1 ? (arm ? 0.4f : 0.2f) : 0f;
                        vertices[v] = centre + (right * Mathf.Cos(turn) + up * Mathf.Sin(turn)) * reach;
                        uvs[v++] = StarColour(level * share, tint);
                    }

                for (int point = 0; point < Points; point++)
                {
                    int next = (point + 1) % Points;
                    int a = middle + 1 + point, b = middle + 1 + next;
                    triangles[i++] = middle; triangles[i++] = a; triangles[i++] = b;
                    for (int ring = 0; ring < 2; ring++, a += Points, b += Points)
                    {
                        triangles[i++] = a; triangles[i++] = a + Points; triangles[i++] = b;
                        triangles[i++] = b; triangles[i++] = a + Points; triangles[i++] = b + Points;
                    }
                }
            }

            return new MeshData { vertices = vertices, uvs = uvs, triangles = triangles };
        }

        // A thin streak lying straight ahead, its head leading towards the right and
        // its tail fading to nothing behind. Shoot turns it to wherever it flies.
        public static MeshData StreakData(RoomRecipe recipe)
        {
            RoomShooting shooting = recipe.sky.shooting;
            int rows = recipe.sky.stars.tints.Length + 1;
            float length = Radius * shooting.lengthDeg * Mathf.Deg2Rad;
            float half = shooting.width * 0.5f;
            var vertices = new[]
            {
                new Vector3(-length, 0f, Radius), new Vector3(0f, half, Radius),
                new Vector3(shooting.width, 0f, Radius), new Vector3(0f, -half, Radius),
            };
            Vector2 head = Ramp(shooting.level / RoomRecipe.StarCeiling, 0, rows), tail = Ramp(0f, 0, rows);
            return new MeshData { vertices = vertices, uvs = new[] { tail, head, head, head }, triangles = new[] { 0, 1, 2, 0, 2, 3 } };
        }

        static Mesh Finish(string name, MeshData data)
        {
            var result = new Mesh { name = name };
            result.vertices = data.vertices;    // always under 65,536: the default 16-bit indices do
            result.uv = data.uvs;
            result.triangles = data.triangles;
            result.RecalculateBounds();
            result.UploadMeshData(true);
            return result;
        }

        // ---- clouds ----

        IEnumerator BuildClouds(Shader shader)
        {
            var pixels = new Color32[CloudWidth * CloudHeight];
            IEnumerator steps = CloudPixels(recipe, pixels, BuildSecondsPerFrame);
            while (steps.MoveNext()) yield return null;

            var texture = new Texture2D(CloudWidth, CloudHeight, TextureFormat.RGBA32, false)
            {
                wrapModeU = TextureWrapMode.Repeat,     // the left and right edges meet
                wrapModeV = TextureWrapMode.Clamp,
                filterMode = FilterMode.Bilinear,
            };
            texture.SetPixels32(pixels);
            texture.Apply(false, true);
            made.Add(texture);

            Mesh sphere = Finish("Sky Clouds", SphereBand(CloudRings, CloudSides, 0f, 1f, (u, up) => new Vector2(u, up)));
            clouds = AddLayer(shader, turning, "Clouds", sphere, texture, (int)RenderQueue.Background, false);
            built = true;
        }

        // Fills the cloud texture a few rows at a time, so that no frame is held up
        // for long (it stops for a frame whenever secondsPerFrame is used up). The
        // noise is sampled at each texel's direction, so there is no seam where the
        // texture wraps and no pinching at the poles.
        public static IEnumerator CloudPixels(RoomRecipe recipe, Color32[] pixels, float secondsPerFrame)
        {
            RoomClouds c = recipe.sky.clouds;
            var random = new System.Random(recipe.seed + 1);
            var noise = new Noise(random);
            Vector3 bandPole = BandPole(recipe.sky.band);
            float bandWidth = Mathf.Sin(c.bandWidthDeg * Mathf.Deg2Rad);
            Color background = recipe.Background;
            Color[] gradient = Graded(recipe, recipe.sky.gradient);
            Color[] cloudColours = Graded(recipe, c.colours);
            Color glow = recipe.grade.Apply(RoomRead.Colour(recipe.sky.glow.color, RoomGlow.DefaultColour));
            bool flat = recipe.sky.gradient.Length == 0 && recipe.sky.glow.heightDeg <= 0f;

            // Nothing is ever brighter than the brightest thing asked for.
            float most = c.brightness;
            foreach (Color colour in gradient) most = Mathf.Max(most, colour.maxColorComponent);
            most = Mathf.Max(most, background.maxColorComponent);
            if (recipe.sky.glow.heightDeg > 0f) most = Mathf.Max(most, glow.maxColorComponent);
            int ceiling = Mathf.FloorToInt(most * 255f);

            float frameStart = Time.realtimeSinceStartup;
            for (int y = 0; y < CloudHeight; y++)
            {
                float elevation = ((y + 0.5f) / CloudHeight - 0.5f) * 180f;
                Color behind = flat ? background : Base(recipe, background, gradient, glow, elevation);
                for (int x = 0; x < CloudWidth; x++)
                {
                    Vector3 direction = Direction((x + 0.5f) / CloudWidth, (y + 0.5f) / CloudHeight);

                    float shape = 0f, weight = 0.5f, total = 0f, scale = c.detail;
                    for (int octave = 0; octave < c.octaves; octave++)
                    {
                        // Each octave is moved aside, so their grids do not line up.
                        shape += weight * noise.At(direction * scale + Vector3.one * (octave * 17.3f));
                        total += weight;
                        weight *= 0.5f;
                        scale *= 2f;
                    }
                    // Thicker along the galaxy's circle, a little thinner away from it.
                    float off = Vector3.Dot(direction, bandPole) / bandWidth;
                    float near = Mathf.Exp(-off * off);
                    float density = Mathf.SmoothStep(0f, 1f, Mathf.InverseLerp(c.starts, c.full,
                        shape / total + c.bandBoost * near - c.thinning));

                    Color colour = behind;
                    if (density > 0f)
                    {
                        float hue = noise.At(direction * c.colourDetail + new Vector3(41.7f, 9.2f, 23.5f));
                        colour = Color.Lerp(behind, CloudColour(c.colours, cloudColours, hue) * c.brightness, density);
                    }
                    pixels[y * CloudWidth + x] = new Color32(
                        Dithered(colour.r, random, ceiling), Dithered(colour.g, random, ceiling), Dithered(colour.b, random, ceiling), 255);
                }
                if (Time.realtimeSinceStartup - frameStart < secondsPerFrame) continue;
                yield return null;
                frameStart = Time.realtimeSinceStartup;
            }
        }

        // The colour for a value of the colour noise: below the first stop the
        // first colour, above the last the last, blended smoothly between two.
        static Color CloudColour(RoomStop[] stops, Color[] colours, float hue)
        {
            for (int i = 0; i + 1 < stops.Length; i++)
                if (hue < stops[i + 1].at || i + 2 == stops.Length)
                    return Color.Lerp(colours[i], colours[i + 1],
                        Mathf.SmoothStep(0f, 1f, Mathf.InverseLerp(stops[i].at, stops[i + 1].at, hue)));
            return colours[0];
        }

        // To 8 bits with up to half a step of noise, which hides banding in dark
        // gradients. Never above the ceiling.
        static byte Dithered(float value, System.Random random, int ceiling) =>
            (byte)Mathf.Clamp(Mathf.RoundToInt(value * 255f + (float)random.NextDouble() - 0.5f), 0, ceiling);

        // Smooth 3D noise (Perlin's), roughly -1 to 1, the same for the same seed.
        class Noise
        {
            readonly int[] order = new int[512];

            public Noise(System.Random random)
            {
                for (int i = 0; i < 256; i++) order[i] = i;
                for (int i = 255; i > 0; i--)
                {
                    int j = random.Next(i + 1);
                    int held = order[i]; order[i] = order[j]; order[j] = held;
                }
                for (int i = 0; i < 256; i++) order[256 + i] = order[i];
            }

            public float At(Vector3 p)
            {
                int cx = Mathf.FloorToInt(p.x), cy = Mathf.FloorToInt(p.y), cz = Mathf.FloorToInt(p.z);
                float x = p.x - cx, y = p.y - cy, z = p.z - cz;
                cx &= 255; cy &= 255; cz &= 255;
                int a = order[cx] + cy, aa = order[a] + cz, ab = order[a + 1] + cz;
                int b = order[cx + 1] + cy, ba = order[b] + cz, bb = order[b + 1] + cz;
                float u = Fade(x), v = Fade(y), w = Fade(z);
                return Mathf.LerpUnclamped(
                    Mathf.LerpUnclamped(
                        Mathf.LerpUnclamped(Slope(order[aa], x, y, z), Slope(order[ba], x - 1, y, z), u),
                        Mathf.LerpUnclamped(Slope(order[ab], x, y - 1, z), Slope(order[bb], x - 1, y - 1, z), u), v),
                    Mathf.LerpUnclamped(
                        Mathf.LerpUnclamped(Slope(order[aa + 1], x, y, z - 1), Slope(order[ba + 1], x - 1, y, z - 1), u),
                        Mathf.LerpUnclamped(Slope(order[ab + 1], x, y - 1, z - 1), Slope(order[bb + 1], x - 1, y - 1, z - 1), u), v), w);
            }

            static float Fade(float t) => t * t * t * (t * (t * 6f - 15f) + 10f);

            // The height at (x, y, z) of one of twelve slopes through a corner.
            static float Slope(int hash, float x, float y, float z)
            {
                int h = hash & 15;
                float a = h < 8 ? x : y;
                float b = h < 4 ? y : h == 12 || h == 14 ? x : z;
                return ((h & 1) == 0 ? a : -a) + ((h & 2) == 0 ? b : -b);
            }
        }
    }
}
