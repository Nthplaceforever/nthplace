using System;
using System.Collections.Generic;
using UnityEngine;

namespace Nthplace
{
    // A room recipe: the data a room is built from (docs/rooms-plan.md, section 1).
    // One JSON file. The names here are the names in the file, so they stay
    // spelled as the format spells them.
    //
    // Read() parses the text and puts every number inside its range. A number
    // outside is clamped and a warning says so; a recipe that cannot be used at
    // all gives null and an error. This file knows the top level, the grade, the
    // sky, the ground, the haze, the geometry with its motion, the particles, the
    // lights and the sound. `agents` (tints and the calm zone) is not built yet.
    [Serializable]
    public class RoomRecipe
    {
        public const int Format = 1;
        public const int MostStars = 10000;     // field plus band; one mesh with 16-bit indices holds them
        public const float StarCeiling = 0.7f;  // no star is brighter than this

        // Hard caps (docs/rooms-plan.md 1.12). The brain checks them too.
        public const int MostTriangles = 120000;    // geometry, after mirroring
        public const int MostCopies = 3000;         // shape copies, after mirroring
        public const int MostLitTriangles = 20000;  // of those, with `lit` shading
        public const int MostDrawCalls = 24;
        public const int MostParticles = 1500;
        public const float MostParticleCover = 0.05f;
        public const int MostPoints = 2;            // point lights
        public const float MostGlow = 2.5f;         // cover of `blend: add` geometry
        public const int Budget = 100;
        public const int SplitAbove = 10000;        // a layer with more triangles is drawn as four
        public const float Reach = 60f;             // nothing further than this from the centre
        // Shapes given as data (mesh, tube, terrain). The brain has the same numbers in rooms.ts.
        public const int MeshMostVertices = 2000;   // per layer
        public const int MeshMostTriangles = 4000;  // per layer, before copies
        public const float MeshReach = 40f;         // a mesh's own points, before `size`
        public const int TubeMostPoints = 64;
        public const int TerrainMostResolution = 64;
        public const float TerrainWidest = 120f;    // a terrain's size x and z

        public int format;
        public string id = "";
        public string name = "";
        public string description = "";
        public int seed = 4477;
        public float[] background;
        public float keepClear = 3.5f;
        public RoomGrade grade = new RoomGrade();
        public RoomArrival arrive = new RoomArrival();
        public RoomPlatform platform = new RoomPlatform();
        public RoomSkyRecipe sky = new RoomSkyRecipe();
        public RoomGround ground = new RoomGround();
        public RoomHaze haze = new RoomHaze();
        public RoomLayer[] geometry;
        public RoomLights lights = new RoomLights();
        public RoomEmitter[] particles;
        public RoomBed[] sound;

        // What Read() had to say: warnings, or the one error that refused the recipe.
        [NonSerialized] public List<string> warnings = new List<string>();

        public static readonly Color DefaultBackground = new Color(0.012f, 0.014f, 0.022f, 1f);

        // The background as it is drawn: graded, opaque.
        public Color Background => grade.Apply(RoomRead.Colour(background, DefaultBackground));

        // The recipe in the text, or null with the reason in error.
        public static RoomRecipe Read(string json, out string error)
        {
            error = null;
            if (string.IsNullOrWhiteSpace(json)) { error = "The recipe is empty."; return null; }
            RoomRecipe recipe;
            try { recipe = JsonUtility.FromJson<RoomRecipe>(json); }
            catch (Exception e) { error = "The recipe is not valid JSON: " + e.Message; return null; }
            return Check(recipe, out error);
        }

        // The same checks for a recipe that arrived already parsed, inside a
        // message from the brain. Gives the recipe back, or null with the reason.
        public static RoomRecipe Check(RoomRecipe recipe, out string error)
        {
            error = null;
            if (recipe == null) { error = "The recipe is not valid JSON."; return null; }
            recipe.warnings = new List<string>();
            if (recipe.format != Format) { error = "format must be " + Format + "."; return null; }
            if (!GoodId(recipe.id)) { error = "id must be 1 to 32 of a-z, 0-9 and -."; return null; }
            if (string.IsNullOrEmpty(recipe.name) || recipe.name.Length > 40) { error = "name must be 1 to 40 characters."; return null; }

            var fix = new RoomRead(recipe.warnings);
            recipe.description = recipe.description ?? "";
            if (recipe.description.Length > 200) { recipe.description = recipe.description.Substring(0, 200); fix.Warn("description cut to 200 characters"); }
            fix.Int(ref recipe.seed, 0, 1000000, "seed");
            fix.Colour(ref recipe.background, 0f, 0.2f, "background");
            fix.Number(ref recipe.keepClear, 3f, 10f, "keepClear");
            if (recipe.grade == null) recipe.grade = new RoomGrade();
            if (recipe.sky == null) recipe.sky = new RoomSkyRecipe();
            recipe.grade.Fix(fix);
            if (recipe.arrive == null) recipe.arrive = new RoomArrival();
            if (!recipe.arrive.Fix(fix, out error)) return null;
            if (recipe.platform == null) recipe.platform = new RoomPlatform();
            recipe.platform.Fix(fix);
            if (!recipe.sky.Fix(fix, out error)) return null;
            if (!recipe.FixBody(fix, out error)) return null;
            return recipe;
        }

