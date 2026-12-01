using System.Collections;
using System.Collections.Generic;
using UnityEngine;
using UnityEngine.Rendering;

namespace Nthplace
{
    // The quiet sky of the Void, in one of two skins:
    //
    //   Stars    dim stars all round, a band of fainter ones across the sky like a
    //            galaxy seen edge-on, a few brighter ones, now and then a shooting
    //            star, and a faint glow at the horizon
    //   Nebula   the same sky with soft coloured clouds, thickest along the band,
    //            and no horizon glow
    //
    // Everything but the shooting star's flight is made when the app starts and
    // kept, so changing the skin only changes what is shown. "Change the sky" in
    // the command list does that, and the choice is remembered.
    //
    // It is drawn before everything else and writes no depth, so whatever else
    // is in the scene covers it. It stays centred on the head, so it can never
    // be walked up to, and faces the way the agents do, so the band stays clear
    // of the space straight ahead. It turns very slowly about the band's own
    // axis: the stars drift, the band stays where it is. In Desk mode it is off:
    // anything drawn there would cover the real room.
    //
    // SUPERSEDED: rooms now draw the sky from a recipe (Rooms/RoomHost.cs,
    // Rooms/RoomSky.cs, Resources/Rooms/nebula.json and stars.json). This stays
    // as the way back (PlayerPrefs nthplace.sky.old = 1) and as what the editor
    // check compares the recipe sky with, until the user has seen them match.
    public class VoidSky : MonoBehaviour
    {
        // For the editor check only: every mesh and the cloud pixels as they are made.
        public static System.Action<string, Vector3[], Vector2[], int[]> OnMesh;
        public static System.Action<Color32[]> OnCloudPixels;

        public enum Skin { Stars, Nebula }

        const string PrefKey = "nthplace.sky";

        const int Seed = 4477;
        const float Radius = 70f;               // metres; inside the camera's far plane (100)
        const float DegreesPerSecond = 0.12f;   // one turn in 50 minutes

        const int FieldStars = 3000;            // all over the sky
        const float SmallestStar = 0.08f;       // metres across, at Radius
        const float LargestStar = 0.18f;
        const float BlueStars = 0.16f;          // share of stars that are faintly blue
        const float WarmStars = 0.12f;          // and faintly orange; the rest are near white

        // The galaxy: a circle round the whole sky that passes high over the agents
        // and comes down to eye level well off to the sides.
        const int BandStars = 5000;
        const float BandPeakBearing = 0f;       // degrees right of straight ahead where it is highest
        const float BandTilt = 55f;             // how high that is, in degrees above the horizon
        const float BandSpread = 6f;            // degrees; most band stars are about this close to it
        const float BandCloudWidth = 18f;       // degrees either side where the clouds thicken
        const float BandCloudBoost = 0.16f;     // added to the cloud noise on the circle
        const float CloudThinning = 0.03f;      // taken from it far away

        const int BrightOnes = 12;

        static readonly bool ShootingStars = true;  // false: none
        const float ShortestWait = 40f;         // seconds between shooting stars
        const float LongestWait = 90f;
        const float StreakSeconds = 1f;
        const float StreakDegrees = 6f;         // length of the streak
        const float StreakTravel = 14f;         // degrees it moves while it shows
        const float StreakWidth = 0.14f;        // metres, at its head
        const float ClearAhead = 60f;           // degrees either side of straight ahead with none

        const float GlowHeight = 14f;           // degrees above and below the horizon
        const int GlowRings = 14;               // even, so that one ring lies on the horizon
        const int GlowSides = 64;

        // Colours as they appear on screen. A star's level is its strongest
        // channel; its light is added to whatever is behind it.
        const float StarCeiling = 0.7f;         // no star is given more than this
        static readonly Color[] StarTints =
        {
            new Color(0.93f, 0.96f, 1.00f),     // near white
            new Color(0.70f, 0.82f, 1.00f),     // faintly blue
            new Color(1.00f, 0.80f, 0.58f),     // faintly orange
        };
        static readonly Color GlowPeak = new Color(0.034f, 0.045f, 0.072f);

        // The brightest a cloud may be in any colour channel, as it appears on
        // screen. Terminal text sits in front; tune this after a look in the headset.
        const float NebulaBrightest = 0.16f;

