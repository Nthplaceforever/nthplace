// A sun in a room's sky (RoomVista.cs): a square that faces the user and only
// adds light. A small hot disc, a soft halo, and four thin spikes like those a
// telescope's mirror supports leave on a photograph. No post-processing: the
// glow is drawn, not computed from the picture.
Shader "Nthplace/SunGlare"
{
    SubShader
    {
        Tags { "Queue" = "Background+2" "RenderType" = "Transparent" "IgnoreProjector" = "True" }
        Cull Off ZWrite Off
        Blend One One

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
                float2 uv : TEXCOORD0;
                UNITY_VERTEX_INPUT_INSTANCE_ID
            };

            struct v2f
            {
                float4 pos : SV_POSITION;
                float2 at : TEXCOORD0;
                UNITY_VERTEX_OUTPUT_STEREO
            };

            float4 _SunCol;
            float _Glare;
            float4 _Fade;

            v2f vert(appdata v)
            {
                v2f o;
                UNITY_SETUP_INSTANCE_ID(v);
                UNITY_INITIALIZE_OUTPUT(v2f, o);
                UNITY_INITIALIZE_VERTEX_OUTPUT_STEREO(o);
                o.pos = UnityObjectToClipPos(v.vertex);
                o.at = v.uv * 2.0 - 1.0;
                return o;
            }

            fixed4 frag(v2f i) : SV_Target
            {
                float r = length(i.at);
                float disc = exp(-r * r * 1400.0) * 1.6;
                float halo = exp(-r * 11.0) * 0.5 + exp(-r * 3.2) * 0.1;
                // Spikes along a cross turned a little off upright.
                float2 a = float2(i.at.x * 0.9659 + i.at.y * 0.2588, i.at.y * 0.9659 - i.at.x * 0.2588);
                float spikes = exp(-abs(a.x) * 90.0) * exp(-abs(a.y) * 3.6) + exp(-abs(a.y) * 90.0) * exp(-abs(a.x) * 3.6);
                // A slow shimmer, never a flash.
                float breath = 0.94 + 0.06 * sin(_Time.y * 0.7);
                float level = (disc + halo + spikes * _Glare * 0.8 * breath) * smoothstep(1.0, 0.7, r);
                float3 seen = lerp(_SunCol.rgb, float3(1, 1, 1), saturate(disc)) * level * _Fade.x;
            #ifndef UNITY_COLORSPACE_GAMMA
                seen = GammaToLinearSpace(saturate(seen));
            #endif
                return fixed4(seen, 1);
            }
            ENDCG
        }
    }
}
