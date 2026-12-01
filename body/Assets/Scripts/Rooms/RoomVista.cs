using System.Collections;
using System.Collections.Generic;
using UnityEngine;
using UnityEngine.Rendering;

namespace Nthplace
{
    // The rich part of a room's sky and what goes with it (the recipe's
    // `sky.nebula`, `sky.sun`, `sky.planets` and `platform`):
    //
    //   nebula    Six square pictures, one for each side of a box round the
    //             user, painted once by the graphics chip when the room is
    //             built (Hidden/Nthplace/NebulaBake, about 35 noise lookups a
    //             pixel) and then only shown (Nthplace/NebulaSky, one lookup).
    //             2048 pixels a side: about as fine as the headset can show.
    //   sun       A square that faces the user and adds a disc, a halo and
    //             spikes. It is also where the planets' light comes from.
    //   planets   Balls far away, shaded per pixel every frame: gas or rock,
    //             day and night, air at the edge, rings with their shadows.
    //   platform  A sheet of dark glass under the user that mirrors the nebula.
    //
    // RoomSky makes one of these when the recipe asks for any of it, shows and
    // hides it with the rest of the sky, and waits for `Ready` (the painting
    // takes six frames, one side each, so no frame is long).
    //
    // The sun, the planets and the nebula hang from the sky's turning part, so
    // they drift with the stars. The platform lies in the room, at the floor.
    public class RoomVista : MonoBehaviour
    {
        public const int FaceSize = 2048;
        const float PlanetFar = 60f;        // inside the stars (RoomSky.Radius)
        const float SunFar = 66f;

        // The six sides: which way each looks, and its right and up. The glass's
        // shader (NthplacePlatform.shader, `sky`) reads them back by the same table.
        static readonly Vector3[,] Faces =
        {
            { Vector3.right, Vector3.back, Vector3.up },
            { Vector3.left, Vector3.forward, Vector3.up },
            { Vector3.up, Vector3.right, Vector3.back },
            { Vector3.down, Vector3.right, Vector3.forward },
            { Vector3.forward, Vector3.right, Vector3.up },
            { Vector3.back, Vector3.left, Vector3.up },
        };

        // Set by tools that draw one picture and stop (RoomPhoto): paint everything at once.
        public static bool Immediate;

        public bool Ready { get; private set; }
        public bool HasNebula => faces != null;

        RoomRecipe recipe;
        ModeSwitch mode;
        Transform turning;
        RenderTexture[] faces;
        Material paint;
        readonly List<Renderer> parts = new List<Renderer>();
        readonly List<Material> skyMaterials = new List<Material>();
        readonly List<Object> made = new List<Object>();
        GameObject platform;
        Material glass;

        static readonly int AheadId = Shader.PropertyToID("_Ahead");
        static readonly int ToSkyId = Shader.PropertyToID("_ToSky");

        public static bool Wanted(RoomRecipe recipe)
        {
            RoomSkyRecipe sky = recipe.sky;
            return sky.nebula.brightness > 0f || sky.sun.sizeDeg > 0f || sky.planets.Length > 0 || recipe.platform.radius > 0f;
        }

        public static RoomVista Build(RoomRecipe recipe, ModeSwitch mode, Transform sky, Transform turning)
        {
            var vista = new GameObject("Vista").AddComponent<RoomVista>();
            vista.transform.SetParent(sky, false);
            vista.recipe = recipe;
            vista.mode = mode;
            vista.turning = turning;
            vista.Make();
            return vista;
        }

        static Shader Find(string name, string file) => RoomBody.Find(name, file);

        static Vector3 Way(float bearingDeg, float elevationDeg)
        {
            float b = bearingDeg * Mathf.Deg2Rad, e = elevationDeg * Mathf.Deg2Rad;
            return new Vector3(Mathf.Sin(b) * Mathf.Cos(e), Mathf.Sin(e), Mathf.Cos(b) * Mathf.Cos(e));
        }

        Color Graded(float[] colour, Color fallback) => recipe.grade.Apply(RoomRead.Colour(colour, fallback));

