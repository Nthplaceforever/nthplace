// A room's `lit` layers: the colour of each vertex, as in Nthplace/Room, plus the
// light of up to two point lights. The sun and the ambient light are already in
// the vertex colour. A point light adds, vertex by vertex, the face's own colour
// (in the first UV channel, already thinned by the haze) times the light's
// colour, how squarely the face looks at it, and how near it is.
//
// The lights' places (world space, range in w) and colours (times strength) are
// set for every material at once by RoomBody each frame. There are no lights in
// the scene, so this needs none of the pipeline's lighting variants.
//
// It lives in Resources so that a build always includes it.
Shader "Nthplace/RoomLit"
{
    Properties
    {
        _Tint ("Tint", Color) = (1, 1, 1, 1)
        [Enum(UnityEngine.Rendering.BlendMode)] _SrcBlend ("Source blend", Float) = 1
        [Enum(UnityEngine.Rendering.BlendMode)] _DstBlend ("Destination blend", Float) = 0
        [Enum(Off, 0, On, 1)] _ZWrite ("Write depth", Float) = 1
        [Enum(UnityEngine.Rendering.CullMode)] _Cull ("Cull", Float) = 2
    }
    SubShader
    {
        Tags { "Queue" = "Geometry" "RenderType" = "Opaque" "IgnoreProjector" = "True" }
        Blend [_SrcBlend] [_DstBlend]
        ZWrite [_ZWrite]
        Cull [_Cull]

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
                float3 normal : NORMAL;
                fixed4 color : COLOR;
                float4 lightable : TEXCOORD0;
                UNITY_VERTEX_INPUT_INSTANCE_ID
            };

            struct v2f
            {
                float4 pos : SV_POSITION;
                fixed4 color : COLOR;
                half3 added : TEXCOORD0;
                float2 away : TEXCOORD1;    // as in NthplaceRoom.shader
                UNITY_VERTEX_OUTPUT_STEREO
            };

            fixed4 _Tint;
            float4 _RoomArrive;
            float4 _RoomCentre;
            float4 _RoomLightPos[2];
            float4 _RoomLightCol[2];

            v2f vert(appdata v)
            {
                v2f o;
                UNITY_SETUP_INSTANCE_ID(v);
                UNITY_INITIALIZE_OUTPUT(v2f, o);
                UNITY_INITIALIZE_VERTEX_OUTPUT_STEREO(o);
                o.pos = UnityObjectToClipPos(v.vertex);
                o.color = v.color;

                float3 place = mul(unity_ObjectToWorld, v.vertex).xyz;
                float3 facing = UnityObjectToWorldNormal(v.normal);
                half3 light = 0;
                for (int i = 0; i < 2; i++)
                {
                    float3 to = _RoomLightPos[i].xyz - place;
                    float far = max(length(to), 0.0001);
                    float reach = max(_RoomLightPos[i].w, 0.0001);
                    float near = saturate(1.0 - (far * far) / (reach * reach));
                    light += _RoomLightCol[i].rgb * (near * near * saturate(dot(facing, to / far)));
                }
                o.added = v.lightable.rgb * light;
                float3 from = place - _RoomCentre.xyz;
                o.away = float2(length(from.xz), from.y + 4.0);
                return o;
            }

            fixed4 frag(v2f i) : SV_Target
            {
                // Arriving (RoomArrive.cs): not yet reached is not drawn, the edge is bright.
                float edge = 0;
                if (_RoomArrive.y > 0) { clip(_RoomArrive.y - i.away.x); edge = max(edge, smoothstep(_RoomArrive.y - 1.5, _RoomArrive.y, i.away.x)); }
                if (_RoomArrive.z > 0) { clip(_RoomArrive.z - i.away.y); edge = max(edge, smoothstep(_RoomArrive.z - 0.6, _RoomArrive.z, i.away.y)); }
                fixed3 seen = saturate(saturate(i.color.rgb + i.added) * _Tint.rgb * (1.0 - _RoomArrive.x) * (1.0 + 3.0 * edge));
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
