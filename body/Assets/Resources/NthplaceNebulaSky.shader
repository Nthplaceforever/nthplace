// Shows one painted face of a nebula sky (see NthplaceNebulaBake.shader). One
// texture lookup per pixel. The part of the sky straight ahead of the user,
// where they read text, is dimmed towards the background.
Shader "Nthplace/NebulaSky"
{
    Properties
    {
        _MainTex ("Face", 2D) = "black" {}
    }
    SubShader
    {
        Tags { "Queue" = "Background" "RenderType" = "Opaque" "IgnoreProjector" = "True" }
        Cull Off ZWrite Off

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
                float2 uv : TEXCOORD0;
                float3 way : TEXCOORD1;
                UNITY_VERTEX_OUTPUT_STEREO
            };

            sampler2D _MainTex;
            float _Level;
            float4 _Ahead;      // xyz: the way the user faces
            float4 _Calm;       // x, y: cosines where the dimming starts and is full; z: how much
            float4 _Back;

            v2f vert(appdata v)
            {
                v2f o;
                UNITY_SETUP_INSTANCE_ID(v);
                UNITY_INITIALIZE_OUTPUT(v2f, o);
                UNITY_INITIALIZE_VERTEX_OUTPUT_STEREO(o);
                o.pos = UnityObjectToClipPos(v.vertex);
                o.uv = v.uv;
                o.way = mul((float3x3)unity_ObjectToWorld, v.vertex.xyz);
                return o;
            }

            fixed4 frag(v2f i) : SV_Target
            {
                fixed3 seen = tex2D(_MainTex, i.uv).rgb * _Level;
                float facing = dot(normalize(i.way), _Ahead.xyz);
                float calm = smoothstep(_Calm.x, _Calm.y, facing) * _Calm.z;
                seen = lerp(seen, _Back.rgb + (seen - _Back.rgb) * 0.25, calm);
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
