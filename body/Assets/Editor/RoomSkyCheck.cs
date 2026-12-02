using System;
using System.Collections;
using System.Collections.Generic;
using System.IO;
using System.Reflection;
using UnityEditor;
using UnityEngine;

namespace Nthplace.EditorTools
{
    // Checks that the sky built from Resources/Rooms/nebula.json and stars.json is
    // the sky VoidSky.cs drew before rooms: the same stars, glow, shooting star
    // and cloud picture, number for number. Also checks that a recipe with fields
    // left out gets the format's defaults.
    //
    // Menu: Nthplace > Check the recipe sky. Command line (editor closed):
    //   Unity.exe -batchmode -projectPath body -buildTarget Android
    //     -executeMethod Nthplace.EditorTools.RoomSkyCheck.Run -logFile body/Logs/sky-check.log
    // It exits with 0 when everything matches and 1 when anything does not.
    public static class RoomSkyCheck
    {
        const float Close = 0.0005f;    // metres at 70 m, or parts of a texture: far below anything visible

        [MenuItem("Nthplace/Check the recipe sky")]
        public static void Run()
        {
            var problems = new List<string>();
            try { Check(problems); CheckShapes(problems); CheckLife(problems); CheckData(problems); }
            catch (Exception e) { problems.Add("the check itself failed: " + e); }
            foreach (string problem in problems) Debug.LogError("[Nthplace] sky check: " + problem);
            Debug.Log(problems.Count == 0 ? "[Nthplace] sky check: PASS" : "[Nthplace] sky check: FAIL (" + problems.Count + ")");
            if (Application.isBatchMode) EditorApplication.Exit(problems.Count == 0 ? 0 : 1);
        }

        static void Check(List<string> problems)
        {
            RoomRecipe nebula = Load("nebula", problems);
            RoomRecipe stars = Load("stars", problems);
            if (nebula == null || stars == null) return;
            if (nebula.warnings.Count + stars.warnings.Count > 0) problems.Add("a built-in recipe has numbers outside their ranges");

            // Left-out fields take the defaults.
            RoomRecipe bare = RoomRecipe.Read("{\"format\":1,\"id\":\"bare\",\"name\":\"Bare\"}", out string error);
            if (bare == null) problems.Add("a recipe with only format, id and name was refused: " + error);
            else
            {
                Expect(problems, "default seed", bare.seed, 4477);
                Expect(problems, "default keepClear", bare.keepClear, 3.5f);
                Expect(problems, "default clouds.octaves", bare.sky.clouds.octaves, 5);
                Expect(problems, "default clouds.brightness", bare.sky.clouds.brightness, 0f);
                Expect(problems, "default stars.count", bare.sky.stars.count, 0);
                Expect(problems, "default stars.sizeMin", bare.sky.stars.sizeMin, 0.08f);
                Expect(problems, "default band.tiltDeg", bare.sky.band.tiltDeg, 55f);
                Expect(problems, "default bright.apartDeg", bare.sky.bright.apartDeg, 35f);
                Expect(problems, "default shooting.waitMax", bare.sky.shooting.waitMax, 90f);
                Expect(problems, "default grade.exposure", bare.grade.exposure, 1f);
                if (bare.sky.shooting.enabled) problems.Add("shooting stars are on by default");
                if (bare.warnings.Count > 0) problems.Add("a bare recipe gave warnings: " + string.Join("; ", bare.warnings));
                Color b = bare.Background;
                if (b != RoomRecipe.DefaultBackground) problems.Add("default background is " + b);
            }
            // Refused, not guessed at.
            if (RoomRecipe.Read("{\"format\":2,\"id\":\"x\",\"name\":\"X\"}", out _) != null) problems.Add("format 2 was accepted");
            if (RoomRecipe.Read("{\"format\":1,\"id\":\"Bad Id\",\"name\":\"X\"}", out _) != null) problems.Add("a bad id was accepted");
            if (RoomRecipe.Read("not json", out _) != null) problems.Add("text that is not JSON was accepted");
            RoomRecipe wild = RoomRecipe.Read("{\"format\":1,\"id\":\"w\",\"name\":\"W\",\"sky\":{\"clouds\":{\"brightness\":9},\"stars\":{\"count\":999999}}}", out _);
            if (wild == null) problems.Add("out-of-range numbers refused the recipe instead of being clamped");
            else
            {
                Expect(problems, "clamped clouds.brightness", wild.sky.clouds.brightness, 0.3f);
                Expect(problems, "clamped stars.count", wild.sky.stars.count, 6000);
                if (wild.warnings.Count != 2) problems.Add("expected 2 warnings for 2 clamped numbers, got " + wild.warnings.Count);
            }

            // The sky as VoidSky made it.
            var oldMeshes = new Dictionary<string, RoomSky.MeshData>();
            Color32[] oldClouds = null;
            VoidSky.OnMesh = (name, v, uv, t) => oldMeshes[name] = new RoomSky.MeshData { vertices = v, uvs = uv, triangles = t };
            VoidSky.OnCloudPixels = pixels => oldClouds = (Color32[])pixels.Clone();
            GameObject holder = null;
            try
            {
                const BindingFlags hidden = BindingFlags.NonPublic | BindingFlags.Static | BindingFlags.Instance;
                foreach (string maker in new[] { "MakeStarMesh", "MakeGlowMesh", "MakeStreakMesh" })
                    typeof(VoidSky).GetMethod(maker, hidden).Invoke(null, null);
                holder = new GameObject("Old sky (check)");
                var old = holder.AddComponent<VoidSky>();
                Shader shader = Shader.Find("Universal Render Pipeline/Unlit");
                var steps = (IEnumerator)typeof(VoidSky).GetMethod("BuildClouds", hidden)
                    .Invoke(old, new object[] { shader, (Color)RoomRecipe.DefaultBackground });
                while (oldClouds == null && steps.MoveNext()) { }
            }
            finally
            {
                VoidSky.OnMesh = null;
                VoidSky.OnCloudPixels = null;
                if (holder != null) UnityEngine.Object.DestroyImmediate(holder);
            }

            Same(problems, "stars (nebula.json)", oldMeshes, "Void Stars", RoomSky.StarData(nebula));
            Same(problems, "stars (stars.json)", oldMeshes, "Void Stars", RoomSky.StarData(stars));
            Same(problems, "glow (stars.json)", oldMeshes, "Void Glow", RoomSky.GlowData(stars));
            Same(problems, "shooting star (nebula.json)", oldMeshes, "Void Streak", RoomSky.StreakData(nebula));
            Same(problems, "shooting star (stars.json)", oldMeshes, "Void Streak", RoomSky.StreakData(stars));

            var pixelsNow = new Color32[RoomSky.CloudWidth * RoomSky.CloudHeight];
            IEnumerator fill = RoomSky.CloudPixels(nebula, pixelsNow, float.MaxValue);
            while (fill.MoveNext()) { }
            if (oldClouds == null) problems.Add("the old clouds were never made");
            else if (oldClouds.Length != pixelsNow.Length) problems.Add("the cloud pictures differ in size");
            else
            {
                int different = 0, lit = 0;
                for (int i = 0; i < pixelsNow.Length; i++)
                {
                    Color32 a = oldClouds[i], b = pixelsNow[i];
                    if (a.r != b.r || a.g != b.g || a.b != b.b || a.a != b.a) different++;
                    if (b.r > 8 || b.g > 8 || b.b > 8) lit++;
                }
                Debug.Log("[Nthplace] sky check: clouds " + pixelsNow.Length + " texels, " + different + " differ, " + lit + " are cloud");
                if (different > 0) problems.Add("clouds: " + different + " texels differ from the old sky");
                if (lit < pixelsNow.Length / 20) problems.Add("clouds: almost nothing was drawn");
            }
        }

