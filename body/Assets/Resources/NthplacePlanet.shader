// A planet in a room's sky (RoomVista.cs): a unit ball, so a point on it is
// also which way its surface faces. Worked out per pixel, every frame; a planet
// covers little of the view, so that is affordable where a whole sky is not.
//
//   gas   bands round the axis (y), stirred, drifting
//   rock  continents and craters by height, with the light catching the relief
//
// One sun lights it (_Sun, in the planet's own space). The edge of the disc
// glows with its air. Rings, if it has them, cast a shadow across it.
Shader "Nthplace/Planet"
{
    SubShader
    {
        Tags { "Queue" = "Background+3" "RenderType" = "Opaque" "IgnoreProjector" = "True" }
        Cull Back ZWrite Off

        Pass
        {
            CGPROGRAM
            #pragma vertex vert
            #pragma fragment frag
            #pragma target 3.0
            #pragma multi_compile_instancing
            #include "UnityCG.cginc"

            struct appdata
            {
                float4 vertex : POSITION;
                UNITY_VERTEX_INPUT_INSTANCE_ID
            };

            struct v2f
            {
                float4 pos : SV_POSITION;
                float3 at : TEXCOORD0;
                float3 eye : TEXCOORD1;
                UNITY_VERTEX_OUTPUT_STEREO
            };

            float _Rock;            // 0 gas, 1 rock
            float4 _ColA, _ColB, _ColC, _Air;
            float4 _Sun;            // xyz: towards the sun
            float4 _SunCol;
            float _Bands, _Turn, _Seed;
            float4 _Ring;           // x inner, y outer (in planet radii; y = 0: none), z how dark its shadow
            float4 _Fade;           // x: 0 while the room arrives dark, 1 when whole

            v2f vert(appdata v)
            {
                v2f o;
                UNITY_SETUP_INSTANCE_ID(v);
                UNITY_INITIALIZE_OUTPUT(v2f, o);
                UNITY_INITIALIZE_VERTEX_OUTPUT_STEREO(o);
                o.pos = UnityObjectToClipPos(v.vertex);
                o.at = v.vertex.xyz;
                o.eye = mul(unity_WorldToObject, float4(_WorldSpaceCameraPos, 1.0)).xyz;
                return o;
            }

            float hash(float3 p)
            {
                p = frac(p * 0.3183099 + 0.1);
                p *= 17.0;
                return frac(p.x * p.y * p.z * (p.x + p.y + p.z));
            }

            float noise(float3 x)
            {
                float3 i = floor(x);
                float3 f = frac(x);
                f = f * f * (3.0 - 2.0 * f);
                return lerp(lerp(lerp(hash(i), hash(i + float3(1, 0, 0)), f.x),
                                 lerp(hash(i + float3(0, 1, 0)), hash(i + float3(1, 1, 0)), f.x), f.y),
                            lerp(lerp(hash(i + float3(0, 0, 1)), hash(i + float3(1, 0, 1)), f.x),
                                 lerp(hash(i + float3(0, 1, 1)), hash(i + float3(1, 1, 1)), f.x), f.y), f.z);
            }

            // Each finer layer is turned as well as shrunk, so no grid shows. Written out
            // as plain sums, not a matrix in a "static const": on the headset the painted
            // nebula came out as flat shards with no fine detail (smooth on the PC), and a
            // constant matrix left empty by the headset's shader compiler is the suspected
            // cause. Not yet confirmed on the headset.
            float3 mixed(float3 p)
            {
                return float3(0.80 * p.y + 0.60 * p.z, -0.80 * p.x + 0.36 * p.y - 0.48 * p.z, -0.60 * p.x - 0.48 * p.y + 0.64 * p.z);
            }

            float fbm(float3 p, int layers)
            {
                float sum = 0.0, size = 0.5, total = 0.0;
                for (int i = 0; i < layers; i++)
                {
                    sum += size * noise(p);
                    total += size;
                    p = mixed(p) * 2.03;
                    size *= 0.5;
                }
                return sum / total;
            }

            float3 spun(float3 n, float angle)
            {
                float s = sin(angle), c = cos(angle);
                return float3(c * n.x + s * n.z, n.y, c * n.z - s * n.x);
            }

            float height(float3 n)
            {
                return fbm(n * 2.2 + _Seed, 6);
            }

            fixed4 frag(v2f i) : SV_Target
            {
                float3 n = normalize(i.at);
                float3 see = normalize(i.eye - n);
                float3 facing = n;
                float3 colour;

                if (_Rock > 0.5)
                {
                    float3 m = spun(n, _Turn * _Time.y);
                    float h = height(m);
                    // Which way the ground leans, from the height a little to each side.
                    float3 side = normalize(cross(m, float3(0.0, 1.0, 0.001)));
                    float3 up = cross(side, m);
                    float e = 0.012;
                    float hx = height(normalize(m + side * e)) - h;
                    float hy = height(normalize(m + up * e)) - h;
                    float3 lean = normalize(m - (side * hx + up * hy) * 22.0);
                    facing = spun(lean, -_Turn * _Time.y);
                    float land = smoothstep(0.44, 0.58, h);
                    colour = lerp(_ColA.rgb, _ColB.rgb, land);
                    colour = lerp(colour, _ColC.rgb, smoothstep(0.6, 0.72, h));
                    colour *= 0.75 + 0.5 * fbm(m * 9.0 + _Seed, 4);
                }
                else
                {
                    float3 m = spun(n, _Turn * _Time.y);
                    // Bands by latitude, pushed about by slow swirls that drift at their own pace.
                    float stir = fbm(float3(m.x * 2.0, m.y * 7.0, m.z * 2.0) + _Seed, 5) - 0.5;
                    float fine = fbm(spun(n, _Turn * 1.7 * _Time.y) * float3(5.0, 26.0, 5.0) + _Seed * 2.0, 4) - 0.5;
                    float lat = m.y * _Bands + stir * 2.6 + fine * 0.9;
                    float stripe = 0.5 + 0.5 * sin(lat * 3.14159);
                    float wide = 0.5 + 0.5 * sin(lat * 0.37 + 1.7);
                    colour = lerp(_ColA.rgb, _ColB.rgb, smoothstep(0.2, 0.8, stripe));
                    colour = lerp(colour, _ColC.rgb, smoothstep(0.55, 0.95, wide) * 0.7);
                    colour *= 0.82 + 0.36 * fbm(m * float3(9.0, 40.0, 9.0) + _Seed, 3);
                    // The bands fade towards the poles.
                    colour = lerp(colour, _ColC.rgb * 0.7, smoothstep(0.72, 0.98, abs(m.y)) * 0.6);
                }

                float3 sun = normalize(_Sun.xyz);
                float towards = dot(facing, sun);
                float round = dot(n, sun);
                // A soft edge between day and night; the night side is nearly, not wholly, black.
                float day = smoothstep(-0.08, 0.3, towards) * smoothstep(-0.12, 0.12, round);
                float3 seen = colour * (_SunCol.rgb * day * (0.35 + 0.65 * saturate(towards)) + 0.012);

                // The rings' shadow: follow the light back from this point to the rings' plane (y = 0).
                if (_Ring.y > 0.0 && abs(sun.y) > 0.001)
                {
                    float t = -n.y / sun.y;
                    float r = length(n.xz + sun.xz * t);
                    float under = step(0.0, t) * smoothstep(_Ring.x - 0.03, _Ring.x + 0.03, r) * (1.0 - smoothstep(_Ring.y - 0.03, _Ring.y + 0.03, r));
                    seen *= 1.0 - _Ring.z * under;
                }

                // Air: brightest at the edge of the disc, on the lit side, and a little past it.
                float edge = 1.0 - saturate(dot(n, see));
                float air = pow(edge, 3.0) * smoothstep(-0.35, 0.4, round);
                seen += _Air.rgb * air * 0.9;

                seen = saturate(seen) * _Fade.x;
            #ifdef UNITY_COLORSPACE_GAMMA
                return fixed4(seen, 1);
            #else
                return fixed4(GammaToLinearSpace(seen), 1);
            #endif
            }
            ENDCG
        }
    }
}
