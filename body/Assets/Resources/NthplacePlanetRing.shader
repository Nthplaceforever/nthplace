// A planet's rings (RoomVista.cs): a flat square in the planet's own space,
// where the planet is a ball of radius 1 at the centre and the rings lie in the
// plane y = 0. Per pixel: how thick the ring is at this distance, whether the
// planet hides this point from the eye, and whether the planet shades it from
// the sun.
Shader "Nthplace/PlanetRing"
{
    SubShader
    {
        Tags { "Queue" = "Background+4" "RenderType" = "Transparent" "IgnoreProjector" = "True" }
        Cull Off ZWrite Off
        Blend SrcAlpha OneMinusSrcAlpha

        Pass
        {
            CGPROGRAM
            #pragma vertex vert
            #pragma fragment frag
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

            float4 _Ring;       // x inner, y outer, z opacity
            float4 _RingCol;
            float4 _Sun, _SunCol;
            float _Seed;
            float4 _Fade;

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

            float hash1(float x) { return frac(sin(x * 127.1 + _Seed) * 43758.5453); }

            float lanes(float x)
            {
                float i = floor(x), f = frac(x);
                f = f * f * (3.0 - 2.0 * f);
                return lerp(hash1(i), hash1(i + 1.0), f);
            }

            fixed4 frag(v2f i) : SV_Target
            {
                float r = length(i.at.xz);
                float across = (r - _Ring.x) / max(_Ring.y - _Ring.x, 0.001);
                clip(across);
                clip(1.0 - across);

                // Ringlets and gaps, coarse and fine, soft at both edges.
                float thick = 0.25 + 0.75 * lanes(across * 9.0) * (0.55 + 0.45 * lanes(across * 37.0 + 5.0)) * (0.8 + 0.2 * lanes(across * 140.0));
                thick *= smoothstep(0.0, 0.05, across) * smoothstep(1.0, 0.9, across);
                thick *= 1.0 - 0.85 * smoothstep(0.03, 0.0, abs(across - 0.62));   // one clear gap

                // Hidden by the planet: does the line from the eye reach the ball first?
                float3 way = i.at - i.eye;
                float far = length(way);
                way /= far;
                float b = dot(i.eye, way);
                float c = dot(i.eye, i.eye) - 1.0;
                float inside = b * b - c;
                if (inside > 0.0)
                {
                    float hit = -b - sqrt(inside);
                    clip(hit > 0.0 && hit < far ? -1.0 : 1.0);
                }

                // Shaded by the planet: is this point behind it, as the sun sees it?
                float3 sun = normalize(_Sun.xyz);
                float along = dot(i.at, sun);
                float beside = length(i.at - sun * along);
                float lit = along > 0.0 ? 1.0 : smoothstep(0.96, 1.04, beside);

                fixed3 seen = _RingCol.rgb * _SunCol.rgb * (0.04 + 0.96 * lit) * (0.7 + 0.3 * thick) * _Fade.x;
            #ifndef UNITY_COLORSPACE_GAMMA
                seen = GammaToLinearSpace(seen);
            #endif
                return fixed4(seen, saturate(thick * _Ring.z));
            }
            ENDCG
        }
    }
}