        const int CloudWidth = 512;             // texels around the horizon
        const int CloudHeight = 256;            // texels from straight down to straight up
        const int CloudSides = 96;
        const int CloudRings = 48;
        const float CloudDetail = 1.8f;         // size of the largest shapes; higher is smaller
        const int CloudOctaves = 5;             // the finest is still a few texels across
        const float CloudStarts = 0f;           // noise below this is empty space
        const float CloudFull = 0.32f;          // noise above this is as bright as clouds get
        const float ColourDetail = 1.1f;
        const float BuildSecondsPerFrame = 0.003f;

        // Cloud colours at full strength, as parts of NebulaBrightest (so none above 1).
        static readonly Color Teal = new Color(0.14f, 0.72f, 0.70f);
        static readonly Color DeepBlue = new Color(0.20f, 0.34f, 1.00f);
        static readonly Color Violet = new Color(0.60f, 0.28f, 0.95f);
        static readonly Color Magenta = new Color(0.90f, 0.22f, 0.62f);

        // The stars' texture: one row for each tint, from black to StarCeiling, and
        // a last row from the background colour to the glow's peak.
        const int RampWidth = 256;
        const int RampRows = 4;
        const int GlowRow = 3;

        // The galaxy's own directions: to its highest point, along it to where it
        // meets the horizon, and square to both.
        static readonly Vector3 BandTop = Bearing(BandPeakBearing, BandTilt);
        static readonly Vector3 BandSide = Bearing(BandPeakBearing + 90f, 0f);
        static readonly Vector3 BandPole = Vector3.Cross(BandTop, BandSide).normalized;

        static readonly int BaseColor = Shader.PropertyToID("_BaseColor");

        static Skin chosen;

        ModeSwitch mode;
        MeshRenderer glow, stars, clouds;       // clouds is null until its texture is built
        MeshRenderer streak;                    // null if ShootingStars is off
        Material streakMaterial;
        Transform turning;                      // holds what drifts: the stars and clouds
        readonly List<Object> made = new List<Object>();    // to destroy with the sky
        float angle;

        // The shooting star: how long until the next, and how far through this one
        // (below 0 while there is none).
        readonly System.Random chance = new System.Random(Seed + 2);
        float wait, progress = -1f;
        Quaternion streakStart;

        // Steps to the next skin, from this frame on, and remembers it.
        public static Skin Next()
        {
            chosen = (Skin)(((int)Saved() + 1) % 2);
            PlayerPrefs.SetInt(PrefKey, (int)chosen);
            PlayerPrefs.Save();
            return chosen;
        }