        // The ground, haze, geometry and lights, and the caps on all of it.
        bool FixBody(RoomRead fix, out string error)
        {
            error = null;
            if (ground == null) ground = new RoomGround();
            if (haze == null) haze = new RoomHaze();
            if (lights == null) lights = new RoomLights();
            if (lights.sun == null) lights.sun = new RoomSun();
            if (geometry == null) geometry = new RoomLayer[0];

            if (string.IsNullOrEmpty(ground.type)) ground.type = "none";
            if (ground.type != "none" && ground.type != "disc" && ground.type != "grid") { error = "ground.type must be none, disc or grid."; return false; }
            fix.Number(ref ground.radius, 5f, 60f, "ground.radius");
            fix.Colour(ref ground.color, 0f, 0.35f, "ground.color");
            fix.Colour(ref ground.edgeColor, 0f, 0.35f, "ground.edgeColor");
            fix.Number(ref ground.patchiness, 0f, 1f, "ground.patchiness");
            fix.Colour(ref ground.lineColor, 0f, 0.5f, "ground.lineColor");
            fix.Number(ref ground.spacing, 0.5f, 5f, "ground.spacing");
            fix.Number(ref ground.lineWidth, 0.01f, 0.1f, "ground.lineWidth");

            fix.Colour(ref haze.color, 0f, 0.35f, "haze.color");
            fix.Number(ref haze.start, 3f, 60f, "haze.start");
            fix.Number(ref haze.end, haze.start + 1f, 70f, "haze.end");
            fix.Number(ref haze.amount, 0f, 1f, "haze.amount");

            fix.Colour(ref lights.ambient, 0f, 1f, "lights.ambient");
            fix.Colour(ref lights.sun.color, 0f, 1f, "lights.sun.color");
            fix.Number(ref lights.sun.intensity, 0f, 1.5f, "lights.sun.intensity");
            fix.Number(ref lights.sun.bearingDeg, -180f, 180f, "lights.sun.bearingDeg");
            fix.Number(ref lights.sun.elevationDeg, -10f, 90f, "lights.sun.elevationDeg");

            if (lights.points == null) lights.points = new RoomPoint[0];
            if (lights.points.Length > MostPoints) { error = "lights.points has more than " + MostPoints + " lights."; return false; }
            for (int i = 0; i < lights.points.Length; i++)
            {
                if (lights.points[i] == null) { error = "lights.points holds something that is not a light."; return false; }
                if (!lights.points[i].Fix(fix, "lights.points[" + i + "]", out error)) return false;
            }

            if (particles == null) particles = new RoomEmitter[0];
            if (particles.Length > 6) { error = "particles has more than 6 emitters."; return false; }
            int specks = 0;
            float speckCover = 0f;
            for (int i = 0; i < particles.Length; i++)
            {
                if (particles[i] == null) { error = "particles holds something that is not an emitter."; return false; }
                if (!particles[i].Fix(fix, "particles[" + i + "]", out error)) return false;
                specks += particles[i].count;
                speckCover += particles[i].Cover;
            }
            if (specks > MostParticles) { error = "particles: " + specks + " in total is over the cap of " + MostParticles + "."; return false; }
            if (speckCover > MostParticleCover) { error = "particles: they cover too much of the view; use fewer, smaller or further ones."; return false; }

            if (sound == null) sound = new RoomBed[0];
            if (sound.Length > 2) { error = "sound has more than 2 beds."; return false; }
            for (int i = 0; i < sound.Length; i++)
            {
                if (sound[i] == null) { error = "sound holds something that is not a bed."; return false; }
                if (!sound[i].Fix(fix, "sound[" + i + "]", out error)) return false;
            }

            if (geometry.Length > 16) { error = "geometry has more than 16 layers."; return false; }
            int triangles = 0, lit = 0, copies = 0, draws = (ground.type == "none" ? 0 : 1) + particles.Length;
            float glow = 0f;
            var names = new HashSet<string>();
            for (int i = 0; i < geometry.Length; i++)
            {
                RoomLayer layer = geometry[i];
                if (layer == null) { error = "geometry holds something that is not a layer."; return false; }
                if (!layer.Fix(fix, "geometry[" + i + "]", out error)) return false;
                if (!names.Add(layer.name)) { error = "geometry: two layers are named " + layer.name + "."; return false; }
                triangles += layer.Triangles;
                if (layer.shading == "lit") lit += layer.Triangles;
                copies += layer.Copies;
                draws += layer.Triangles > SplitAbove ? 4 : 1;
                glow += layer.Glow;
            }
            if (triangles > MostTriangles) { error = "geometry: " + triangles + " triangles is over the cap of " + MostTriangles + "."; return false; }
            if (lit > MostLitTriangles) { error = "geometry: " + lit + " lit triangles is over the cap of " + MostLitTriangles + "."; return false; }
            if (copies > MostCopies) { error = "geometry: " + copies + " shape copies is over the cap of " + MostCopies + "."; return false; }
            if (glow > MostGlow) { error = "geometry: the glowing layers cover too much of the view."; return false; }
            // The sky's own: backdrop, clouds, stars, shooting star.
            draws += (sky.gradient.Length > 0 || sky.glow.heightDeg > 0f ? 1 : 0) + (sky.clouds.brightness > 0f ? 1 : 0) + 1 + (sky.shooting.enabled ? 1 : 0);
            bool painted = sky.nebula.brightness > 0f;
            draws += (painted ? 6 : 0) + (sky.sun.sizeDeg > 0f ? 1 : 0) + (platform.radius > 0f ? 1 : 0);
            foreach (RoomPlanet planet in sky.planets) draws += planet.rings.outer > 0f ? 2 : 1;
            if (draws > MostDrawCalls) { error = "the room needs " + draws + " draw calls; the cap is " + MostDrawCalls + "."; return false; }
            int stars = sky.stars.count + sky.band.count;
            float cost = (sky.clouds.brightness > 0f ? 5f : 0f) + (painted ? 5f : 0f) + 2f * sky.planets.Length + stars / 1000f + draws + triangles / 2000f + lit / 1000f + specks / 50f + 8f * lights.points.Length;
            if (Mathf.RoundToInt(cost) > Budget) { error = "the room costs " + Mathf.RoundToInt(cost) + " points; the budget is " + Budget + "."; return false; }
            return true;
        }

        static bool GoodId(string id)
        {
            if (string.IsNullOrEmpty(id) || id.Length > 32) return false;
            foreach (char c in id)
                if (!((c >= 'a' && c <= 'z') || (c >= '0' && c <= '9') || c == '-')) return false;
            return true;
        }
    }

    // Applied by the builders to every room colour before it is drawn. Never to
    // terminals, menus or passthrough.
    [Serializable]
    public class RoomGrade
    {
        public float exposure = 1f;
        public float saturation = 1f;
        public float[] tint;

        public void Fix(RoomRead fix)
        {
            fix.Number(ref exposure, 0.5f, 1.5f, "grade.exposure");
            fix.Number(ref saturation, 0f, 1.5f, "grade.saturation");
            fix.Colour(ref tint, 0.5f, 1f, "grade.tint");
        }

        public Color Apply(Color colour)
        {
            Color t = RoomRead.Colour(tint, Color.white);
            if (exposure == 1f && saturation == 1f && t.r == 1f && t.g == 1f && t.b == 1f)
            {
                colour.a = 1f;
                return colour;          // exactly as written, so today's sky stays today's
            }
            float grey = colour.r * 0.2126f + colour.g * 0.7152f + colour.b * 0.0722f;
            return new Color(
                Mathf.Clamp01(Mathf.LerpUnclamped(grey, colour.r, saturation) * exposure * t.r),
                Mathf.Clamp01(Mathf.LerpUnclamped(grey, colour.g, saturation) * exposure * t.g),
                Mathf.Clamp01(Mathf.LerpUnclamped(grey, colour.b, saturation) * exposure * t.b), 1f);
        }
    }

    // A sky painted once by the graphics chip (RoomVista.cs). brightness 0: none.
    [Serializable]
    public class RoomNebula
    {
        public float brightness;
        public float scale = 1.6f;          // how large the clouds are: higher is finer
        public float warp = 0.8f;           // how much they curl
        public float cover = 0.35f;         // how much of the sky has gas, away from the band
        public float dust = 0.6f;           // dark lanes in front of the glow
        public float starDust = 0.5f;       // faint tiny stars painted in with it
        public RoomHue[] colours;           // up to 4, along the scale
        public float bandBearingDeg, bandTiltDeg = 55f, bandWidthDeg = 22f, bandBoost = 0.45f;
        public RoomCore core = new RoomCore();
        public float calmAheadDeg = 40f;    // the cone ahead of the user that is dimmed
        public float calm = 0.6f;           // how much
    }

    [Serializable]
    public class RoomHue
    {
        public float[] color;
    }

    [Serializable]
    public class RoomCore                   // a bright heart in the nebula
    {
        public float bearingDeg = 150f, elevationDeg = 20f, widthDeg = 22f;
        public float strength;
        public float[] color;
    }

    [Serializable]
    public class RoomSkySun                 // sizeDeg 0: none (planets are then lit from behind the user's right)
    {
        public float bearingDeg = 140f, elevationDeg = 25f;
        public float sizeDeg;
        public float glare = 0.6f;
        public float[] color;
    }

    [Serializable]
    public class RoomPlanet
    {
        public string kind = "gas";         // gas | rock
        public float bearingDeg, elevationDeg = 20f;
        public float sizeDeg = 12f;         // how wide it looks
        public float tiltDeg = 18f, rollDeg = 12f;
        public float bands = 9f;
        public float spinDegPerSecond = 0.4f;
        public float[] color, color2, color3, atmosphere;
        public RoomRings rings = new RoomRings();
    }

    [Serializable]
    public class RoomRings                  // in planet radii; outer 0: none
    {
        public float inner = 1.35f, outer;
        public float opacity = 0.8f;
        public float[] color;
    }

    // A sheet of glass under the user that mirrors the nebula. radius 0: none.
    [Serializable]
    public class RoomPlatform
    {
        public float radius;
        public float reflect = 0.6f;
        public float blur = 2f;
        public float spacing = 1f;
        public float lineWidth = 0.012f;
        public float[] color, lineColor;

