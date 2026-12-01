using System.Collections.Generic;
using UnityEngine;
using UnityEngine.Rendering;

namespace Nthplace
{
    // A room's particles (docs/rooms-plan.md 1.9): embers, fireflies, snow, dust.
    // Small soft lights in the air, each emitter one mesh that is rewritten every
    // frame.
    //
    // A particle has no memory. Where it is and how bright comes from its number
    // and the time alone: when it was born, where (a new place each life), how it
    // has drifted and wandered since, how far through its life it is. So nothing
    // is stored per particle, the same recipe always gives the same air, and
    // switching particles off and on leaves no mess.
    //
    // Each is a small diamond facing the head: bright in the middle, black at the
    // corners. Its light is added to what is behind it, so black is nothing and it
    // never shows as a dark mark. A particle inside the column the user sits in
    // (`keepClear`) is not drawn. They change slowly: nothing here flashes.
    public class RoomParticles : MonoBehaviour
    {
        const int AddQueue = 2801;      // with the glow, after everything solid, before terminals and menus

        // Hidden while the room it replaces is still showing.
        public bool Hidden;

        // Switched off by the guard when the room runs too slowly.
        public bool On = true;

        public int Count { get; private set; }

        class Emitter
        {
            public RoomEmitter recipe;
            public Mesh mesh;
            public MeshRenderer renderer;
            public Vector3[] points;
            public Color32[] colours;
            public Color colour;
            public Vector3 velocity, centre, box;
            public float wander, twinkle;
            public uint salt;
        }

        RoomRecipe recipe;
        ModeSwitch mode;
        readonly List<Emitter> emitters = new List<Emitter>();
        readonly List<Object> made = new List<Object>();
        float clock;
        bool shown;

        // Null when the recipe has no particles.
        public static RoomParticles Build(RoomRecipe recipe, ModeSwitch mode, bool hidden)
        {
            int total = 0;
            foreach (RoomEmitter emitter in recipe.particles) total += emitter.count;
            if (total == 0) return null;
            Shader shader = RoomBody.Find("Nthplace/Room", "NthplaceRoom");
            var particles = new GameObject("Room Particles (" + recipe.id + ")").AddComponent<RoomParticles>();
            particles.recipe = recipe;
            particles.mode = mode;
            particles.Hidden = hidden;
            particles.Count = total;
            for (int i = 0; i < recipe.particles.Length; i++)
                if (recipe.particles[i].count > 0) particles.Add(recipe.particles[i], i, shader);
            particles.Follow();
            return particles;
        }

        void Add(RoomEmitter from, int index, Shader shader)
        {
            int count = from.count;
            var emitter = new Emitter
            {
                recipe = from,
                points = new Vector3[count * 5],
                colours = new Color32[count * 5],
                colour = recipe.grade.Apply(from.Colour),
                velocity = from.Velocity,
                centre = from.Centre,
                box = from.BoxSize,
                wander = from.Wander,
                twinkle = from.Twinkle,
                salt = (uint)(recipe.seed * 31 + index * 7919 + 17),
            };
            // A middle and four corners each; four triangles, seen from both sides.
            var triangles = new int[count * 12];
            for (int i = 0; i < count; i++)
                for (int corner = 0; corner < 4; corner++)
                {
                    triangles[i * 12 + corner * 3] = i * 5;
                    triangles[i * 12 + corner * 3 + 1] = i * 5 + 1 + corner;
                    triangles[i * 12 + corner * 3 + 2] = i * 5 + 1 + (corner + 1) % 4;
                }
            emitter.mesh = new Mesh { name = "Particles " + from.kind };
            emitter.mesh.MarkDynamic();
            emitter.mesh.SetVertices(emitter.points);
            emitter.mesh.SetColors(emitter.colours);
            emitter.mesh.SetTriangles(triangles, 0, false);
            // Never culled by a stale box: everything it can reach, and room to drift.
            float reach = from.region.shape == "box" ? emitter.box.magnitude / 2f : from.region.radius + from.region.thickness;
            float travel = emitter.velocity.magnitude * from.lifeMax + emitter.wander + 1f;
            emitter.mesh.bounds = new Bounds(emitter.centre, Vector3.one * 2f * (reach + travel));

            var material = new Material(shader);
            material.SetFloat("_SrcBlend", (float)BlendMode.One);
            material.SetFloat("_DstBlend", (float)BlendMode.One);
            material.SetFloat("_ZWrite", 0f);
            material.SetFloat("_Cull", (float)CullMode.Off);
            material.renderQueue = AddQueue;
            made.Add(emitter.mesh);
            made.Add(material);

            var part = new GameObject(from.kind + " " + index);
            part.transform.SetParent(transform, false);
            part.AddComponent<MeshFilter>().sharedMesh = emitter.mesh;
            emitter.renderer = part.AddComponent<MeshRenderer>();
            emitter.renderer.sharedMaterial = material;
            emitter.renderer.shadowCastingMode = ShadowCastingMode.Off;
            emitter.renderer.receiveShadows = false;
            emitter.renderer.lightProbeUsage = LightProbeUsage.Off;
            emitter.renderer.reflectionProbeUsage = ReflectionProbeUsage.Off;
            emitter.renderer.enabled = false;
            emitters.Add(emitter);
        }

        void Follow()
        {
            if (mode != null && mode.field != null && mode.field.content != null)
            {
                Transform content = mode.field.content;
                transform.SetPositionAndRotation(content.position, Quaternion.Euler(0f, content.eulerAngles.y, 0f));
            }
        }

