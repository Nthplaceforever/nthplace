// A room's ground and shapes: the colour of each vertex and nothing else. The
// light, the haze and the dimming of reflections are worked out when the room
// is built and stored in the vertex colours, so this costs almost nothing per
// frame and needs no lights in the scene.
//
// Vertex colours are stored as they appear on screen and blended that way, so
// a fade from one colour to another looks even; they are turned into linear
// light at the end, because the project renders in linear colour space.
//
// It lives in Resources so that a build always includes it.
Shader "Nthplace/Room"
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
                fixed4 color : COLOR;
                UNITY_VERTEX_INPUT_INSTANCE_ID
            };

            struct v2f
            {
                float4 pos : SV_POSITION;
                fixed4 color : COLOR;
                float2 away : TEXCOORD1;    // metres from the user sideways, and above the lowest point
                UNITY_VERTEX_OUTPUT_STEREO
            };

            fixed4 _Tint;
            float4 _RoomArrive;
            float4 _RoomCentre;

            v2f vert(appdata v)
            {
                v2f o;
                UNITY_SETUP_INSTANCE_ID(v);
                UNITY_INITIALIZE_OUTPUT(v2f, o);
                UNITY_INITIALIZE_VERTEX_OUTPUT_STEREO(o);
                o.pos = UnityObjectToClipPos(v.vertex);
                o.color = v.color;
                float3 place = mul(unity_ObjectToWorld, v.vertex).xyz - _RoomCentre.xyz;
                o.away = float2(length(place.xz), place.y + 4.0);
                return o;
            }

            fixed4 frag(v2f i) : SV_Target
            {
                // Arriving (RoomArrive.cs): not yet reached is not drawn, the edge is bright.
                float edge = 0;
                if (_RoomArrive.y > 0) { clip(_RoomArrive.y - i.away.x); edge = max(edge, smoothstep(_RoomArrive.y - 1.5, _RoomArrive.y, i.away.x)); }
                if (_RoomArrive.z > 0) { clip(_RoomArrive.z - i.away.y); edge = max(edge, smoothstep(_RoomArrive.z - 0.6, _RoomArrive.z, i.away.y)); }
                fixed3 seen = saturate(i.color.rgb * _Tint.rgb * (1.0 - _RoomArrive.x) * (1.0 + 3.0 * edge));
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