        public void Fix(RoomRead fix)
        {
            fix.Number(ref radius, 0f, 40f, "platform.radius");
            fix.Number(ref reflect, 0f, 1f, "platform.reflect");
            fix.Number(ref blur, 0f, 6f, "platform.blur");
            fix.Number(ref spacing, 0.25f, 5f, "platform.spacing");
            fix.Number(ref lineWidth, 0.004f, 0.1f, "platform.lineWidth");
            fix.Colour(ref color, 0f, 0.35f, "platform.color");
            fix.Colour(ref lineColor, 0f, 0.5f, "platform.lineColor");
        }
    }

    // How the room comes in when it takes over (RoomArrive.cs).
    [Serializable]
    public class RoomArrival
    {
        public string type = "none";
        public float seconds = 3f;

        public bool Fix(RoomRead fix, out string error)
        {
            error = null;
            if (type == null) type = "none";
            if (type != "none" && type != "fade" && type != "grow" && type != "rise") { error = "arrive.type must be none, fade, grow or rise."; return false; }
            fix.Number(ref seconds, 0.5f, 8f, "arrive.seconds");
            return true;
        }
    }


    [Serializable]
    public class RoomStop          // a colour at a place along a scale
    {
        public float at;
        public float[] color;
    }

    [Serializable]
    public class RoomTint
    {
        public float[] color;
        public float share;
    }

    [Serializable]
    public class RoomSkyRecipe
    {
        public RoomStop[] gradient;
        public float turnDegPerSecond;
        public RoomGlow glow = new RoomGlow();
        public RoomClouds clouds = new RoomClouds();
        public RoomStars stars = new RoomStars();
        public RoomBand band = new RoomBand();
        public RoomBright bright = new RoomBright();
        public RoomShooting shooting = new RoomShooting();
        public RoomNebula nebula = new RoomNebula();
        public RoomSkySun sun = new RoomSkySun();
        public RoomPlanet[] planets;

        // The painted nebula, the sun and the planets (RoomVista.cs).
        bool FixVista(RoomRead fix, out string error)
        {
            error = null;
            if (nebula == null) nebula = new RoomNebula();
            if (nebula.core == null) nebula.core = new RoomCore();
            if (nebula.colours == null) nebula.colours = new RoomHue[0];
            if (sun == null) sun = new RoomSkySun();
            if (planets == null) planets = new RoomPlanet[0];
            if (nebula.colours.Length > 4) { error = "sky.nebula.colours has more than 4 colours."; return false; }
            if (planets.Length > 2) { error = "sky.planets has more than 2 planets."; return false; }

            fix.Number(ref nebula.brightness, 0f, 1.5f, "sky.nebula.brightness");
            fix.Number(ref nebula.scale, 0.5f, 4f, "sky.nebula.scale");
            fix.Number(ref nebula.warp, 0f, 2f, "sky.nebula.warp");
            fix.Number(ref nebula.cover, 0f, 1f, "sky.nebula.cover");
            fix.Number(ref nebula.dust, 0f, 1f, "sky.nebula.dust");
            fix.Number(ref nebula.starDust, 0f, 1f, "sky.nebula.starDust");
            fix.Number(ref nebula.bandBearingDeg, -360f, 360f, "sky.nebula.bandBearingDeg");
            fix.Number(ref nebula.bandTiltDeg, 0f, 90f, "sky.nebula.bandTiltDeg");
            fix.Number(ref nebula.bandWidthDeg, 4f, 60f, "sky.nebula.bandWidthDeg");
            fix.Number(ref nebula.bandBoost, 0f, 1f, "sky.nebula.bandBoost");
            fix.Number(ref nebula.calmAheadDeg, 20f, 80f, "sky.nebula.calmAheadDeg");
            fix.Number(ref nebula.calm, 0f, 1f, "sky.nebula.calm");
            for (int i = 0; i < nebula.colours.Length; i++)
            {
                if (nebula.colours[i] == null) { error = "sky.nebula.colours holds something that is not a colour."; return false; }
                fix.Colour(ref nebula.colours[i].color, 0f, 1f, "sky.nebula.colours.color");
            }
            fix.Number(ref nebula.core.bearingDeg, -360f, 360f, "sky.nebula.core.bearingDeg");
            fix.Number(ref nebula.core.elevationDeg, -90f, 90f, "sky.nebula.core.elevationDeg");
            fix.Number(ref nebula.core.widthDeg, 3f, 80f, "sky.nebula.core.widthDeg");
            fix.Number(ref nebula.core.strength, 0f, 1.5f, "sky.nebula.core.strength");
            fix.Colour(ref nebula.core.color, 0f, 1f, "sky.nebula.core.color");

            fix.Number(ref sun.bearingDeg, -360f, 360f, "sky.sun.bearingDeg");
            fix.Number(ref sun.elevationDeg, -90f, 90f, "sky.sun.elevationDeg");
            fix.Number(ref sun.sizeDeg, 0f, 30f, "sky.sun.sizeDeg");
            fix.Number(ref sun.glare, 0f, 1f, "sky.sun.glare");
            fix.Colour(ref sun.color, 0f, 1f, "sky.sun.color");

            for (int i = 0; i < planets.Length; i++)
            {
                RoomPlanet planet = planets[i];
                string at = "sky.planets[" + i + "]";
                if (planet == null) { error = at + " is not a planet."; return false; }
                if (string.IsNullOrEmpty(planet.kind)) planet.kind = "gas";
                if (planet.kind != "gas" && planet.kind != "rock") { error = at + ".kind must be gas or rock."; return false; }
                if (planet.rings == null) planet.rings = new RoomRings();
                fix.Number(ref planet.bearingDeg, -360f, 360f, at + ".bearingDeg");
                fix.Number(ref planet.elevationDeg, -90f, 90f, at + ".elevationDeg");
                fix.Number(ref planet.sizeDeg, 1f, 45f, at + ".sizeDeg");
                fix.Number(ref planet.tiltDeg, -90f, 90f, at + ".tiltDeg");
                fix.Number(ref planet.rollDeg, -90f, 90f, at + ".rollDeg");
                fix.Number(ref planet.bands, 2f, 24f, at + ".bands");
                fix.Number(ref planet.spinDegPerSecond, 0f, 3f, at + ".spinDegPerSecond");
                fix.Colour(ref planet.color, 0f, 1f, at + ".color");
                fix.Colour(ref planet.color2, 0f, 1f, at + ".color2");
                fix.Colour(ref planet.color3, 0f, 1f, at + ".color3");
                fix.Colour(ref planet.atmosphere, 0f, 1f, at + ".atmosphere");
                fix.Number(ref planet.rings.outer, 0f, 3.5f, at + ".rings.outer");
                fix.Number(ref planet.rings.inner, 1.05f, 3.4f, at + ".rings.inner");
                fix.Number(ref planet.rings.opacity, 0f, 1f, at + ".rings.opacity");
                fix.Colour(ref planet.rings.color, 0f, 1f, at + ".rings.color");
                if (planet.rings.outer > 0f && planet.rings.outer < planet.rings.inner + 0.1f) { error = at + ".rings.outer must be at least 0.1 more than rings.inner."; return false; }
            }
            return true;
        }