        // Ground and shapes: every shape has the number of triangles the caps
        // count, a layer builds what its recipe says, and nothing is made inside
        // the column the user sits in or beyond the room's reach.
        static void CheckShapes(List<string> problems)
        {
            foreach (string name in new[] { "box", "frame", "cylinder", "cone", "ball", "crystal", "ring", "card", "blade", "tree" })
                foreach (int segments in new[] { 3, 8, 16 })
                {
                    var layer = new RoomLayer { name = name, shape = name, segments = segments, size = new[] { 1f, 2f, 1.5f } };
                    RoomShape shape = RoomShape.Make(layer);
                    if (shape.Triangles != layer.TrianglesEach)
                        problems.Add(name + " with " + segments + " segments made " + shape.Triangles + " triangles, the caps count " + layer.TrianglesEach);
                    if (shape.points.Count != shape.Triangles * 3 || shape.tones.Count != shape.Triangles)
                        problems.Add(name + ": points, normals and tones do not line up");
                    foreach (Vector3 p in shape.points)
                        if (Mathf.Abs(p.x) > 0.5f + 0.06f || Mathf.Abs(p.y) > 1f + 0.06f || Mathf.Abs(p.z) > 0.75f + 0.06f)
                        { problems.Add(name + ": a point at " + p + " is outside its size"); break; }
                    // Every face looks away from the middle (closed shapes only).
                    if (name == "box" || name == "cylinder" || name == "cone" || name == "ball" || name == "crystal")
                        for (int t = 0; t < shape.Triangles; t++)
                        {
                            Vector3 centre = (shape.points[t * 3] + shape.points[t * 3 + 1] + shape.points[t * 3 + 2]) / 3f;
                            if (Vector3.Dot(shape.normals[t], centre) < -1e-4f) { problems.Add(name + ": a face looks inwards"); break; }
                        }
                }

            RoomRecipe lattice = Load("silver-lattice", problems);
            if (lattice == null) return;
            if (lattice.warnings.Count > 0) problems.Add("silver-lattice has numbers outside their ranges: " + string.Join("; ", lattice.warnings));
            RoomLayer rails = lattice.geometry[2], frames = lattice.geometry[0];
            // Fields left out of a layer in a list take the defaults too.
            if (!rails.layout.faceCenter || rails.jitter.scaleMax != 1f || frames.mirror.dim != 0.6f || frames.mirror.axes != "" || lattice.geometry[1].shading != "shaded" || frames.layout.number != 12)
                problems.Add("a layer's left-out fields did not take the defaults");
            Expect(problems, "lattice frames copies", frames.Copies, 245);
            Expect(problems, "lattice rails copies (mirrored twice)", rails.Copies, 8);

            int triangles = 0, draws = 0;
            foreach (RoomLayer layer in lattice.geometry)
            {
                List<RoomMeshData> meshes = RoomBody.Layer(lattice, layer, out int leftOut);
                int made = 0;
                foreach (RoomMeshData mesh in meshes)
                {
                    made += mesh.points.Count / 3;
                    if (mesh.points.Count != mesh.colours.Count) problems.Add(layer.name + ": points and colours do not line up");
                    foreach (Vector3 p in mesh.points)
                    {
                        if (p.magnitude > RoomRecipe.Reach) { problems.Add(layer.name + ": a point is " + p.magnitude + " m out"); break; }
                        if (new Vector2(p.x, p.z).magnitude < lattice.keepClear - 0.01f && p.y > -0.5f && p.y < 3.5f)
                        { problems.Add(layer.name + ": a point at " + p + " is inside the clear space"); break; }
                    }
                }
                int expected = layer.Triangles - leftOut * layer.TrianglesEach;
                if (made != expected) problems.Add(layer.name + ": made " + made + " triangles, expected " + expected);
                if (meshes.Count != (layer.Triangles > RoomRecipe.SplitAbove ? 4 : 1)) problems.Add(layer.name + ": wrong number of meshes");
                Debug.Log("[Nthplace] sky check: lattice layer " + layer.name + ": " + made + " triangles in " + meshes.Count + " meshes, " + leftOut + " copies left out");
                triangles += made;
                draws += meshes.Count;
                // The same recipe gives the same layer.
                List<RoomMeshData> again = RoomBody.Layer(lattice, layer, out _);
                if (again[0].points.Count != meshes[0].points.Count || (again[0].points.Count > 0 && again[0].points[again[0].points.Count - 1] != meshes[0].points[meshes[0].points.Count - 1]))
                    problems.Add(layer.name + ": built twice, it came out differently");
            }
            if (triangles < 30000) problems.Add("the lattice came out nearly empty: " + triangles + " triangles");

            // Haze: far things take the haze's colour, a glow fades to nothing.
            var haze = new RoomBody.Haze(lattice);
            Color32 far = haze.At(Color.white, new Vector3(0f, 0f, 40f), false), near = haze.At(Color.white, new Vector3(0f, 0f, 2f), false);
            Color32 glow = haze.At(Color.white, new Vector3(0f, 0f, 40f), true);
            if (near.r != 255 || far.r > 4 || glow.r != 0) problems.Add("haze: near " + near + ", far " + far + ", far glow " + glow);

            // The ground: a disc and a grid, both inside their radius, facing up.
            foreach (string type in new[] { "disc", "grid" })
            {
                RoomRecipe room = RoomRecipe.Read("{\"format\":1,\"id\":\"g\",\"name\":\"G\",\"ground\":{\"type\":\"" + type + "\",\"radius\":12,\"patchiness\":0.5}}", out string error);
                if (room == null) { problems.Add("ground " + type + " refused: " + error); continue; }
                RoomMeshData ground = RoomFloor.Make(room);
                if (ground.points.Count < 300) problems.Add("ground " + type + ": only " + ground.points.Count + " points");
                foreach (Vector3 p in ground.points)
                    if (p.magnitude > 12.01f || Mathf.Abs(p.y) > 0.01f) { problems.Add("ground " + type + ": a point at " + p); break; }
                if (type == "disc")
                    for (int i = 0; i < ground.points.Count; i += 3)
                        if (Vector3.Cross(ground.points[i + 1] - ground.points[i], ground.points[i + 2] - ground.points[i]).y < -1e-6f)
                        { problems.Add("ground disc: a triangle faces down"); break; }
            }

            // Caps are refused, not trimmed.
            string big = "{\"format\":1,\"id\":\"b\",\"name\":\"B\",\"geometry\":[{\"name\":\"a\",\"shape\":\"frame\",\"layout\":{\"type\":\"grid\",\"center\":[0,2,0],\"count\":[12,6,12],\"spacing\":[4,4,4]}}]}";
            if (RoomRecipe.Read(big, out string why) != null || !why.Contains("triangles")) problems.Add("a layer over the triangle cap was accepted (" + why + ")");
            string wide = "{\"format\":1,\"id\":\"b\",\"name\":\"B\",\"geometry\":[{\"name\":\"a\",\"shape\":\"box\",\"layout\":{\"center\":[59,0,30]}}]}";
            if (RoomRecipe.Read(wide, out why) != null) problems.Add("a copy past 60 m was accepted");
            string twice = "{\"format\":1,\"id\":\"b\",\"name\":\"B\",\"geometry\":[{\"name\":\"a\",\"shape\":\"box\"},{\"name\":\"a\",\"shape\":\"box\"}]}";
            if (RoomRecipe.Read(twice, out why) != null) problems.Add("two layers with one name were accepted");
            if (RoomRecipe.Read("{\"format\":1,\"id\":\"b\",\"name\":\"B\",\"geometry\":[{\"name\":\"a\",\"shape\":\"statue\"}]}", out why) != null) problems.Add("an unknown shape was accepted");
        }