        Material NewMaterial(Shader shader)
        {
            var material = new Material(shader);
            material.SetVector("_Fade", new Vector4(1f, 0f, 0f, 0f));
            made.Add(material);
            return material;
        }

        Renderer Part(string name, Transform parent, Mesh mesh, Material material)
        {
            var part = new GameObject(name);
            part.transform.SetParent(parent, false);
            part.AddComponent<MeshFilter>().sharedMesh = mesh;
            var renderer = part.AddComponent<MeshRenderer>();
            renderer.sharedMaterial = material;
            renderer.shadowCastingMode = ShadowCastingMode.Off;
            renderer.receiveShadows = false;
            renderer.lightProbeUsage = LightProbeUsage.Off;
            renderer.reflectionProbeUsage = ReflectionProbeUsage.Off;
            renderer.enabled = false;
            parts.Add(renderer);
            return renderer;
        }

        void Make()
        {
            RoomSkyRecipe sky = recipe.sky;
            Vector3 sunWay = sky.sun.sizeDeg > 0f ? Way(sky.sun.bearingDeg, sky.sun.elevationDeg) : Way(140f, 25f);
            Color sunColour = Graded(sky.sun.color, new Color(1f, 0.93f, 0.82f));

            if (sky.nebula.brightness > 0f) MakeNebula();
            if (sky.sun.sizeDeg > 0f) MakeSun(sunWay, sunColour);
            for (int i = 0; i < sky.planets.Length; i++) MakePlanet(sky.planets[i], i, sunWay, sunColour);
            if (recipe.platform.radius > 0f) MakePlatform();

            if (faces == null) Ready = true;
            else if (Immediate)
            {
                for (int i = 0; i < 6; i++) Paint(i);
                Finish();
            }
            if (Immediate) Show(true, Vector3.forward);
            else StartCoroutine(PaintAll());
        }

        // ---- the nebula ----