        public bool Fix(RoomRead fix, out string error)
        {
            error = null;
            if (!FixVista(fix, out error)) return false;
            if (glow == null) glow = new RoomGlow();
            if (clouds == null) clouds = new RoomClouds();
            if (stars == null) stars = new RoomStars();
            if (band == null) band = new RoomBand();
            if (bright == null) bright = new RoomBright();
            if (shooting == null) shooting = new RoomShooting();

            if (gradient == null) gradient = new RoomStop[0];
            if (gradient.Length > 8) { error = "sky.gradient has more than 8 colours."; return false; }
            for (int i = 0; i < gradient.Length; i++)
            {
                if (gradient[i] == null) { error = "sky.gradient holds something that is not a colour stop."; return false; }
                fix.Number(ref gradient[i].at, -90f, 90f, "sky.gradient.at");
                fix.Colour(ref gradient[i].color, 0f, 1f, "sky.gradient.color");
                if (i > 0 && gradient[i].at <= gradient[i - 1].at) { error = "sky.gradient: each 'at' must be higher than the one before."; return false; }
            }
            fix.Number(ref turnDegPerSecond, 0f, 1f, "sky.turnDegPerSecond");

            fix.Colour(ref glow.color, 0f, 1f, "sky.glow.color");
            fix.Number(ref glow.heightDeg, 0f, 45f, "sky.glow.heightDeg");

            fix.Number(ref clouds.brightness, 0f, 0.3f, "sky.clouds.brightness");
            fix.Number(ref clouds.detail, 0.5f, 5f, "sky.clouds.detail");
            fix.Int(ref clouds.octaves, 1, 5, "sky.clouds.octaves");
            fix.Number(ref clouds.starts, -0.5f, 0.5f, "sky.clouds.starts");
            fix.Number(ref clouds.full, clouds.starts + 0.05f, 0.8f, "sky.clouds.full");
            fix.Number(ref clouds.colourDetail, 0.3f, 4f, "sky.clouds.colourDetail");
            fix.Number(ref clouds.bandBoost, 0f, 0.4f, "sky.clouds.bandBoost");
            fix.Number(ref clouds.thinning, 0f, 0.2f, "sky.clouds.thinning");
            fix.Number(ref clouds.bandWidthDeg, 4f, 60f, "sky.clouds.bandWidthDeg");
            if (clouds.colours == null || clouds.colours.Length == 0)
                clouds.colours = new[] { new RoomStop { at = 0f, color = new[] { 0.20f, 0.34f, 1.00f } } };
            if (clouds.colours.Length > 6) { error = "sky.clouds.colours has more than 6 colours."; return false; }
            for (int i = 0; i < clouds.colours.Length; i++)
            {
                if (clouds.colours[i] == null) { error = "sky.clouds.colours holds something that is not a colour stop."; return false; }
                fix.Number(ref clouds.colours[i].at, -1f, 1f, "sky.clouds.colours.at");
                fix.Colour(ref clouds.colours[i].color, 0f, 1f, "sky.clouds.colours.color");
                if (i > 0 && clouds.colours[i].at <= clouds.colours[i - 1].at) { error = "sky.clouds.colours: each 'at' must be higher than the one before."; return false; }
            }

            fix.Int(ref stars.count, 0, 6000, "sky.stars.count");
            fix.Number(ref stars.sizeMin, 0.04f, 0.3f, "sky.stars.sizeMin");
            fix.Number(ref stars.sizeMax, 0.04f, 0.3f, "sky.stars.sizeMax");
            fix.Number(ref stars.levelMin, 0f, RoomRecipe.StarCeiling, "sky.stars.levelMin");
            fix.Number(ref stars.levelMax, 0f, RoomRecipe.StarCeiling, "sky.stars.levelMax");
            fix.Number(ref stars.sizeFollowsBrightness, 0f, 1f, "sky.stars.sizeFollowsBrightness");
            if (stars.tints == null || stars.tints.Length == 0)
                stars.tints = new[] { new RoomTint { color = new[] { 1f, 1f, 1f }, share = 1f } };
            if (stars.tints.Length > 3) { error = "sky.stars.tints has more than 3 colours."; return false; }
            foreach (RoomTint tint in stars.tints)
            {
                if (tint == null) { error = "sky.stars.tints holds something that is not a tint."; return false; }
                fix.Colour(ref tint.color, 0f, 1f, "sky.stars.tints.color");
                fix.Number(ref tint.share, 0f, 1f, "sky.stars.tints.share");
            }

            fix.Int(ref band.count, 0, 6000, "sky.band.count");
            fix.Number(ref band.sizeMin, 0.04f, 0.3f, "sky.band.sizeMin");
            fix.Number(ref band.sizeMax, 0.04f, 0.3f, "sky.band.sizeMax");
            fix.Number(ref band.levelMin, 0f, RoomRecipe.StarCeiling, "sky.band.levelMin");
            fix.Number(ref band.levelMax, 0f, RoomRecipe.StarCeiling, "sky.band.levelMax");
            fix.Number(ref band.bearingDeg, -180f, 180f, "sky.band.bearingDeg");
            fix.Number(ref band.tiltDeg, 0f, 90f, "sky.band.tiltDeg");
            fix.Number(ref band.spreadDeg, 1f, 30f, "sky.band.spreadDeg");
            fix.Number(ref band.wideShare, 0f, 0.5f, "sky.band.wideShare");
            fix.Number(ref band.wideFactor, 1f, 4f, "sky.band.wideFactor");
            if (stars.count + band.count > RoomRecipe.MostStars)
            {
                error = "sky: stars and band together have more than " + RoomRecipe.MostStars + " stars.";
                return false;
            }

            fix.Int(ref bright.count, 0, 24, "sky.bright.count");
            fix.Number(ref bright.apartDeg, 10f, 60f, "sky.bright.apartDeg");
            fix.Number(ref bright.scaleMin, 0.3f, 2f, "sky.bright.scaleMin");
            fix.Number(ref bright.scaleMax, 0.3f, 2f, "sky.bright.scaleMax");
            fix.Number(ref bright.levelMin, 0f, RoomRecipe.StarCeiling, "sky.bright.levelMin");
            fix.Number(ref bright.levelMax, 0f, RoomRecipe.StarCeiling, "sky.bright.levelMax");

            fix.Number(ref shooting.waitMin, 10f, 600f, "sky.shooting.waitMin");
            fix.Number(ref shooting.waitMax, shooting.waitMin, 600f, "sky.shooting.waitMax");
            fix.Number(ref shooting.seconds, 0.5f, 3f, "sky.shooting.seconds");
            fix.Number(ref shooting.lengthDeg, 1f, 15f, "sky.shooting.lengthDeg");
            fix.Number(ref shooting.travelDeg, 2f, 40f, "sky.shooting.travelDeg");
            fix.Number(ref shooting.width, 0.05f, 0.3f, "sky.shooting.width");
            fix.Number(ref shooting.level, 0f, RoomRecipe.StarCeiling, "sky.shooting.level");
            fix.Number(ref shooting.clearAheadDeg, 30f, 150f, "sky.shooting.clearAheadDeg");
            return true;
        }
    }

    [Serializable]
    public class RoomGlow
    {
        public float[] color;
        public float heightDeg;

        public static readonly Color DefaultColour = new Color(0.034f, 0.045f, 0.072f, 1f);
    }

    [Serializable]
    public class RoomClouds
    {
        public float brightness;
        public float detail = 1.8f;
        public int octaves = 5;
        public float starts;
        public float full = 0.32f;
        public float colourDetail = 1.1f;
        public RoomStop[] colours;
        public float bandBoost;
        public float thinning;
        public float bandWidthDeg = 18f;
    }

    [Serializable]
    public class RoomStars
    {
        public int count;
        public float sizeMin = 0.08f, sizeMax = 0.18f;
        public float levelMin = 0.13f, levelMax = 0.45f;
        public float sizeFollowsBrightness = 0.6f;
        public RoomTint[] tints;
    }

    [Serializable]
    public class RoomBand
    {
        public int count;
        public float sizeMin = 0.065f, sizeMax = 0.12f;
        public float levelMin = 0.08f, levelMax = 0.28f;
        public float bearingDeg;
        public float tiltDeg = 55f;
        public float spreadDeg = 6f;
        public float wideShare = 0.25f;
        public float wideFactor = 2.2f;
    }