        // Motion, lit layers, particles and sound.
        static void CheckLife(List<string> problems)
        {
            RoomRecipe ember = Load("ember-ring", problems), grove = Load("dusk-grove", problems), lattice = Load("silver-lattice", problems);
            if (ember == null || grove == null || lattice == null) return;
            foreach (RoomRecipe room in new[] { ember, grove, lattice })
                if (room.warnings.Count > 0) problems.Add(room.id + " has numbers outside their ranges: " + string.Join("; ", room.warnings));

            // Left-out fields of an emitter, a light and a motion take the defaults.
            RoomEmitter embers = ember.particles[0];
            if (embers.Wander != 0.1f || embers.Twinkle != 0.5f || embers.Velocity != new Vector3(0f, 0.5f, 0f) || embers.Colour != new Color(1f, 0.45f, 0.1f))
                problems.Add("an emitter did not take its kind's ways");
            if (ember.lights.points.Length != 2 || ember.lights.points[0].speed != 2f || ember.lights.points[1].speed != 2.6f) problems.Add("point lights were not read as written");
            if (ember.geometry[0].motion.Length != 1 || ember.geometry[0].motion[0].type != "flicker" || ember.geometry[2].motion.Length != 0) problems.Add("motion was not read as written");
            if (lattice.geometry[1].motion[0].amount != 0.4f || RoomRead.Point(lattice.geometry[1].motion[0].axis, Vector3.up) != Vector3.up) problems.Add("the lattice's pulse was not read as written");

            // A lit layer carries, for each point, a normal and the colour a light can light.
            List<RoomMeshData> stones = RoomBody.Layer(ember, ember.geometry[2], out _);
            if (!stones[0].Lit || stones[0].normals.Count != stones[0].points.Count || stones[0].albedo.Count != stones[0].points.Count)
                problems.Add("the lit stones do not carry a normal and a colour for every point");
            else
                foreach (Vector3 normal in stones[0].normals)
                    if (Mathf.Abs(normal.magnitude - 1f) > 0.01f) { problems.Add("a lit normal is not of length 1"); break; }
            if (RoomBody.Layer(ember, ember.geometry[0], out _)[0].Lit) problems.Add("a glowing layer came out lit");
            RoomMeshData ground = RoomFloor.Make(ember);
            if (!ground.Lit || ground.albedo.Count != ground.points.Count) problems.Add("the ground under point lights is not lit");
            if (RoomFloor.Make(grove).Lit) problems.Add("a ground with no point lights came out lit");

            // Particles: every one inside what its region and its drift allow, never brighter than 1, most of them showing.
            foreach (RoomRecipe room in new[] { ember, grove, lattice })
                for (int e = 0; e < room.particles.Length; e++)
                {
                    RoomEmitter emitter = room.particles[e];
                    float reach = (emitter.region.shape == "box" ? emitter.BoxSize.magnitude / 2f : emitter.region.radius + emitter.region.thickness)
                        + emitter.Velocity.magnitude * emitter.lifeMax + emitter.Wander * 1.6f;
                    int showing = 0;
                    foreach (float time in new[] { 0f, 3.7f, 61.2f })
                    {
                        var places = new List<Vector3>();
                        var levels = new List<float>();
                        RoomParticles.Sample(room, e, time, places, levels);
                        if (places.Count != emitter.count) problems.Add(room.id + " emitter " + e + ": " + places.Count + " particles, expected " + emitter.count);
                        for (int i = 0; i < places.Count; i++)
                        {
                            if ((places[i] - emitter.Centre).magnitude > reach) { problems.Add(room.id + " " + emitter.kind + ": a particle is " + (places[i] - emitter.Centre).magnitude + " m from its region"); break; }
                            if (levels[i] < 0f || levels[i] > 1f || float.IsNaN(levels[i])) { problems.Add(room.id + " " + emitter.kind + ": a brightness of " + levels[i]); break; }
                            if (levels[i] > 0.05f) showing++;
                        }
                        // The same moment twice is the same air.
                        var again = new List<Vector3>();
                        RoomParticles.Sample(room, e, time, again, new List<float>());
                        if (again.Count > 0 && again[again.Count - 1] != places[places.Count - 1]) problems.Add(room.id + " " + emitter.kind + ": the same moment came out differently");
                    }
                    Debug.Log("[Nthplace] sky check: " + room.id + " " + emitter.kind + ": " + showing / 3 + " of " + emitter.count + " showing at a time");
                    if (showing < emitter.count) problems.Add(room.id + " " + emitter.kind + ": hardly any particle shows");
                }

            // Sound: every bed is eight seconds, not silent, not clipped, joins itself, and is the same twice.
            foreach (string bed in RoomBed.Beds)
            {
                float[] samples = RoomSound.Bed(bed, 4477);
                float peak = 0f, biggestStep = 0f;
                double squares = 0.0;
                bool bad = false;
                for (int i = 0; i < samples.Length; i++)
                {
                    float s = samples[i];
                    if (float.IsNaN(s) || float.IsInfinity(s)) bad = true;
                    peak = Mathf.Max(peak, Mathf.Abs(s));
                    squares += s * s;
                    biggestStep = Mathf.Max(biggestStep, Mathf.Abs(s - samples[(i + 1) % samples.Length]));
                }
                float loudness = Mathf.Sqrt((float)(squares / samples.Length));
                float join = Mathf.Abs(samples[samples.Length - 1] - samples[0]);
                Debug.Log(string.Format(System.Globalization.CultureInfo.InvariantCulture,
                    "[Nthplace] sky check: bed {0}: {1} samples, loudness {2:0.000}, peak {3:0.00}, the join steps {4:0.000} (largest step anywhere {5:0.000})",
                    bed, samples.Length, loudness, peak, join, biggestStep));
                if (bad) problems.Add("bed " + bed + " has a sample that is not a number");
                if (samples.Length != 8 * 22050) problems.Add("bed " + bed + " is not eight seconds");
                if (loudness < 0.02f) problems.Add("bed " + bed + " is nearly silent");
                if (peak > 0.91f) problems.Add("bed " + bed + " clips");
                if (join > biggestStep * 0.9f + 0.02f) problems.Add("bed " + bed + " clicks where it joins itself");
                float[] again = RoomSound.Bed(bed, 4477);
                if (again[1234] != samples[1234] || again[again.Length - 1] != samples[samples.Length - 1]) problems.Add("bed " + bed + " came out differently the second time");
            }

            // A moving layer: no copy is left where the motion could carry it into the clear space.
            string turning = "{\"format\":1,\"id\":\"t\",\"name\":\"T\",\"keepClear\":4,\"geometry\":[{\"name\":\"orbit\",\"shape\":\"box\",\"layout\":{\"type\":\"ring\",\"number\":24,\"radius\":5,\"center\":[3,0,0]},\"motion\":[{\"type\":\"rotate\",\"speed\":3}]}]}";
            RoomRecipe turn = RoomRecipe.Read(turning, out string error);
            if (turn == null) problems.Add("a turning layer was refused: " + error);
            else
            {
                // It turns about an upright line 3 m to the right: each copy keeps its
                // distance from that line, so only the ones whose circle misses the
                // clear space may stay. Their circle has radius 5; the nearest it comes
                // to the user is 2 m. So every copy must be left out.
                RoomBody.Layer(turn, turn.geometry[0], out int leftOut);
                if (leftOut != 24) problems.Add("a ring turning through the clear space kept " + (24 - leftOut) + " copies");
            }
            string sliding = "{\"format\":1,\"id\":\"s\",\"name\":\"S\",\"keepClear\":4,\"geometry\":[{\"name\":\"slide\",\"shape\":\"box\",\"layout\":{\"type\":\"grid\",\"center\":[0,1,0],\"count\":[9,1,1],\"spacing\":[2,2,2]},\"motion\":[{\"type\":\"drift\",\"axis\":[1,0,0],\"speed\":0.1,\"amount\":2}]}]}";
            RoomRecipe slide = RoomRecipe.Read(sliding, out error);
            if (slide == null) problems.Add("a sliding layer was refused: " + error);
            else
            {
                // Boxes at x = -8 to 8, sliding up to 2 m: every one that could come
                // within 4 m is left out, which is all but the two at x = -8 and 8.
                List<RoomMeshData> made = RoomBody.Layer(slide, slide.geometry[0], out int leftOut);
                foreach (Vector3 p in made[0].points)
                    if (Mathf.Abs(p.x) < 4f + 2f - 0.01f) { problems.Add("a sliding box at x = " + p.x + " could slide into the clear space"); break; }
                if (leftOut != 7) problems.Add("the sliding row left out " + leftOut + " boxes, expected 7");
            }
            if (RoomRecipe.Read(turning.Replace("\"rotate\"", "\"spin\""), out error) != null) problems.Add("an unknown motion was accepted");
            if (RoomRecipe.Read("{\"format\":1,\"id\":\"p\",\"name\":\"P\",\"particles\":[{\"kind\":\"dust\",\"count\":800},{\"kind\":\"dust\",\"count\":800}]}", out error) != null) problems.Add("1600 particles were accepted");
            if (RoomRecipe.Read("{\"format\":1,\"id\":\"p\",\"name\":\"P\",\"sound\":[{\"bed\":\"song\"}]}", out error) != null) problems.Add("an unknown sound bed was accepted");
        }