        void MakeNebula()
        {
            Shader painter = Find("Hidden/Nthplace/NebulaBake", "NthplaceNebulaBake");
            Shader shown = Find("Nthplace/NebulaSky", "NthplaceNebulaSky");
            if (painter == null || shown == null) { Debug.LogWarning("[Nthplace] No nebula: its shaders are missing."); return; }
            RoomNebula nebula = recipe.sky.nebula;

            paint = new Material(painter);
            made.Add(paint);
            var random = new System.Random(recipe.seed + 91);
            paint.SetVector("_Seed", new Vector4((float)random.NextDouble() * 40f, (float)random.NextDouble() * 40f, (float)random.NextDouble() * 40f, (float)random.NextDouble() * 40f));
            paint.SetFloat("_Over", 1f + 1f / (FaceSize / 2f));
            paint.SetFloat("_Scale", nebula.scale);
            paint.SetFloat("_Warp", nebula.warp);
            paint.SetFloat("_Bright", nebula.brightness);
            paint.SetFloat("_Cover", nebula.cover);
            paint.SetFloat("_Dust", nebula.dust);
            paint.SetFloat("_StarDust", nebula.starDust);
            // Four colours along the scale; fewer given, the last is repeated.
            Color last = new Color(0.2f, 0.34f, 1f);
            for (int i = 0; i < 4; i++)
            {
                if (i < nebula.colours.Length) last = Graded(nebula.colours[i].color, last);
                paint.SetColor("_Col" + i, last);
            }
            Vector3 pole = Vector3.Cross(Way(nebula.bandBearingDeg, nebula.bandTiltDeg), Way(nebula.bandBearingDeg + 90f, 0f)).normalized;
            paint.SetVector("_BandPole", new Vector4(pole.x, pole.y, pole.z, nebula.bandWidthDeg * Mathf.Deg2Rad));
            paint.SetFloat("_BandBoost", nebula.bandBoost);
            Vector3 heart = Way(nebula.core.bearingDeg, nebula.core.elevationDeg);
            // How tight: the glow is down to about a third at widthDeg from its middle.
            float tight = Mathf.Log(0.35f) / Mathf.Log(Mathf.Cos(Mathf.Clamp(nebula.core.widthDeg, 3f, 80f) * Mathf.Deg2Rad));
            paint.SetVector("_Core", new Vector4(heart.x, heart.y, heart.z, tight));
            paint.SetColor("_CoreCol", Graded(nebula.core.color, new Color(1f, 0.72f, 0.5f)) * nebula.core.strength);
            paint.SetColor("_Back", recipe.Background);

            faces = new RenderTexture[6];
            float margin = 0.5f - 0.5f / (1f + 1f / (FaceSize / 2f));
            for (int i = 0; i < 6; i++)
            {
                var face = new RenderTexture(FaceSize, FaceSize, 0, RenderTextureFormat.ARGB32, RenderTextureReadWrite.Linear)
                {
                    name = "Nebula face " + i,
                    useMipMap = true,
                    autoGenerateMips = false,
                    filterMode = FilterMode.Trilinear,
                    wrapMode = TextureWrapMode.Clamp,
                    anisoLevel = 0,
                };
                face.Create();
                faces[i] = face;
                made.Add(face);

                Vector3 f = Faces[i, 0], r = Faces[i, 1], u = Faces[i, 2];
                float far = RoomSky.Radius / Mathf.Sqrt(3f);
                var mesh = new Mesh { name = "Nebula face " + i };
                mesh.vertices = new[] { (f - r - u) * far, (f + r - u) * far, (f + r + u) * far, (f - r + u) * far };
                mesh.uv = new[] { new Vector2(margin, margin), new Vector2(1f - margin, margin), new Vector2(1f - margin, 1f - margin), new Vector2(margin, 1f - margin) };
                mesh.triangles = new[] { 0, 1, 2, 0, 2, 3 };
                mesh.bounds = new Bounds(Vector3.zero, Vector3.one * RoomSky.Radius * 2f);
                made.Add(mesh);

                Material material = NewMaterial(shown);
                material.mainTexture = face;
                material.SetFloat("_Level", 1f);
                material.SetColor("_Back", recipe.Background);
                float outer = Mathf.Cos(nebula.calmAheadDeg * 1.5f * Mathf.Deg2Rad), inner = Mathf.Cos(nebula.calmAheadDeg * 0.6f * Mathf.Deg2Rad);
                material.SetVector("_Calm", new Vector4(outer, inner, nebula.calm, 0f));
                material.renderQueue = (int)RenderQueue.Background;
                skyMaterials.Add(material);
                Part("Nebula " + i, turning, mesh, material);
            }
        }

        void Paint(int i)
        {
            paint.SetVector("_F", Faces[i, 0]);
            paint.SetVector("_R", Faces[i, 1]);
            paint.SetVector("_U", Faces[i, 2]);
            Graphics.Blit(null, faces[i], paint);
            faces[i].GenerateMips();
        }

        IEnumerator PaintAll()
        {
            float started = Time.realtimeSinceStartup;
            for (int i = 0; i < 6; i++)
            {
                Paint(i);
                yield return null;
                yield return null;      // a frame's rest between sides
            }
            Debug.Log(string.Format(System.Globalization.CultureInfo.InvariantCulture,
                "[Nthplace] room '{0}' nebula painted: 6 sides of {1} in {2:0} ms", recipe.id, FaceSize, (Time.realtimeSinceStartup - started) * 1000f));
            Finish();
        }

        void Finish()
        {
            if (paint != null) { Destroy(paint); made.Remove(paint); paint = null; }
            Ready = true;
        }

        // ---- the sun ----

        void MakeSun(Vector3 way, Color colour)
        {
            Shader shader = Find("Nthplace/SunGlare", "NthplaceSunGlare");
            if (shader == null) return;
            RoomSkySun sun = recipe.sky.sun;
            Material material = NewMaterial(shader);
            material.SetColor("_SunCol", colour);
            material.SetFloat("_Glare", sun.glare);
            float half = SunFar * Mathf.Tan(sun.sizeDeg * Mathf.Deg2Rad);
            Renderer part = Part("Sun", turning, Square(half), material);
            part.transform.localPosition = way * SunFar;
            part.transform.localRotation = Quaternion.LookRotation(way, Vector3.up);
        }