    [Serializable]
    public class RoomBright
    {
        public int count;
        public float apartDeg = 35f;
        public float scaleMin = 0.75f, scaleMax = 1.15f;
        public float levelMin = 0.5f, levelMax = 0.66f;
    }

    [Serializable]
    public class RoomShooting
    {
        public bool enabled;
        public float waitMin = 40f, waitMax = 90f;
        public float seconds = 1f;
        public float lengthDeg = 6f;
        public float travelDeg = 14f;
        public float width = 0.14f;
        public float level = 0.62f;
        public float clearAheadDeg = 60f;
    }

    [Serializable]
    public class RoomGround
    {
        public string type = "none";        // none | disc | grid
        public float radius = 30f;
        public float[] color;
        public float[] edgeColor;           // at the rim; left out: the background
        public float patchiness;
        public float[] lineColor;
        public float spacing = 1f;
        public float lineWidth = 0.02f;

        public static readonly Color DefaultColour = new Color(0.03f, 0.03f, 0.035f, 1f);
        public static readonly Color DefaultLine = new Color(0.1f, 0.12f, 0.16f, 1f);
    }

    // Distance fade, baked into colours when the room is built.
    [Serializable]
    public class RoomHaze
    {
        public float[] color;               // left out: the background
        public float start = 20f;
        public float end = 60f;
        public float amount;                // 0 is off
    }

    [Serializable]
    public class RoomSun
    {
        public float[] color;
        public float intensity = 0.9f;
        public float bearingDeg = 150f;
        public float elevationDeg = 50f;
    }

    [Serializable]
    public class RoomLights
    {
        public float[] ambient;
        public RoomSun sun = new RoomSun();
        public RoomPoint[] points;

        public static readonly Color DefaultAmbient = new Color(0.22f, 0.22f, 0.25f, 1f);
        public static readonly Color DefaultSun = new Color(0.9f, 0.93f, 1f, 1f);
    }

    [Serializable]
    public class RoomLayout
    {
        public string type = "single";      // single | grid | ring | scatter
        public float[] center;
        public int[] count;                 // grid
        public float[] spacing;             // grid
        public int number = 12;             // ring, scatter
        public float radius = 8f;           // ring, scatter (outer)
        public float innerRadius;           // scatter
        public float bearingDeg;            // ring: the middle of the arc
        public float arcDeg = 360f;         // ring
        public bool faceCenter = true;      // ring
    }

    [Serializable]
    public class RoomJitter
    {
        public float[] position;
        public float yawDeg;
        public float tiltDeg;
        public float scaleMin = 1f, scaleMax = 1f;
    }

    [Serializable]
    public class RoomMirror
    {
        public string axes = "";            // "", or any of x, y, z
        public float[] at;
        public float dim = 0.6f;
    }

    // A layer's own geometry, as data: points and the triangles between them.
    [Serializable]
    public class RoomOwnMesh
    {
        public float[] vertices;            // x, y, z, x, y, z, ...
        public int[] triangles;             // a, b, c, ...: indices into the vertices
        public float[] colors;              // r, g, b for each vertex, or none
        public bool smooth;                 // shade smoothly across edges instead of in facets
    }

    // A path swept as a round tube or a flat ribbon.
    [Serializable]
    public class RoomTube
    {
        public float[] path;                // x, y, z, ...: 2 to 64 points, smoothed between them
        public float radius = 0.1f;         // round
        public float width = 1f;            // ribbon
        public bool ribbon;
        public int steps = 6;               // smoothing steps between two points of the path
        public bool closed;
        public float taper;                 // 0: the same all along; 1: comes to a point at the end
    }

    // Land from noise: a disc of hills, dunes or mountains.
    [Serializable]
    public class RoomTerrain
    {
        public int resolution = 32;         // rings out from the middle; four times as many spokes
        public int octaves = 4;
        public float scale = 20f;           // metres across a typical hill
        public float ridges;                // 0 rounded hills, 1 sharp ridges
        public int terraces;                // 0 none, else steps like a mesa
        public float bowl;                  // 0 none, 1 low in the middle and high at the rim
        public RoomStop[] colors;           // by height, `at` 0 (lowest) to 1 (highest)
        public float[] cliffColor;          // on the steep parts, or none
    }

    // A pattern baked into a layer's vertex colours.
    [Serializable]
    public class RoomPattern
    {
        public string type = "none";        // none | stripes | checker | noise | rings | gradient
        public float scale = 1f;            // metres for one repeat
        public float[] color, color2;       // left out: the layer's own colour, and that darkened
        public string axis = "y";           // stripes, rings, gradient
    }

    // One shape, copied by a layout and merged into one mesh.
    [Serializable]
    public class RoomLayer
    {
        public string name = "";
        public string shape = "";
        public float[] size;
        public int segments = 8;
        public float thickness = 0.05f;
        public float[] color;
        public float[] color2;
        public string shading = "shaded";   // flat | shaded | lit (shaded, and reached by point lights)
        public string blend = "solid";      // solid | add
        public RoomLayout layout = new RoomLayout();
        public RoomJitter jitter = new RoomJitter();
        public RoomMirror mirror = new RoomMirror();
        public RoomMotion[] motion;
        public RoomOwnMesh mesh = new RoomOwnMesh();
        public RoomTube tube = new RoomTube();
        public RoomTerrain terrain = new RoomTerrain();
        public RoomPattern pattern = new RoomPattern();

        public static readonly Color DefaultColour = new Color(0.2f, 0.2f, 0.22f, 1f);
        static readonly string[] Shapes = { "box", "frame", "cylinder", "cone", "ball", "crystal", "ring", "card", "blade", "tree", "mesh", "tube", "terrain" };
        static readonly string[] Patterns = { "none", "stripes", "checker", "noise", "rings", "gradient" };

        public Vector3 Size => RoomRead.Point(size, shape == "terrain" ? new Vector3(60f, 6f, 60f) : Vector3.one);
        public bool Adds => blend == "add";

        // A shape whose form is in the recipe rather than named.
        public bool IsData => shape == "mesh" || shape == "tube" || shape == "terrain";

        // Drawn from both sides (nothing culled).
        public bool BothSides => shape == "card" || shape == "blade" || shape == "mesh" || (shape == "tube" && tube.ribbon);

        // Half of one copy's size along each axis, about its own centre. For a
        // named shape, half of `size`; for a mesh, tube or terrain, from its data.
        public Vector3 Extent
        {
            get
            {
                Vector3 s = Size;
                switch (shape)
                {
                    case "mesh":
                    {
                        Vector3 most = Vector3.zero;
                        float[] v = mesh.vertices ?? new float[0];
                        for (int i = 0; i + 2 < v.Length; i += 3)
                            most = Vector3.Max(most, new Vector3(Mathf.Abs(v[i]), Mathf.Abs(v[i + 1]), Mathf.Abs(v[i + 2])));
                        return Vector3.Scale(most, s);
                    }
                    case "tube":
                    {
                        Vector3 most = Vector3.zero;
                        foreach (Vector3 p in RoomShape.TubeCurve(tube.path, tube.closed, tube.steps))
                            most = Vector3.Max(most, new Vector3(Mathf.Abs(p.x), Mathf.Abs(p.y), Mathf.Abs(p.z)));
                        float thick = tube.ribbon ? tube.width / 2f : tube.radius;
                        return Vector3.Scale(most, s) + Vector3.one * thick;
                    }
                    case "terrain": return new Vector3(s.x / 2f, s.y, s.z / 2f);
                    default: return s / 2f;
                }
            }
        }