        // The shapes given as data (mesh, tube, terrain) and patterns: each makes
        // the triangles the caps count, stays inside the size the caps measure,
        // keeps out of the user's column, and comes out the same twice.
        static void CheckData(List<string> problems)
        {
            const string Head = "{\"format\":1,\"id\":\"d\",\"name\":\"D\",\"geometry\":[";
            string box = "{\"vertices\":[-1,0,-1, 1,0,-1, 1,0,1, -1,0,1, -1,2,-1, 1,2,-1, 1,2,1, -1,2,1],\"triangles\":[0,2,1, 0,3,2, 4,5,6, 4,6,7, 0,1,5, 0,5,4, 1,2,6, 1,6,5, 2,3,7, 2,7,6, 3,0,4, 3,4,7]";
            var good = new[]
            {
                "{\"name\":\"m\",\"shape\":\"mesh\",\"mesh\":" + box + "},\"layout\":{\"type\":\"ring\",\"number\":8,\"radius\":7}}",
                "{\"name\":\"ms\",\"shape\":\"mesh\",\"mesh\":" + box + ",\"smooth\":true,\"colors\":[1,0,0, 0,1,0, 0,0,1, 1,1,0, 1,0,1, 0,1,1, 1,1,1, 0.5,0.5,0.5]},\"shading\":\"lit\",\"layout\":{\"center\":[0,0,8]},\"pattern\":{\"type\":\"checker\",\"scale\":0.5}}",
                "{\"name\":\"t\",\"shape\":\"tube\",\"segments\":6,\"tube\":{\"path\":[-5,1,6, 0,4,7, 5,1,6],\"radius\":0.3,\"taper\":0.5},\"pattern\":{\"type\":\"stripes\",\"scale\":0.4}}",
                "{\"name\":\"tc\",\"shape\":\"tube\",\"tube\":{\"path\":[8,0.5,0, 0,0.5,8, -8,0.5,0, 0,0.5,-8],\"closed\":true,\"radius\":0.2}}",
                "{\"name\":\"r\",\"shape\":\"tube\",\"tube\":{\"path\":[-9,0.05,-3, -6,0.05,-9, 6,0.05,-9, 9,0.05,-3],\"ribbon\":true,\"width\":2,\"steps\":4},\"pattern\":{\"type\":\"noise\",\"scale\":2}}",
                "{\"name\":\"land\",\"shape\":\"terrain\",\"size\":[100,14,100],\"terrain\":{\"resolution\":24,\"ridges\":0.5,\"terraces\":4,\"bowl\":0.7,\"colors\":[{\"at\":0,\"color\":[0.2,0.1,0.05]},{\"at\":1,\"color\":[0.8,0.7,0.6]}],\"cliffColor\":[0.3,0.1,0.05]},\"pattern\":{\"type\":\"rings\",\"scale\":3}}",
            };
            RoomRecipe room = RoomRecipe.Read(Head + string.Join(",", good) + "]}", out string error);
            if (room == null) { problems.Add("the data shapes were refused: " + error); return; }
            if (room.warnings.Count > 0) problems.Add("the data shapes gave warnings: " + string.Join("; ", room.warnings));
            Expect(problems, "mesh triangles each", room.geometry[0].TrianglesEach, 12);
            Expect(problems, "tube triangles each (2 spans x 6 steps x 6 sides x 2, and two caps)", room.geometry[2].TrianglesEach, 2 * 6 * 6 * 2 + 2 * 6);
            Expect(problems, "closed tube triangles each", room.geometry[3].TrianglesEach, 4 * 6 * 8 * 2);
            Expect(problems, "ribbon triangles each", room.geometry[4].TrianglesEach, 3 * 4 * 2);
            Expect(problems, "terrain triangles each", room.geometry[5].TrianglesEach, 4 * 24 * (2 * 24 - 1));

            foreach (RoomLayer layer in room.geometry)
            {
                RoomShape shape = RoomShape.Make(layer, room.seed, room.keepClear);
                if (shape.Triangles != layer.TrianglesEach) problems.Add(layer.name + ": made " + shape.Triangles + " triangles, the caps count " + layer.TrianglesEach);
                if (shape.points.Count != shape.Triangles * 3 || shape.tones.Count != shape.Triangles) problems.Add(layer.name + ": points, normals and tones do not line up");
                if ((shape.colours != null && shape.colours.Count != shape.points.Count) || (shape.smooth != null && shape.smooth.Count != shape.points.Count))
                    problems.Add(layer.name + ": its corner colours or normals do not line up with its points");
                Vector3 extent = layer.Extent;
                foreach (Vector3 p in shape.points)
                    if (Mathf.Abs(p.x) > extent.x + 1e-3f || Mathf.Abs(p.y) > extent.y + 1e-3f || Mathf.Abs(p.z) > extent.z + 1e-3f)
                    { problems.Add(layer.name + ": a point at " + p + " is outside the extent the caps measure, " + extent); break; }
                foreach (Vector3 p in shape.points)
                    if (float.IsNaN(p.x) || float.IsNaN(p.y) || float.IsNaN(p.z)) { problems.Add(layer.name + ": a point is not a number"); break; }

                List<RoomMeshData> meshes = RoomBody.Layer(room, layer, out int leftOut);
                int made = 0;
                foreach (RoomMeshData mesh in meshes)
                {
                    made += mesh.points.Count / 3;
                    if (mesh.points.Count != mesh.colours.Count || (mesh.Lit && mesh.normals.Count != mesh.points.Count)) problems.Add(layer.name + ": a mesh's lists do not line up");
                    foreach (Vector3 p in mesh.points)
                    {
                        if (p.magnitude > RoomRecipe.Reach + 0.01f) { problems.Add(layer.name + ": a point is " + p.magnitude + " m out"); break; }
                        // A terrain is floor inside the column; anything else is not there at all.
                        bool inColumn = new Vector2(p.x, p.z).magnitude < room.keepClear - 0.01f && p.y < 3.5f;
                        if (inColumn && (layer.shape == "terrain" ? p.y > 0.001f : p.y > -0.5f)) { problems.Add(layer.name + ": a point at " + p + " is inside the clear space"); break; }
                    }
                }
                if (made != layer.Triangles - leftOut * layer.TrianglesEach) problems.Add(layer.name + ": made " + made + " triangles, expected " + (layer.Triangles - leftOut * layer.TrianglesEach));
                List<RoomMeshData> again = RoomBody.Layer(room, layer, out _);
                if (made > 0 && (again[0].points.Count != meshes[0].points.Count || (meshes[0].points.Count > 0 && (again[0].points[again[0].points.Count - 1] != meshes[0].points[meshes[0].points.Count - 1] || !again[0].colours[again[0].colours.Count - 1].Equals(meshes[0].colours[meshes[0].colours.Count - 1])))))
                    problems.Add(layer.name + ": built twice, it came out differently");
                Debug.Log("[Nthplace] sky check: data layer " + layer.name + ": " + made + " triangles in " + meshes.Count + " meshes, " + leftOut + " copies left out");
                // Patterns give both colours somewhere.
                float[] values = shape.Pattern(layer, room.seed);
                if (layer.pattern.type != "none")
                {
                    float least = 1f, most = 0f;
                    foreach (float v in values) { least = Mathf.Min(least, v); most = Mathf.Max(most, v); if (v < 0f || v > 1f || float.IsNaN(v)) { problems.Add(layer.name + ": a pattern value of " + v); break; } }
                    if (most - least < 0.3f) problems.Add(layer.name + ": its " + layer.pattern.type + " pattern hardly changes (" + least + " to " + most + ")");
                }
            }

            // The closed tube circles the user at 8 m: tested triangle by triangle it stays.
            RoomBody.Layer(room, room.geometry[3], out int ringLeft);
            if (ringLeft != 0) problems.Add("a tube circling the user outside the clear space was left out");
            // Faces of a closed mesh look away from its middle, whichever way they were written.
            RoomShape cube = RoomShape.Make(room.geometry[0]);
            for (int t = 0; t < cube.Triangles; t++)
            {
                Vector3 centre = (cube.points[t * 3] + cube.points[t * 3 + 1] + cube.points[t * 3 + 2]) / 3f - new Vector3(0f, 1f, 0f);
                if (Vector3.Dot(cube.normals[t], centre) <= 0f) { problems.Add("mesh: a face looks inwards"); break; }
            }
            // A tube straight through the user is left out whole.
            RoomRecipe through = RoomRecipe.Read(Head + "{\"name\":\"x\",\"shape\":\"tube\",\"tube\":{\"path\":[-10,1,0, 10,1,0]}}]}", out error);
            if (through == null) problems.Add("a plain tube was refused: " + error);
            else { RoomBody.Layer(through, through.geometry[0], out int left); if (left != 1) problems.Add("a tube through the user's column was kept"); }
            // The terrain settles to the floor round the user, and is the same land every time.
            RoomLayer landLayer = room.geometry[5];
            RoomShape land = RoomShape.Make(landLayer, room.seed, room.keepClear);
            float highest = 0f;
            foreach (Vector3 p in land.points) highest = Mathf.Max(highest, p.y);
            if (highest < 5f) problems.Add("the terrain came out flat: highest point " + highest);
            RoomShape other = RoomShape.Make(landLayer, room.seed + 1, room.keepClear);
            float heights = 0f, otherHeights = 0f;
            foreach (Vector3 p in land.points) heights += p.y;
            foreach (Vector3 p in other.points) otherHeights += p.y;
            if (Mathf.Abs(heights - otherHeights) < 1f) problems.Add("another seed gave the same terrain");

            // Refused, with the field named.
            var bad = new Dictionary<string, string>
            {
                { "{\"name\":\"a\",\"shape\":\"mesh\"}", "mesh is missing" },
                { "{\"name\":\"a\",\"shape\":\"mesh\",\"mesh\":{\"vertices\":[0,0,0, 1,0,0, 0,1,0],\"triangles\":[0,1,3]}}", "triangles[2]" },
                { "{\"name\":\"a\",\"shape\":\"mesh\",\"mesh\":{\"vertices\":[0,0,0, 1,0,0, 0,1],\"triangles\":[0,1,2]}}", "multiple of 3" },
                { "{\"name\":\"a\",\"shape\":\"mesh\",\"mesh\":{\"vertices\":[0,0,0, 1,0,0, 0,99,0],\"triangles\":[0,1,2]}}", "vertices[7]" },
                { "{\"name\":\"a\",\"shape\":\"tube\",\"tube\":{\"path\":[0,0,9]}}", "at least 2" },
                { "{\"name\":\"a\",\"shape\":\"terrain\",\"motion\":[{\"type\":\"rotate\",\"speed\":1}]}", "cannot drift or rotate" },
                { "{\"name\":\"a\",\"shape\":\"box\",\"layout\":{\"center\":[8,0,0]},\"pattern\":{\"type\":\"plaid\"}}", "pattern.type" },
            };
            foreach (var pair in bad)
            {
                RoomRecipe refused = RoomRecipe.Read(Head + pair.Key + "]}", out string why);
                if (refused != null || why == null || !why.Contains(pair.Value)) problems.Add("expected a refusal naming '" + pair.Value + "' for " + pair.Key + ", got: " + (why ?? "accepted"));
            }
            var tooMany = new System.Text.StringBuilder("{\"name\":\"a\",\"shape\":\"mesh\",\"mesh\":{\"vertices\":[");
            for (int i = 0; i < RoomRecipe.MeshMostVertices + 1; i++) tooMany.Append(i == 0 ? "0,0,0" : ",0,0,0");
            tooMany.Append("],\"triangles\":[0,1,2]}}");
            if (RoomRecipe.Read(Head + tooMany + "]}", out error) != null || !error.Contains("the most is")) problems.Add("a mesh over the vertex cap was accepted (" + error + ")");
            string manyLands = "";
            for (int i = 0; i < 4; i++) manyLands += (i > 0 ? "," : "") + "{\"name\":\"l" + i + "\",\"shape\":\"terrain\",\"terrain\":{\"resolution\":64}}";
            if (RoomRecipe.Read(Head + manyLands + "]}", out error) != null || !error.Contains("triangles")) problems.Add("four full terrains (130,000 triangles) were accepted (" + error + ")");

            // The example rooms made of these shapes.
            foreach (string id in new[] { "canyon-dusk", "geode", "ribbon-tide" })
            {
                RoomRecipe example = Load(id, problems);
                if (example == null) continue;
                if (example.warnings.Count > 0) problems.Add(id + " has numbers outside their ranges: " + string.Join("; ", example.warnings));
                foreach (RoomLayer layer in example.geometry)
                {
                    List<RoomMeshData> meshes = RoomBody.Layer(example, layer, out int leftOut);
                    int made = 0;
                    foreach (RoomMeshData mesh in meshes) made += mesh.points.Count / 3;
                    if (made == 0) problems.Add(id + " " + layer.name + ": nothing was made");
                    Debug.Log("[Nthplace] sky check: " + id + " " + layer.name + ": " + made + " triangles, " + leftOut + " copies left out");
                }
            }
        }