        Mesh Square(float half)
        {
            var mesh = new Mesh { name = "Square" };
            mesh.vertices = new[] { new Vector3(-half, -half, 0f), new Vector3(half, -half, 0f), new Vector3(half, half, 0f), new Vector3(-half, half, 0f) };
            mesh.uv = new[] { new Vector2(0f, 0f), new Vector2(1f, 0f), new Vector2(1f, 1f), new Vector2(0f, 1f) };
            mesh.triangles = new[] { 0, 1, 2, 0, 2, 3 };
            made.Add(mesh);
            return mesh;
        }

        // ---- planets ----

        void MakePlanet(RoomPlanet planet, int index, Vector3 sunWay, Color sunColour)
        {
            Shader shader = Find("Nthplace/Planet", "NthplacePlanet");
            if (shader == null) return;
            Vector3 way = Way(planet.bearingDeg, planet.elevationDeg);
            float radius = PlanetFar * Mathf.Tan(planet.sizeDeg * 0.5f * Mathf.Deg2Rad);

            var holder = new GameObject("Planet " + index).transform;
            holder.SetParent(turning, false);
            holder.localPosition = way * PlanetFar;
            // Its axis leans, towards the user's right and a little towards them, so rings show open.
            holder.localRotation = Quaternion.LookRotation(way, Vector3.up) * Quaternion.Euler(planet.tiltDeg, 0f, planet.rollDeg);
            holder.localScale = Vector3.one * radius;
            Vector3 sunHere = Quaternion.Inverse(holder.localRotation) * sunWay;
            bool rings = planet.rings.outer > 0f;

            Material material = NewMaterial(shader);
            material.SetFloat("_Rock", planet.kind == "rock" ? 1f : 0f);
            material.SetColor("_ColA", Graded(planet.color, new Color(0.78f, 0.62f, 0.44f)));
            material.SetColor("_ColB", Graded(planet.color2, new Color(0.5f, 0.36f, 0.28f)));
            material.SetColor("_ColC", Graded(planet.color3, new Color(0.9f, 0.84f, 0.74f)));
            material.SetColor("_Air", Graded(planet.atmosphere, new Color(0.35f, 0.55f, 1f)));
            material.SetVector("_Sun", sunHere);
            material.SetColor("_SunCol", sunColour);
            material.SetFloat("_Bands", planet.bands);
            material.SetFloat("_Turn", planet.spinDegPerSecond * Mathf.Deg2Rad);
            material.SetFloat("_Seed", (recipe.seed % 97) + index * 13.7f);
            material.SetVector("_Ring", rings ? new Vector4(planet.rings.inner, planet.rings.outer, 0.75f * planet.rings.opacity, 0f) : Vector4.zero);
            material.renderQueue = (int)RenderQueue.Background + 3;
            Part("Ball", holder, Ball(), material);

            if (!rings) return;
            Shader ringShader = Find("Nthplace/PlanetRing", "NthplacePlanetRing");
            if (ringShader == null) return;
            Material ring = NewMaterial(ringShader);
            ring.SetVector("_Ring", new Vector4(planet.rings.inner, planet.rings.outer, planet.rings.opacity, 0f));
            ring.SetColor("_RingCol", Graded(planet.rings.color, new Color(0.8f, 0.72f, 0.6f)));
            ring.SetVector("_Sun", sunHere);
            ring.SetColor("_SunCol", sunColour);
            ring.SetFloat("_Seed", index * 3.1f + 1f);
            ring.renderQueue = (int)RenderQueue.Background + 4;
            float o = planet.rings.outer;
            var flat = new Mesh { name = "Rings" };
            flat.vertices = new[] { new Vector3(-o, 0f, -o), new Vector3(o, 0f, -o), new Vector3(o, 0f, o), new Vector3(-o, 0f, o) };
            flat.triangles = new[] { 0, 1, 2, 0, 2, 3 };
            made.Add(flat);
            Part("Rings", holder, flat, ring);
        }

