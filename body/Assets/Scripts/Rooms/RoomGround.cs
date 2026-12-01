using UnityEngine;

namespace Nthplace
{
    // A room's ground (docs/rooms-plan.md 1.5): a disc that fades to its rim, or
    // a grid of thin lines with nothing between them. It lies at the floor, y = 0.
    // Haze is baked into its colours like everything else in the room. It is the
    // one thing allowed inside the column the user sits in.
    public static class RoomFloor
    {
        const int DiscRings = 20;
        const int DiscSides = 48;
        const float LineStep = 4f;      // metres of line between two colours, so the haze shows along it
        const float LineLift = 0.002f;  // above the floor, clear of anything lying on it

        public static RoomMeshData Make(RoomRecipe recipe)
        {
            return recipe.ground.type == "grid" ? Grid(recipe) : Disc(recipe);
        }

        static RoomMeshData Disc(RoomRecipe recipe)
        {
            Settings g = new Settings(recipe);
            // With point lights in the room, the ground is lit by them like a `lit` layer.
            bool lit = recipe.lights.points.Length > 0;
            var mesh = new RoomMeshData(DiscRings * DiscSides * 6, lit);
            var haze = new RoomBody.Haze(recipe);
            // Rings closer together near the middle, where the user looks down at them.
            float Radius(int ring) => g.radius * Mathf.Pow(ring / (float)DiscRings, 1.6f);
            Vector3 At(int ring, int side)
            {
                float angle = side % DiscSides * 2f * Mathf.PI / DiscSides;
                return new Vector3(Mathf.Cos(angle), 0f, Mathf.Sin(angle)) * Radius(ring);
            }
            Color Plain(Vector3 point)
            {
                float out_ = point.magnitude / g.radius;
                Color colour = Color.Lerp(g.colour, g.edge, out_ * out_);
                if (g.patchiness > 0f)
                {
                    // Two sizes of patch, fading out with the ground itself.
                    float noise = Mathf.PerlinNoise(point.x * 0.33f + g.offset, point.z * 0.33f + g.offset) * 0.65f
                        + Mathf.PerlinNoise(point.x * 1.1f - g.offset, point.z * 1.1f + g.offset * 0.5f) * 0.35f;
                    float change = 1f + g.patchiness * (noise - 0.5f) * 1.2f * (1f - out_ * out_);
                    colour = new Color(colour.r * change, colour.g * change, colour.b * change);
                }
                return colour;
            }
            void Corner(Vector3 point)
            {
                Color colour = Plain(point);
                mesh.Add(point, haze.At(colour, point, false));
                // What a point light can light: its own colour, brightened (the
                // ground's colours are kept dark), less what the haze has taken.
                if (lit) mesh.AddLit(Vector3.up, colour * (3f * (1f - haze.Fade(point))));
            }
            for (int ring = 0; ring < DiscRings; ring++)
                for (int side = 0; side < DiscSides; side++)
                {
                    Vector3 a = At(ring, side), b = At(ring + 1, side), c = At(ring + 1, side + 1), d = At(ring, side + 1);
                    // Facing up.
                    Corner(a); Corner(c); Corner(b);
                    if (ring == 0) continue;    // the middle is a fan: one triangle a step
                    Corner(a); Corner(d); Corner(c);
                }
            return mesh;
        }

        static RoomMeshData Grid(RoomRecipe recipe)
        {
            Settings g = new Settings(recipe);
            var mesh = new RoomMeshData(4096);
            var haze = new RoomBody.Haze(recipe);
            float half = g.lineWidth / 2f;
            int lines = Mathf.FloorToInt(g.radius / g.spacing);
            Color32 Colour(Vector3 point)
            {
                // Lines thin out towards the rim, so the grid has no hard edge.
                float out_ = point.magnitude / g.radius;
                return haze.At(Color.Lerp(g.line, g.edge, out_ * out_ * out_), point, false);
            }
            for (int axis = 0; axis < 2; axis++)
                for (int i = -lines; i <= lines; i++)
                {
                    float across = i * g.spacing;
                    float reach = Mathf.Sqrt(Mathf.Max(0f, g.radius * g.radius - across * across));
                    int steps = Mathf.Max(1, Mathf.CeilToInt(2f * reach / LineStep));
                    for (int step = 0; step < steps; step++)
                    {
                        float from = Mathf.Lerp(-reach, reach, step / (float)steps), to = Mathf.Lerp(-reach, reach, (step + 1) / (float)steps);
                        Vector3 P(float along, float side) => axis == 0
                            ? new Vector3(along, LineLift, across + side) : new Vector3(across + side, LineLift, along);
                        Vector3 a = P(from, -half), b = P(from, half), c = P(to, half), d = P(to, -half);
                        mesh.Add(a, Colour(a)); mesh.Add(b, Colour(b)); mesh.Add(c, Colour(c));
                        mesh.Add(a, Colour(a)); mesh.Add(c, Colour(c)); mesh.Add(d, Colour(d));
                    }
                }
            return mesh;
        }

        // The ground's settings with defaults filled in and colours graded.
        readonly struct Settings
        {
            public readonly float radius, patchiness, spacing, lineWidth, offset;
            public readonly Color colour, edge, line;

            public Settings(RoomRecipe recipe)
            {
                RoomGround ground = recipe.ground;
                radius = ground.radius;
                patchiness = ground.patchiness;
                spacing = ground.spacing;
                lineWidth = ground.lineWidth;
                offset = recipe.seed % 1000 * 0.137f + 3.1f;
                Color background = RoomRead.Colour(recipe.background, RoomRecipe.DefaultBackground);
                colour = recipe.grade.Apply(RoomRead.Colour(ground.color, RoomGround.DefaultColour));
                edge = recipe.grade.Apply(RoomRead.Colour(ground.edgeColor, background));
                line = recipe.grade.Apply(RoomRead.Colour(ground.lineColor, RoomGround.DefaultLine));
            }
        }
    }
}