        // The whole size, for the glow's cover.
        public Vector3 Dims => IsData ? Extent * 2f : Size;

        // How many reflections of each copy there are, the copy itself included.
        public int Images => 1 << mirror.axes.Length;

        // Copies and triangles after mirroring.
        public int Copies => PlainCopies * Images;
        public int Triangles => Copies * TrianglesEach;

        public int PlainCopies
        {
            get
            {
                if (layout.type == "grid") return layout.count[0] * layout.count[1] * layout.count[2];
                return layout.type == "single" ? 1 : layout.number;
            }
        }

        // A ball has at least two stacks, or it would have no body.
        public static int BallStacks(int segments) => Mathf.Max(2, segments / 2);

        public int TrianglesEach
        {
            get
            {
                switch (shape)
                {
                    case "mesh": return mesh.triangles == null ? 0 : mesh.triangles.Length / 3;
                    case "tube":
                    {
                        int n = tube.path == null ? 0 : tube.path.Length / 3;
                        if (n < 2) return 0;
                        int quads = (tube.closed ? n : n - 1) * tube.steps;
                        return tube.ribbon ? 2 * quads : 2 * segments * quads + (tube.closed ? 0 : 2 * segments);
                    }
                    case "terrain": return 4 * terrain.resolution * (2 * terrain.resolution - 1);
                    case "box": return 12;
                    case "frame": return 144;
                    case "cylinder": return 4 * segments;
                    case "cone": return 2 * segments;
                    case "ball": return 2 * segments * BallStacks(segments);
                    case "crystal": return 8;
                    case "ring": return 8 * segments;
                    case "card": return 2;
                    case "blade": return 1;
                    case "tree": return 48;
                    default: return 0;
                }
            }
        }

        // How much of the view a glowing layer paints: copies x width x height
        // over the distance squared, the distance never under 3 m.
        public float Glow
        {
            get
            {
                if (!Adds) return 0f;
                Vector3 s = Dims;
                float scale = Mathf.Max(jitter.scaleMin, jitter.scaleMax);
                Vector3 centre = RoomRead.Point(layout.center, Vector3.zero);
                float distance = layout.type == "ring" || layout.type == "scatter" ? layout.radius : centre.magnitude;
                distance = Mathf.Max(3f, distance);
                return Copies * Mathf.Max(s.x, s.z) * scale * s.y * scale / (distance * distance);
            }
        }

        public bool Fix(RoomRead fix, string at, out string error)
        {
            error = null;
            if (string.IsNullOrEmpty(name) || name.Length > 32) { error = at + ".name must be 1 to 32 characters."; return false; }
            if (Array.IndexOf(Shapes, shape) < 0) { error = at + ".shape '" + shape + "' is not a shape."; return false; }
            if (layout == null) layout = new RoomLayout();
            if (jitter == null) jitter = new RoomJitter();
            if (mirror == null) mirror = new RoomMirror();
            if (mesh == null) mesh = new RoomOwnMesh();
            if (tube == null) tube = new RoomTube();
            if (terrain == null) terrain = new RoomTerrain();
            if (pattern == null) pattern = new RoomPattern();

            fix.Point(ref size, 0.01f, shape == "terrain" ? RoomRecipe.TerrainWidest : 40f, at + ".size");
            if (size != null && size[1] > 40f) { fix.Warn(at + ".size height " + size[1] + " is outside 0.01 to 40; using 40"); size[1] = 40f; }
            if (!FixData(fix, at, out error)) return false;
            fix.Int(ref segments, 3, shape == "ring" ? 64 : 16, at + ".segments");
            fix.Number(ref thickness, 0.005f, 1f, at + ".thickness");
            fix.Colour(ref color, 0f, 1f, at + ".color");
            fix.Colour(ref color2, 0f, 1f, at + ".color2");
            if (string.IsNullOrEmpty(shading)) shading = "shaded";
            if (string.IsNullOrEmpty(blend)) blend = "solid";
            if (shading != "flat" && shading != "shaded" && shading != "lit") { error = at + ".shading must be flat, shaded or lit."; return false; }
            if (motion == null) motion = new RoomMotion[0];
            if (motion.Length > 2) { error = at + ".motion has more than 2 entries."; return false; }
            for (int i = 0; i < motion.Length; i++)
            {
                if (motion[i] == null) { error = at + ".motion holds something that is not a motion."; return false; }
                if (!motion[i].Fix(fix, at + ".motion[" + i + "]", out error)) return false;
            }
            if (blend != "solid" && blend != "add") { error = at + ".blend must be solid or add."; return false; }

            if (string.IsNullOrEmpty(layout.type)) layout.type = "single";
            if (layout.type != "single" && layout.type != "grid" && layout.type != "ring" && layout.type != "scatter")
            { error = at + ".layout.type must be single, grid, ring or scatter."; return false; }
            fix.Point(ref layout.center, -60f, 60f, at + ".layout.center");
            if (layout.count == null || layout.count.Length == 0) layout.count = new[] { 1, 1, 1 };
            if (layout.count.Length != 3) { error = at + ".layout.count must be three whole numbers."; return false; }
            for (int i = 0; i < 3; i++) fix.Int(ref layout.count[i], 1, 40, at + ".layout.count");
            fix.Point(ref layout.spacing, 0.1f, 30f, at + ".layout.spacing");
            fix.Int(ref layout.number, 1, 2000, at + ".layout.number");
            fix.Number(ref layout.radius, 3f, 60f, at + ".layout.radius");
            fix.Number(ref layout.innerRadius, 0f, layout.radius, at + ".layout.innerRadius");
            fix.Number(ref layout.bearingDeg, -180f, 180f, at + ".layout.bearingDeg");
            fix.Number(ref layout.arcDeg, 10f, 360f, at + ".layout.arcDeg");

            fix.Point(ref jitter.position, 0f, 5f, at + ".jitter.position");
            fix.Number(ref jitter.yawDeg, 0f, 180f, at + ".jitter.yawDeg");
            fix.Number(ref jitter.tiltDeg, 0f, 30f, at + ".jitter.tiltDeg");
            fix.Number(ref jitter.scaleMin, 0.25f, 4f, at + ".jitter.scaleMin");
            fix.Number(ref jitter.scaleMax, 0.25f, 4f, at + ".jitter.scaleMax");

            if (mirror.axes == null) mirror.axes = "";
            string seen = "";
            foreach (char axis in mirror.axes)
            {
                if ((axis != 'x' && axis != 'y' && axis != 'z') || seen.IndexOf(axis) >= 0)
                { error = at + ".mirror.axes must be made of x, y and z, each at most once."; return false; }
                seen += axis;
            }
            fix.Point(ref mirror.at, -30f, 30f, at + ".mirror.at");
            fix.Number(ref mirror.dim, 0f, 1f, at + ".mirror.dim");

            if (shape == "terrain")
                foreach (RoomMotion m in motion)
                    if (m.Moves) { error = at + ".motion: a terrain cannot drift or rotate; pulse and flicker are fine."; return false; }

            // Nothing may reach further than 60 m from the centre.
            float far = Far;
            if (far > RoomRecipe.Reach) { error = at + ": a copy would be " + Mathf.CeilToInt(far) + " m from the centre; the furthest allowed is 60."; return false; }
            return true;
        }