        static RoomRecipe Load(string id, List<string> problems)
        {
            string path = Path.Combine(Application.dataPath, "Resources/Rooms/" + id + ".json");
            // A recipe that is not a room in the app (a parked one) is in the examples.
            if (!File.Exists(path)) path = Path.Combine(Path.GetDirectoryName(Path.GetDirectoryName(Application.dataPath)), "docs/room-examples/" + id + ".json");
            if (!File.Exists(path)) { problems.Add(id + ".json is missing"); return null; }
            RoomRecipe recipe = RoomRecipe.Read(File.ReadAllText(path), out string error);
            if (recipe == null) problems.Add(id + ".json refused: " + error);
            else if (recipe.id != id) problems.Add(id + ".json has id " + recipe.id);
            return recipe;
        }

        static void Expect(List<string> problems, string what, float got, float wanted)
        {
            if (Mathf.Abs(got - wanted) > 1e-6f) problems.Add(what + " is " + got + ", expected " + wanted);
        }

        static void Same(List<string> problems, string what, Dictionary<string, RoomSky.MeshData> old, string oldName, RoomSky.MeshData now)
        {
            if (!old.TryGetValue(oldName, out RoomSky.MeshData was)) { problems.Add(what + ": the old sky made no '" + oldName + "'"); return; }
            if (was.vertices.Length != now.vertices.Length || was.triangles.Length != now.triangles.Length)
            {
                problems.Add(what + ": " + now.vertices.Length + " vertices and " + now.triangles.Length +
                    " indices, the old sky had " + was.vertices.Length + " and " + was.triangles.Length);
                return;
            }
            float furthest = 0f, uvFurthest = 0f;
            int exact = 0;
            for (int i = 0; i < was.vertices.Length; i++)
            {
                furthest = Mathf.Max(furthest, (was.vertices[i] - now.vertices[i]).magnitude);
                uvFurthest = Mathf.Max(uvFurthest, (was.uvs[i] - now.uvs[i]).magnitude);
                if (was.vertices[i] == now.vertices[i] && was.uvs[i] == now.uvs[i]) exact++;
            }
            int wrongIndex = 0;
            for (int i = 0; i < was.triangles.Length; i++) if (was.triangles[i] != now.triangles[i]) wrongIndex++;
            Debug.Log(string.Format(System.Globalization.CultureInfo.InvariantCulture,
                "[Nthplace] sky check: {0}: {1} vertices, furthest apart {2:0.000000} m, colour {3:0.000000}, {4} identical",
                what, was.vertices.Length, furthest, uvFurthest, exact));
            if (furthest > Close) problems.Add(what + ": a vertex is " + furthest + " m from where the old sky had it");
            if (uvFurthest > Close) problems.Add(what + ": a colour differs by " + uvFurthest);
            if (wrongIndex > 0) problems.Add(what + ": " + wrongIndex + " triangle indices differ");
        }
    }
}