        Mesh ball;

        Mesh Ball()
        {
            if (ball != null) return ball;
            const int rings = 32, sides = 48;
            var vertices = new Vector3[(rings + 1) * (sides + 1)];
            var triangles = new int[rings * sides * 6];
            for (int r = 0; r <= rings; r++)
            {
                float up = Mathf.PI * r / rings;
                for (int s = 0; s <= sides; s++)
                {
                    float round = 2f * Mathf.PI * s / sides;
                    vertices[r * (sides + 1) + s] = new Vector3(Mathf.Sin(up) * Mathf.Cos(round), Mathf.Cos(up), Mathf.Sin(up) * Mathf.Sin(round));
                }
            }
            int t = 0;
            for (int r = 0; r < rings; r++)
                for (int s = 0; s < sides; s++)
                {
                    int a = r * (sides + 1) + s, b = a + sides + 1;
                    triangles[t++] = a; triangles[t++] = a + 1; triangles[t++] = b;
                    triangles[t++] = a + 1; triangles[t++] = b + 1; triangles[t++] = b;
                }
            ball = new Mesh { name = "Planet ball", vertices = vertices, triangles = triangles };
            made.Add(ball);
            return ball;
        }

        // ---- the platform ----

        void MakePlatform()
        {
            Shader shader = Find("Nthplace/Platform", "NthplacePlatform");
            // In the room, at the floor. A tool that draws one picture has no room: under its camera then.
            Transform room = mode != null && mode.field != null ? mode.field.content : null;
            if (shader == null || (room == null && !Immediate)) return;
            RoomPlatform p = recipe.platform;
            glass = NewMaterial(shader);
            glass.SetFloat("_Radius", p.radius);
            glass.SetFloat("_Reflect", faces != null ? p.reflect : 0f);
            glass.SetFloat("_Blur", p.blur);
            glass.SetFloat("_Level", 1f);
            glass.SetFloat("_Spacing", p.spacing);
            glass.SetFloat("_LineWidth", p.lineWidth);
            glass.SetFloat("_UvScale", 1f / (1f + 1f / (FaceSize / 2f)));
            glass.SetColor("_Color", Graded(p.color, new Color(0.02f, 0.024f, 0.034f)));
            glass.SetColor("_LineColor", Graded(p.lineColor, new Color(0.1f, 0.13f, 0.2f)));
            for (int i = 0; i < 6; i++) glass.SetTexture("_Sky" + i, faces != null ? faces[i] : Texture2D.blackTexture);

            float r = p.radius;
            var mesh = new Mesh { name = "Platform" };
            mesh.vertices = new[] { new Vector3(-r, 0f, -r), new Vector3(r, 0f, -r), new Vector3(r, 0f, r), new Vector3(-r, 0f, r) };
            mesh.triangles = new[] { 0, 2, 1, 0, 3, 2 };
            made.Add(mesh);
            Renderer part = Part("Room Platform (" + recipe.id + ")", room != null ? room : transform, mesh, glass);
            if (room == null) part.transform.localPosition = new Vector3(0f, -1.2f, 0f);
            platform = part.gameObject;
        }

        // Called by the sky after it has placed itself, every frame.
        public void Show(bool show, Vector3 ahead)
        {
            foreach (Renderer part in parts) if (part != null) part.enabled = show;
            if (!show) return;
            foreach (Material material in skyMaterials) material.SetVector(AheadId, ahead);
            if (glass != null) glass.SetMatrix(ToSkyId, turning.worldToLocalMatrix);
        }

        void OnDestroy()
        {
            if (platform != null) Destroy(platform);
            foreach (Object thing in made)
            {
                if (thing is RenderTexture texture) texture.Release();
                Destroy(thing);
            }
        }
    }
}