        // The mesh, tube, terrain and pattern sections. Each data section is
        // checked only for its own shape; a list of numbers that is wrong in any
        // way refuses the recipe (a mesh nudged point by point is not the mesh
        // that was meant).
        bool FixData(RoomRead fix, string at, out string error)
        {
            error = null;
            if (shape == "mesh")
            {
                if (mesh.vertices == null || mesh.vertices.Length == 0 || mesh.triangles == null || mesh.triangles.Length == 0)
                { error = at + ".mesh is missing: vertices and triangles."; return false; }
                if (!Numbers(mesh.vertices, at + ".mesh.vertices", "vertices", RoomRecipe.MeshMostVertices, -RoomRecipe.MeshReach, RoomRecipe.MeshReach, out error)) return false;
                int count = mesh.vertices.Length / 3;
                if (mesh.triangles.Length % 3 != 0) { error = at + ".mesh.triangles has " + mesh.triangles.Length + " numbers; it must be a multiple of 3."; return false; }
                if (mesh.triangles.Length / 3 > RoomRecipe.MeshMostTriangles) { error = at + ".mesh.triangles has " + mesh.triangles.Length / 3 + " triangles; the most is " + RoomRecipe.MeshMostTriangles + "."; return false; }
                for (int i = 0; i < mesh.triangles.Length; i++)
                    if (mesh.triangles[i] < 0 || mesh.triangles[i] >= count) { error = at + ".mesh.triangles[" + i + "] is " + mesh.triangles[i] + ", outside 0 to " + (count - 1) + "."; return false; }
                if (mesh.colors == null) mesh.colors = new float[0];
                if (mesh.colors.Length > 0)
                {
                    if (mesh.colors.Length != mesh.vertices.Length) { error = at + ".mesh.colors must have one colour for each vertex."; return false; }
                    if (!Numbers(mesh.colors, at + ".mesh.colors", "colours", RoomRecipe.MeshMostVertices, 0f, 1f, out error)) return false;
                }
            }
            fix.Number(ref tube.radius, 0.005f, 5f, at + ".tube.radius");
            fix.Number(ref tube.width, 0.01f, 20f, at + ".tube.width");
            fix.Int(ref tube.steps, 1, 16, at + ".tube.steps");
            fix.Number(ref tube.taper, 0f, 1f, at + ".tube.taper");
            if (shape == "tube")
            {
                if (tube.path == null || tube.path.Length == 0) { error = at + ".tube.path is missing."; return false; }
                if (!Numbers(tube.path, at + ".tube.path", "points", RoomRecipe.TubeMostPoints, -RoomRecipe.Reach, RoomRecipe.Reach, out error)) return false;
                if (tube.path.Length / 3 < (tube.closed ? 3 : 2)) { error = at + ".tube.path needs at least " + (tube.closed ? 3 : 2) + " points."; return false; }
            }
            fix.Int(ref terrain.resolution, 8, RoomRecipe.TerrainMostResolution, at + ".terrain.resolution");
            fix.Int(ref terrain.octaves, 1, 6, at + ".terrain.octaves");
            fix.Number(ref terrain.scale, 2f, 100f, at + ".terrain.scale");
            fix.Number(ref terrain.ridges, 0f, 1f, at + ".terrain.ridges");
            fix.Int(ref terrain.terraces, 0, 16, at + ".terrain.terraces");
            fix.Number(ref terrain.bowl, 0f, 1f, at + ".terrain.bowl");
            fix.Colour(ref terrain.cliffColor, 0f, 1f, at + ".terrain.cliffColor");
            if (terrain.colors == null) terrain.colors = new RoomStop[0];
            if (terrain.colors.Length > 6) { error = at + ".terrain.colors has more than 6 colours."; return false; }
            for (int i = 0; i < terrain.colors.Length; i++)
            {
                if (terrain.colors[i] == null) { error = at + ".terrain.colors holds something that is not a colour stop."; return false; }
                fix.Number(ref terrain.colors[i].at, 0f, 1f, at + ".terrain.colors.at");
                fix.Colour(ref terrain.colors[i].color, 0f, 1f, at + ".terrain.colors.color");
                if (i > 0 && terrain.colors[i].at <= terrain.colors[i - 1].at) { error = at + ".terrain.colors: each 'at' must be higher than the one before."; return false; }
            }
            if (string.IsNullOrEmpty(pattern.type)) pattern.type = "none";
            if (Array.IndexOf(Patterns, pattern.type) < 0) { error = at + ".pattern.type must be one of: " + string.Join(", ", Patterns) + "."; return false; }
            if (string.IsNullOrEmpty(pattern.axis)) pattern.axis = "y";
            if (pattern.axis != "x" && pattern.axis != "y" && pattern.axis != "z") { error = at + ".pattern.axis must be x, y or z."; return false; }
            fix.Number(ref pattern.scale, 0.05f, 40f, at + ".pattern.scale");
            fix.Colour(ref pattern.color, 0f, 1f, at + ".pattern.color");
            fix.Colour(ref pattern.color2, 0f, 1f, at + ".pattern.color2");
            return true;
        }

        static bool Numbers(float[] values, string at, string what, int most, float low, float high, out string error)
        {
            error = null;
            if (values.Length % 3 != 0) { error = at + " has " + values.Length + " numbers; it must be a multiple of 3."; return false; }
            if (values.Length / 3 > most) { error = at + " has " + values.Length / 3 + " " + what + "; the most is " + most + "."; return false; }
            for (int i = 0; i < values.Length; i++)
                if (float.IsNaN(values[i]) || float.IsInfinity(values[i]) || values[i] < low || values[i] > high)
                { error = at + "[" + i + "] is " + values[i] + ", outside " + low + " to " + high + "."; return false; }
            return true;
        }

        // The furthest any copy can be from the room's centre, in metres.
        public float Far
        {
            get
            {
                Vector3 centre = RoomRead.Point(layout.center, Vector3.zero);
                Vector3 s = Dims;
                Vector3 e = Extent;
                // A terrain is a disc, not a box: its furthest point is on its rim.
                float reach = shape == "terrain" ? new Vector2(Mathf.Max(e.x, e.z), e.y).magnitude : e.magnitude;
                float half = reach * Mathf.Max(jitter.scaleMin, jitter.scaleMax) + RoomRead.Point(jitter.position, Vector3.zero).magnitude;
                float far;
                if (layout.type == "grid")
                {
                    Vector3 step = RoomRead.Point(layout.spacing, new Vector3(2f, 2f, 2f));
                    var extent = new Vector3((layout.count[0] - 1) * step.x, (layout.count[1] - 1) * step.y, (layout.count[2] - 1) * step.z) * 0.5f;
                    far = new Vector3(Mathf.Abs(centre.x) + extent.x, Mathf.Abs(centre.y) + extent.y, Mathf.Abs(centre.z) + extent.z).magnitude;
                }
                else if (layout.type == "single") far = centre.magnitude;
                else far = new Vector2(new Vector2(centre.x, centre.z).magnitude + layout.radius, Mathf.Abs(centre.y) + s.y).magnitude;
                return far + half;
            }
        }
    }

    // How a whole layer moves or breathes (docs/rooms-plan.md 1.8). The limits
    // are for comfort: slow movement, and never more than three changes a second.
    [Serializable]
    public class RoomMotion
    {
        public string type = "";            // drift | rotate | pulse | flicker
        public float[] axis;                // a direction; left out: up
        public float speed;
        public float amount;
        public float phase;

        public bool Moves => type == "drift" || type == "rotate";

        public bool Fix(RoomRead fix, string at, out string error)
        {
            error = null;
            fix.Point(ref axis, -1f, 1f, at + ".axis");
            fix.Number(ref phase, 0f, 1f, at + ".phase");
            switch (type)
            {
                case "drift": fix.Number(ref speed, 0f, 0.2f, at + ".speed"); fix.Number(ref amount, 0.5f, 20f, at + ".amount"); break;
                case "rotate": fix.Number(ref speed, 0f, 6f, at + ".speed"); break;
                case "pulse": fix.Number(ref speed, 0f, 1f, at + ".speed"); fix.Number(ref amount, 0f, 0.5f, at + ".amount"); break;
                case "flicker": fix.Number(ref speed, 0f, 3f, at + ".speed"); fix.Number(ref amount, 0f, 0.35f, at + ".amount"); break;
                default: error = at + ".type must be drift, rotate, pulse or flicker."; return false;
            }
            if (Moves && RoomRead.Point(axis, Vector3.up).sqrMagnitude < 1e-6f) { error = at + ".axis has no direction."; return false; }
            return true;
        }
    }