        static Skin Saved() =>
            PlayerPrefs.GetInt(PrefKey, (int)Skin.Nebula) == (int)Skin.Stars ? Skin.Stars : Skin.Nebula;

        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.AfterSceneLoad)]
        static void Boot()
        {
            // A scene built when there was still a floor disc has it; the sky goes
            // all the way round without one.
            GameObject floor = GameObject.Find("/Floor");
            if (floor != null) Destroy(floor);

            if (!RoomHost.UseOldSky) return;    // a room draws the sky
            var modeSwitch = FindFirstObjectByType<ModeSwitch>();
            if (modeSwitch == null || FindFirstObjectByType<VoidSky>() != null) return;
            new GameObject("Void Sky").AddComponent<VoidSky>().mode = modeSwitch;
        }

        void Start()
        {
            Shader shader = Shader.Find("Universal Render Pipeline/Unlit");
            if (shader == null || mode == null || mode.viewCamera == null)
            {
                Debug.LogWarning("[Nthplace] No sky: the shader or the camera is missing.");
                enabled = false;
                return;
            }

            chosen = Saved();
            Texture2D colours = MakeColours(mode.voidColor);
            made.Add(colours);
            turning = new GameObject("Turning").transform;
            turning.SetParent(transform, false);
            // The queue sets the order: the stars come after the glow or the clouds.
            const int back = (int)RenderQueue.Background;
            glow = AddLayer(shader, transform, "Glow", MakeGlowMesh(), colours, back, false);
            stars = AddLayer(shader, turning, "Stars", MakeStarMesh(), colours, back + 1, true);
            if (ShootingStars)
            {
                streak = AddLayer(shader, transform, "Shooting Star", MakeStreakMesh(), colours, back + 2, true);
                streakMaterial = streak.sharedMaterial;
                wait = NextWait();
            }
            // Built even when the skin is Stars, so that changing it is immediate.
            StartCoroutine(BuildClouds(shader, mode.voidColor));
        }

        // One part of the sky: a mesh with its own unlit material, switched off
        // until LateUpdate knows the mode and the skin. One that adds puts its light
        // on top of what is behind it, so it can never show as a dark mark.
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

        // After every Start and Update, so a change of mode or skin takes effect in
        // the same frame, before anything is drawn.
        void LateUpdate()
        {
            if (stars == null) return;
            bool show = mode != null && !mode.Desk && mode.viewCamera != null;
            // Until the clouds are ready the Stars skin stands in. The Nebula has
            // no horizon glow: a flat band across the clouds reads as haze, and it
            // would paint over them.
            bool nebula = chosen == Skin.Nebula && clouds != null;
            stars.enabled = show;
            glow.enabled = show && !nebula;
            if (clouds != null) clouds.enabled = show && nebula;
            if (!show)
            {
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
            angle = Mathf.Repeat(angle + DegreesPerSecond * Time.unscaledDeltaTime, 360f);
            turning.localRotation = Quaternion.AngleAxis(angle, BandPole);

            if (streak != null) Shoot(Time.unscaledDeltaTime);
        }

        // Waits for the next shooting star, or moves and fades the one in flight.
        void Shoot(float seconds)
        {
            if (progress < 0f)
            {
                wait -= seconds;
                if (wait > 0f) return;
                wait = NextWait();
                progress = 0f;
                // Anywhere but ahead, above eye level, heading downwards.
                float bearing = Between(ClearAhead, 360f - ClearAhead);
                streakStart = Quaternion.Euler(-Between(15f, 60f), bearing, Between(-150f, -30f));
            }
            else progress += seconds / StreakSeconds;

            if (progress >= 1f)
            {
                progress = -1f;
                streak.enabled = false;
                return;
            }
            float strength = Mathf.Min(1f, progress * 6f) * (1f - progress);    // quick to come, slow to go
            streakMaterial.SetColor(BaseColor, new Color(strength, strength, strength, 1f));
            streak.transform.localRotation = streakStart * Quaternion.AngleAxis(StreakTravel * progress, Vector3.up);
            streak.enabled = true;
        }

        float Between(float low, float high) => Mathf.Lerp(low, high, (float)chance.NextDouble());
        float NextWait() => Between(ShortestWait, LongestWait);

        void OnDestroy()
        {
            foreach (Object thing in made) Destroy(thing);
        }

        static Texture2D MakeColours(Color background)
        {
            var texture = new Texture2D(RampWidth, RampRows, TextureFormat.RGBA32, false)
            {
                wrapMode = TextureWrapMode.Clamp,
                filterMode = FilterMode.Bilinear,
            };
            background.a = 1f;
            for (int x = 0; x < RampWidth; x++)
            {
                float t = x / (RampWidth - 1f);
                for (int row = 0; row < StarTints.Length; row++)
                {
                    Color colour = StarTints[row] * (t * StarCeiling);
                    colour.a = 1f;
                    texture.SetPixel(x, row, colour);
                }
                texture.SetPixel(x, GlowRow, Color.Lerp(background, GlowPeak, t));
            }
            texture.Apply(false, true);
            return texture;
        }

        // The middle of a texel up and down, so neighbouring rows do not mix in.
        static Vector2 Ramp(float t, int row) =>
            new Vector2((Mathf.Clamp01(t) * (RampWidth - 1) + 0.5f) / RampWidth, (row + 0.5f) / RampRows);
        static Vector2 StarColour(float level, int tint) => Ramp(level / StarCeiling, tint);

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

        // A band of the sphere between two heights (v, as above). uv is asked for
        // each vertex, given u and how far up the band it is (0 to 1).
        static Mesh MakeSphereBand(string name, int rings, int sides, float bottom, float top,
            System.Func<float, float, Vector2> uv)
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
            return Finish(name, vertices, uvs, triangles);
        }

        static Mesh MakeGlowMesh()
        {
            float half = GlowHeight / 180f;
            return MakeSphereBand("Void Glow", GlowRings, GlowSides, 0.5f - half, 0.5f + half, (u, up) =>
            {
                float fade = 1f - Mathf.Abs(up * 2f - 1f);
                return Ramp(fade * fade, GlowRow);          // soft edges, brightest at eye level
            });
        }

        // Every star in one mesh: those all over, those of the band, the bright ones.
        static Mesh MakeStarMesh()
        {
            const int squares = FieldStars + BandStars;
            // About 32,600 vertices, well within what 16-bit indices reach (65,536).
            var vertices = new Vector3[squares * 4 + BrightOnes * (1 + 3 * Points)];
            var uvs = new Vector2[vertices.Length];
            var triangles = new int[squares * 6 + BrightOnes * Points * 5 * 3];
            int v = 0, i = 0;

            var random = new System.Random(Seed);
            float Next01() => (float)random.NextDouble();
            int Tint()
            {
                float pick = Next01();
                return pick < BlueStars ? 1 : pick < BlueStars + WarmStars ? 2 : 0;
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

            for (int star = 0; star < FieldStars; star++)
            {
                Vector3 direction = Anywhere();
                // Mostly faint, a few brighter; the brighter ones tend to be larger.
                float brightness = Mathf.Pow(Next01(), 3f);
                float size = Mathf.Lerp(SmallestStar, LargestStar, 0.6f * brightness + 0.4f * Next01());
                Square(direction, size, StarColour(Mathf.Lerp(0.13f, 0.45f, brightness), Tint()));
            }

            for (int star = 0; star < BandStars; star++)
            {
                // Evenly along the circle; off it by a bell curve, a quarter of them further.
                float along = Next01() * 2f * Mathf.PI;
                float bell = Mathf.Sqrt(-2f * Mathf.Log(1f - Next01())) * Mathf.Cos(2f * Mathf.PI * Next01());
                float off = bell * BandSpread * (Next01() < 0.25f ? 2.2f : 1f) * Mathf.Deg2Rad;
                Vector3 onCircle = BandTop * Mathf.Cos(along) + BandSide * Mathf.Sin(along);
                Vector3 direction = onCircle * Mathf.Cos(off) + BandPole * Mathf.Sin(off);

                float brightness = Mathf.Pow(Next01(), 3f);
                Square(direction, Mathf.Lerp(0.065f, 0.12f, brightness),
                    StarColour(Mathf.Lerp(0.08f, 0.28f, brightness), Tint()));
            }

            // The bright ones, kept well apart from each other.
            var placed = new List<Vector3>();
            while (placed.Count < BrightOnes)
            {
                Vector3 direction = Anywhere();
                if (placed.Exists(other => Vector3.Angle(other, direction) < 35f)) continue;
                placed.Add(direction);
                Flare(vertices, uvs, triangles, ref v, ref i, direction * Radius, Facing(direction),
                    Mathf.Lerp(0.75f, 1.15f, Next01()), Mathf.Lerp(0.5f, 0.66f, Next01()), Tint());
            }

            return Finish("Void Stars", vertices, uvs, triangles);
        }

        // The directions of a bright star's rings, in each quarter turn: an arm of
        // the cross, its shoulder, the diagonal, the next arm's shoulder.
        static readonly float[] Quarter = { 0f, 9f, 45f, 81f };
        const int Points = 16;

        // A bright star: a solid middle, then a soft glow that reaches further along
        // four arms. Nothing overlaps, so the middle is as bright as it ever gets.
        static void Flare(Vector3[] vertices, Vector2[] uvs, int[] triangles, ref int v, ref int i,
            Vector3 centre, Quaternion facing, float scale, float level, int tint)
        {
            float metres = Radius * Mathf.Deg2Rad * scale;      // to a degree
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

        // A thin streak lying straight ahead, its head leading towards the right and
        // its tail fading to nothing behind. Shoot turns it to wherever it flies.
        static Mesh MakeStreakMesh()
        {
            float length = Radius * StreakDegrees * Mathf.Deg2Rad;
            float half = StreakWidth * 0.5f;
            var vertices = new[]
            {
                new Vector3(-length, 0f, Radius), new Vector3(0f, half, Radius),
                new Vector3(StreakWidth, 0f, Radius), new Vector3(0f, -half, Radius),
            };
            Vector2 head = StarColour(0.62f, 0), tail = StarColour(0f, 0);
            return Finish("Void Streak", vertices, new[] { tail, head, head, head },
                new[] { 0, 1, 2, 0, 2, 3 });
        }

        static Mesh Finish(string name, Vector3[] vertices, Vector2[] uvs, int[] triangles)
        {
            OnMesh?.Invoke(name, vertices, uvs, triangles);
            var result = new Mesh { name = name };
            result.vertices = vertices;     // always under 65,536: the default 16-bit indices do
            result.uv = uvs;
            result.triangles = triangles;
            result.RecalculateBounds();
            result.UploadMeshData(true);
            return result;
        }

        // Makes the cloud texture a few rows at a time, so that no frame is held up
        // for long, then adds the sphere that wears it. The noise is sampled at each
        // texel's direction, so there is no seam where the texture wraps and no
        // pinching at the poles.
        IEnumerator BuildClouds(Shader shader, Color background)
        {
            var random = new System.Random(Seed + 1);
            var noise = new Noise(random);
            var pixels = new Color32[CloudWidth * CloudHeight];
            float bandWidth = Mathf.Sin(BandCloudWidth * Mathf.Deg2Rad);
            float frameStart = Time.realtimeSinceStartup;

            for (int y = 0; y < CloudHeight; y++)
            {
                for (int x = 0; x < CloudWidth; x++)
                {
                    Vector3 direction = Direction((x + 0.5f) / CloudWidth, (y + 0.5f) / CloudHeight);

                    float shape = 0f, weight = 0.5f, total = 0f, scale = CloudDetail;
                    for (int octave = 0; octave < CloudOctaves; octave++)
                    {
                        // Each octave is moved aside, so their grids do not line up.
                        shape += weight * noise.At(direction * scale + Vector3.one * (octave * 17.3f));
                        total += weight;
                        weight *= 0.5f;
                        scale *= 2f;
                    }
                    // Thicker along the galaxy's circle, a little thinner away from it.
                    float off = Vector3.Dot(direction, BandPole) / bandWidth;
                    float near = Mathf.Exp(-off * off);
                    float density = Mathf.SmoothStep(0f, 1f, Mathf.InverseLerp(CloudStarts, CloudFull,
                        shape / total + BandCloudBoost * near - CloudThinning));

                    Color colour = background;
                    if (density > 0f)
                    {
                        float hue = noise.At(direction * ColourDetail + new Vector3(41.7f, 9.2f, 23.5f));
                        colour = Color.Lerp(background, CloudColour(hue) * NebulaBrightest, density);
                    }
                    pixels[y * CloudWidth + x] = new Color32(
                        Dithered(colour.r, random), Dithered(colour.g, random), Dithered(colour.b, random), 255);
                }
                if (Time.realtimeSinceStartup - frameStart < BuildSecondsPerFrame) continue;
                yield return null;
                frameStart = Time.realtimeSinceStartup;
            }

            var texture = new Texture2D(CloudWidth, CloudHeight, TextureFormat.RGBA32, false)
            {
                wrapModeU = TextureWrapMode.Repeat,     // the left and right edges meet
                wrapModeV = TextureWrapMode.Clamp,
                filterMode = FilterMode.Bilinear,
            };
            OnCloudPixels?.Invoke(pixels);
            texture.SetPixels32(pixels);
            texture.Apply(false, true);
            made.Add(texture);

            Mesh sphere = MakeSphereBand("Void Clouds", CloudRings, CloudSides, 0f, 1f,
                (u, up) => new Vector2(u, up));
            clouds = AddLayer(shader, turning, "Clouds", sphere, texture, (int)RenderQueue.Background, false);
        }

        // Mostly blue and violet, which the middle of the noise gives; teal and a
        // little magenta come from its rarer low and high ends.
        static Color CloudColour(float hue)
        {
            if (hue < -0.12f) return Blend(Teal, DeepBlue, -0.45f, -0.12f, hue);
            if (hue < 0.22f) return Blend(DeepBlue, Violet, -0.12f, 0.22f, hue);
            return Blend(Violet, Magenta, 0.22f, 0.55f, hue);
        }

        static Color Blend(Color from, Color to, float start, float end, float at) =>
            Color.Lerp(from, to, Mathf.SmoothStep(0f, 1f, Mathf.InverseLerp(start, end, at)));

        // To 8 bits with up to half a step of noise, which hides banding in dark
        // gradients. Never above the brightest a cloud may be.
        static byte Dithered(float value, System.Random random) =>
            (byte)Mathf.Clamp(Mathf.RoundToInt(value * 255f + (float)random.NextDouble() - 0.5f),
                0, Mathf.FloorToInt(NebulaBrightest * 255f));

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
