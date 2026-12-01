// Paints one face of a nebula sky, once, when a room is built (RoomVista.cs).
// It is far too heavy to run every frame: about thirty-five noise lookups per
// pixel. The result is kept in a texture and shown by Nthplace/NebulaSky.
//
// A face is the square seen along _F, with _R to its right and _U up; a pixel
// at (x, y), each from -1 to 1, looks along _F + x _R + y _U.
//
// Colours are worked out and stored as they appear on screen (as everywhere in
// rooms); the shader that shows them turns them into linear light.
Shader "Hidden/Nthplace/NebulaBake"
{
    SubShader
    {
        Cull Off ZWrite Off ZTest Always

        Pass
        {
            CGPROGRAM
            #pragma vertex vert
            #pragma fragment frag
            #pragma target 3.5
            #include "UnityCG.cginc"

            float4 _F, _R, _U;
            float _Over;            // how far past the face's edge is painted (1 = to the edge)
            float4 _Seed;
            float _Scale, _Warp, _Bright, _Cover, _Dust, _StarDust;
            float4 _Col0, _Col1, _Col2, _Col3;
            float4 _BandPole;       // xyz: the band's pole; w: its half width in radians
            float _BandBoost;
            float4 _Core;           // xyz: where the bright heart is; w: how tight
            float4 _CoreCol;
            float4 _Back;

            // Its own vertex step, so the place on the face reaches each pixel at full precision.
            struct v2f
            {
                float4 pos : SV_POSITION;
                float2 uv : TEXCOORD0;
            };

            v2f vert(appdata_img v)
            {
                v2f o;
                o.pos = UnityObjectToClipPos(v.vertex);
                o.uv = v.texcoord;
                return o;
            }

            // Whole-number arithmetic, which every graphics chip does the same way. The
            // first hash here multiplied fractions and kept what was past the point; the
            // headset's chip did that less exactly than the PC's, and the nebula came out
            // as flat shards there (2026-12-01). Callers pass whole numbers or offsets of them.
            float hash(float3 p)
            {
                int3 c = int3(floor(p));
                uint n = uint(c.x) * 1597334677u ^ uint(c.y) * 3812015801u ^ uint(c.z) * 2798796415u;
                n = (n ^ (n >> 16)) * 2246822519u;
                n = (n ^ (n >> 13)) * 3266489917u;
                n ^= n >> 16;
                return float(n & 16777215u) / 16777216.0;
            }

            float3 hash3(float3 p)
            {
                return float3(hash(p), hash(p + 19.19), hash(p + 47.77));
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
            // as plain sums. (This was the first guess at why the headset painted the nebula
            // as flat shards; it was not the cause. The cause was the hash: see above.)
            float3 turned(float3 p)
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
                    p = turned(p) * 2.03;
                    size *= 0.5;
                }
                return sum / total;
            }

            // Faint, tiny stars: one, perhaps, in each cell the view passes through.
            float stars(float3 p)
            {
                float3 cell = floor(p);
                float3 at = 0.5 + (hash3(cell) - 0.5) * 0.6;
                float away = length(p - cell - at);
                float level = hash(cell + 7.7);
                level = level * level * level * level;
                return smoothstep(0.13, 0.0, away) * level;
            }

            float3 ramp(float t)
            {
                t = saturate(t) * 3.0;
                float3 c = lerp(_Col0.rgb, _Col1.rgb, saturate(t));
                c = lerp(c, _Col2.rgb, saturate(t - 1.0));
                return lerp(c, _Col3.rgb, saturate(t - 2.0));
            }

            float4 frag(v2f i) : SV_Target
            {
                float2 at = (i.uv * 2.0 - 1.0) * _Over;
                float3 d = normalize(_F.xyz + at.x * _R.xyz + at.y * _U.xyz);
                float3 p = d * _Scale + _Seed.xyz;

                // Bend the space the clouds live in, so they curl instead of lying in blobs.
                float3 bend = float3(fbm(p + 11.3, 4), fbm(p + 47.1, 4), fbm(p + 83.7, 4)) - 0.5;
                float3 q = p + _Warp * 2.0 * bend;

                float thick = fbm(q, 7);
                float thread = 1.0 - abs(2.0 * fbm(q * 2.3 + 5.1, 5) - 1.0);
                thread = thread * thread * thread;

                // More gas along the band of stars, less away from it.
                float off = asin(clamp(dot(d, _BandPole.xyz), -1.0, 1.0)) / max(_BandPole.w, 0.01);
                float band = exp(-off * off);
                float here = saturate(_Cover + _BandBoost * band);
                float from = lerp(0.66, 0.36, here);
                float gas = smoothstep(from, from + 0.3, thick);
                gas *= (0.4 + 0.95 * thread) * (0.35 + 0.65 * here);

                float hue = fbm(p * 0.55 + 23.0 + bend, 4);
                float3 colour = ramp((hue - 0.28) * 2.3);

                // Dark lanes of dust in front of the glow.
                float dust = smoothstep(0.5, 0.7, fbm(q * 1.6 + 31.0, 6)) * _Dust;

                float3 light = colour * gas * _Bright;
                light += colour * gas * gas * gas * 0.7 * _Bright;                                  // dense gas glows harder
                light += float3(1.0, 0.94, 0.88) * pow(saturate(gas - 0.7) * 3.3, 2.0) * 0.3 * _Bright;  // and whitens at its heart
                float heart = pow(saturate(dot(d, _Core.xyz)), _Core.w);
                light += _CoreCol.rgb * heart * (0.3 + 0.7 * thick);
                light *= 1.0 - 0.92 * dust;
                // Where dust thins out at the edge of a lane the glow behind it reddens.
                light += float3(0.5, 0.16, 0.08) * gas * dust * (1.0 - dust) * 1.2 * _Bright;

                float specks = stars(d * 230.0) + 0.6 * stars(d * 410.0 + 3.3);
                specks *= (0.2 + 1.3 * band + 1.5 * gas) * _StarDust * (1.0 - dust);

                float3 seen = _Back.rgb + light + specks;
                seen = 1.0 - exp(-seen);        // bright parts roll off instead of clipping
                // A grain of noise hides the steps between one stored level and the next.
                seen += (hash(float3(i.uv * 4096.0, _Seed.w)) - 0.5) / 255.0;
                return float4(saturate(seen), 1.0);
            }
            ENDCG
        }
    }
}