    // Where particles live.
    [Serializable]
    public class RoomRegion
    {
        public string shape = "box";        // box | ring | disc
        public float[] center;              // left out: [0, 2, 0]
        public float[] size;                // box; left out: [10, 4, 10]
        public float radius = 8f;           // ring, disc
        public float thickness = 1f;        // ring: its width and height; disc: its height
    }

    // Small lights in the air (docs/rooms-plan.md 1.9). A number left at -1, or a
    // colour or velocity left out, takes the kind's own.
    [Serializable]
    public class RoomEmitter
    {
        public string kind = "";            // ember | firefly | snow | dust
        public int count = 100;
        public float[] color;
        public float size = 0.03f;
        public RoomRegion region = new RoomRegion();
        public float[] velocity;
        public float wander = -1f;
        public float lifeMin = 4f, lifeMax = 8f;
        public float twinkle = -1f;

        public Color Colour => RoomRead.Colour(color,
            kind == "ember" ? new Color(1f, 0.45f, 0.1f) : kind == "firefly" ? new Color(0.75f, 0.9f, 0.35f)
            : kind == "snow" ? new Color(0.8f, 0.85f, 0.9f) : new Color(0.4f, 0.38f, 0.35f));
        public Vector3 Velocity => RoomRead.Point(velocity,
            kind == "ember" ? new Vector3(0f, 0.5f, 0f) : kind == "snow" ? new Vector3(0f, -0.3f, 0f)
            : kind == "dust" ? new Vector3(0.03f, 0.01f, 0f) : Vector3.zero);
        public float Wander => wander >= 0f ? wander : kind == "firefly" ? 0.4f : kind == "snow" ? 0.15f : 0.1f;
        public float Twinkle => twinkle >= 0f ? twinkle : kind == "ember" ? 0.5f : kind == "firefly" ? 0.9f : kind == "snow" ? 0f : 0.2f;
        public Vector3 Centre => RoomRead.Point(region.center, new Vector3(0f, 2f, 0f));
        public Vector3 BoxSize => RoomRead.Point(region.size, new Vector3(10f, 4f, 10f));

        // How much of the view its glow paints: count x size squared over the
        // distance squared; the distance is the ring's or disc's radius, or how
        // far the box's middle is, and never under 3 m.
        public float Cover
        {
            get
            {
                float distance = Mathf.Max(3f, region.shape == "box" ? Centre.magnitude : region.radius);
                return count * size * size / (distance * distance);
            }
        }

        public bool Fix(RoomRead fix, string at, out string error)
        {
            error = null;
            if (kind != "ember" && kind != "firefly" && kind != "snow" && kind != "dust") { error = at + ".kind must be ember, firefly, snow or dust."; return false; }
            if (region == null) region = new RoomRegion();
            fix.Int(ref count, 0, 800, at + ".count");
            fix.Colour(ref color, 0f, 1f, at + ".color");
            fix.Number(ref size, 0.005f, 0.15f, at + ".size");
            fix.Point(ref velocity, -1f, 1f, at + ".velocity");
            if (wander >= 0f) fix.Number(ref wander, 0f, 0.5f, at + ".wander");
            fix.Number(ref lifeMin, 1f, 30f, at + ".lifeMin");
            fix.Number(ref lifeMax, lifeMin, 30f, at + ".lifeMax");
            if (twinkle >= 0f) fix.Number(ref twinkle, 0f, 1f, at + ".twinkle");
            if (string.IsNullOrEmpty(region.shape)) region.shape = "box";
            if (region.shape != "box" && region.shape != "ring" && region.shape != "disc") { error = at + ".region.shape must be box, ring or disc."; return false; }
            fix.Point(ref region.center, -30f, 30f, at + ".region.center");
            fix.Point(ref region.size, 0.5f, 40f, at + ".region.size");
            fix.Number(ref region.radius, 1f, 30f, at + ".region.radius");
            fix.Number(ref region.thickness, 0.1f, 5f, at + ".region.thickness");
            return true;
        }
    }

    // A point light. It only reaches layers whose shading is `lit`.
    [Serializable]
    public class RoomPoint
    {
        public float[] position;
        public float[] color;
        public float intensity = 1f;
        public float range = 6f;
        public float flicker;
        public float speed = 2f;

        public bool Fix(RoomRead fix, string at, out string error)
        {
            error = null;
            if (position == null || position.Length != 3) { error = at + ".position is missing: [x, y, z]."; return false; }
            fix.Point(ref position, -30f, 30f, at + ".position");
            fix.Colour(ref color, 0f, 1f, at + ".color");
            fix.Number(ref intensity, 0f, 3f, at + ".intensity");
            fix.Number(ref range, 0.5f, 15f, at + ".range");
            fix.Number(ref flicker, 0f, 0.35f, at + ".flicker");
            fix.Number(ref speed, 0f, 3f, at + ".speed");
            return true;
        }
    }

    // A bed of sound, made in code. No audio files travel.
    [Serializable]
    public class RoomBed
    {
        public string bed = "";             // wind | fire | crickets | rain | stream | hum | chimes
        public float volume = 0.25f;

        public static readonly string[] Beds = { "wind", "fire", "crickets", "rain", "stream", "hum", "chimes" };

        public bool Fix(RoomRead fix, string at, out string error)
        {
            error = null;
            if (Array.IndexOf(Beds, bed) < 0) { error = at + ".bed must be one of: " + string.Join(", ", Beds) + "."; return false; }
            fix.Number(ref volume, 0f, 0.5f, at + ".volume");
            return true;
        }
    }

    // Puts numbers inside their ranges and keeps a note of each one it moved.
    public class RoomRead
    {
        readonly List<string> warnings;
        public RoomRead(List<string> warnings) { this.warnings = warnings; }

        public void Warn(string text) { if (warnings.Count < 40) warnings.Add(text); }

        public void Number(ref float value, float low, float high, string name)
        {
            if (float.IsNaN(value) || float.IsInfinity(value)) { value = low; Warn(name + " was not a number; set to " + low); return; }
            if (value >= low && value <= high) return;
            float kept = Mathf.Clamp(value, low, high);
            Warn(name + " " + value + " is outside " + low + " to " + high + "; using " + kept);
            value = kept;
        }

        public void Int(ref int value, int low, int high, string name)
        {
            if (value >= low && value <= high) return;
            int kept = Mathf.Clamp(value, low, high);
            Warn(name + " " + value + " is outside " + low + " to " + high + "; using " + kept);
            value = kept;
        }

        // A colour is three numbers. Left out (null or empty) stays left out, and
        // whoever draws it uses the default.
        public void Colour(ref float[] colour, float low, float high, string name)
        {
            if (colour == null || colour.Length == 0) { colour = null; return; }
            if (colour.Length != 3) { Warn(name + " must be [r, g, b]; ignored"); colour = null; return; }
            for (int i = 0; i < 3; i++) Number(ref colour[i], low, high, name);
        }

        // A point or a size is three numbers too.
        public void Point(ref float[] point, float low, float high, string name) => Colour(ref point, low, high, name);

        public static Vector3 Point(float[] point, Vector3 fallback) =>
            point != null && point.Length == 3 ? new Vector3(point[0], point[1], point[2]) : fallback;

        public static Color Colour(float[] colour, Color fallback) =>
            colour != null && colour.Length == 3 ? new Color(colour[0], colour[1], colour[2], 1f) : fallback;
    }
}