        void LateUpdate()
        {
            Follow();
            bool show = On && !Hidden && mode != null && !mode.Desk && mode.viewCamera != null;
            if (show != shown)
            {
                shown = show;
                foreach (Emitter emitter in emitters) emitter.renderer.enabled = show;
            }
            if (!show) return;

            // The room's own clock: a headset that slept does not jump the air ahead.
            clock += Mathf.Min(Time.unscaledDeltaTime, 0.1f);
            // Which way is "across" and "up" for the head, in the room's own space.
            Transform view = mode.viewCamera.transform;
            Vector3 across = transform.InverseTransformDirection(view.right), up = transform.InverseTransformDirection(view.up);
            foreach (Emitter emitter in emitters)
            {
                Fill(emitter, clock, across, up, recipe.keepClear);
                emitter.mesh.SetVertices(emitter.points);
                emitter.mesh.SetColors(emitter.colours);
            }
        }

        // Every particle of one emitter at a time.
        static void Fill(Emitter emitter, float time, Vector3 across, Vector3 up, float keepClear)
        {
            RoomEmitter recipe = emitter.recipe;
            float half = recipe.size / 2f;
            Vector3 right = across * half, top = up * half;
            var black = new Color32(0, 0, 0, 255);
            for (int i = 0; i < recipe.count; i++)
            {
                Vector3 place = At(emitter, i, time, out float level);
                // Not in the column the user sits in.
                if (level > 0f && place.x * place.x + place.z * place.z < keepClear * keepClear && place.y > -0.5f && place.y < 3.5f) level = 0f;
                int v = i * 5;
                emitter.points[v] = place;
                emitter.points[v + 1] = place + right;
                emitter.points[v + 2] = place + top;
                emitter.points[v + 3] = place - right;
                emitter.points[v + 4] = place - top;
                emitter.colours[v] = new Color32(Byte(emitter.colour.r * level), Byte(emitter.colour.g * level), Byte(emitter.colour.b * level), 255);
                emitter.colours[v + 1] = emitter.colours[v + 2] = emitter.colours[v + 3] = emitter.colours[v + 4] = black;
            }
        }

        // Where one particle is at a time, and how bright (0 to 1).
        static Vector3 At(Emitter emitter, int i, float time, out float level)
        {
            RoomEmitter recipe = emitter.recipe;
            uint id = (uint)i * 2654435761u + emitter.salt;
            float life = Mathf.Lerp(recipe.lifeMin, recipe.lifeMax, Chance(id, 1));
            float since = time + Chance(id, 2) * life;
            float lives = Mathf.Floor(since / life);
            float age = since - lives * life;
            uint birth = id + (uint)lives * 40503u;     // a new place each life

            Vector3 place;
            RoomRegion region = recipe.region;
            if (region.shape == "box")
                place = emitter.centre + new Vector3((Chance(birth, 3) - 0.5f) * emitter.box.x, (Chance(birth, 4) - 0.5f) * emitter.box.y, (Chance(birth, 5) - 0.5f) * emitter.box.z);
            else
            {
                float angle = Chance(birth, 3) * 2f * Mathf.PI;
                float out_ = region.shape == "ring" ? region.radius + (Chance(birth, 4) - 0.5f) * region.thickness : region.radius * Mathf.Sqrt(Chance(birth, 4));
                place = emitter.centre + new Vector3(Mathf.Sin(angle) * out_, (Chance(birth, 5) - 0.5f) * region.thickness, Mathf.Cos(angle) * out_);
            }
            place += emitter.velocity * age;
            if (emitter.wander > 0f)
            {
                // Slow, uneven sideways play: three unhurried waves, each particle its own.
                float a = 0.5f + Chance(id, 6) * 0.8f, b = 0.5f + Chance(id, 7) * 0.8f, c = 0.5f + Chance(id, 8) * 0.8f;
                place += emitter.wander * new Vector3(Mathf.Sin(age * a + Chance(id, 9) * 6.28f), 0.5f * Mathf.Sin(age * b + Chance(id, 10) * 6.28f), Mathf.Cos(age * c + Chance(id, 11) * 6.28f));
            }

            // Comes up gently, goes out gently; twinkling only ever dims it, and slowly.
            float through = age / life;
            level = Mathf.Clamp01(Mathf.Min(through / 0.15f, (1f - through) / 0.25f));
            if (emitter.twinkle > 0f)
                level *= 1f - emitter.twinkle * (0.5f + 0.5f * Mathf.Sin(age * (2f + 3f * Chance(id, 12)) + Chance(id, 13) * 6.28f));
            return place;
        }

        // A number from 0 to 1 that is always the same for the same two numbers.
        static float Chance(uint id, uint which)
        {
            uint x = id ^ (which * 0x9E3779B9u);
            x ^= x >> 16; x *= 0x7FEB352Du; x ^= x >> 15; x *= 0x846CA68Bu; x ^= x >> 16;
            return (x & 0xFFFFFF) / 16777216f;
        }

        static byte Byte(float value) => (byte)Mathf.Clamp(Mathf.RoundToInt(value * 255f), 0, 255);

        // For the room check: where every particle of an emitter is at a time, and how bright.
        public static void Sample(RoomRecipe recipe, int index, float time, List<Vector3> places, List<float> levels)
        {
            RoomEmitter from = recipe.particles[index];
            var emitter = new Emitter
            {
                recipe = from, velocity = from.Velocity, centre = from.Centre, box = from.BoxSize, wander = from.Wander, twinkle = from.Twinkle,
                salt = (uint)(recipe.seed * 31 + index * 7919 + 17),
            };
            for (int i = 0; i < from.count; i++)
            {
                places.Add(At(emitter, i, time, out float level));
                levels.Add(level);
            }
        }

        void OnDestroy()
        {
            foreach (Object thing in made) Destroy(thing);
        }
    }
}
