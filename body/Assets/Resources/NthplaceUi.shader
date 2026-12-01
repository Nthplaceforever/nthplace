// Draws one piece of interface on a plain quad: a rounded rectangle with a soft
// top-to-bottom gradient and a thin border, with smooth edges at any distance.
// It measures the quad's real size from its scale, so the corner radius and
// border are in metres and stay true when a piece is resized. Ui.cs sets the
// radius and colours.
//
// It writes depth, so a nearer panel hides farther interface and text, and it
// throws away the pixels outside the rounded corners so nothing is hidden there.
Shader "Nthplace/Ui"
{
    Properties
    {
        _BaseColor ("Top colour", Color) = (0.135, 0.145, 0.165, 1)
        _BottomColor ("Bottom colour", Color) = (0.095, 0.1, 0.115, 1)
        _BorderColor ("Border colour (alpha = strength)", Color) = (1, 1, 1, 0.1)
        _Size ("Size", Vector) = (1, 1, 0, 0)
        _Radius ("Corner radius", Float) = 0.02
        _Border ("Border width", Float) = 0.0015
        _Flat ("1 = one colour, no gradient", Float) = 0
    }
    SubShader
    {
        Tags { "Queue" = "Transparent-10" "RenderType" = "Transparent" "IgnoreProjector" = "True" }
        Blend SrcAlpha OneMinusSrcAlpha
        ZWrite On
        Cull Off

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
                float2 size : TEXCOORD1;
                UNITY_VERTEX_OUTPUT_STEREO
            };

            fixed4 _BaseColor;
            fixed4 _BottomColor;
            fixed4 _BorderColor;
            float4 _Size;
            float _Radius;
            float _Border;
            float _Flat;

            v2f vert(appdata v)
            {
                v2f o;
                UNITY_SETUP_INSTANCE_ID(v);
                UNITY_INITIALIZE_OUTPUT(v2f, o);
                UNITY_INITIALIZE_VERTEX_OUTPUT_STEREO(o);
                o.pos = UnityObjectToClipPos(v.vertex);
                o.uv = v.uv;
                // The quad is one unit across, so its world size is its scale.
                o.size = float2(length(unity_ObjectToWorld._m00_m10_m20), length(unity_ObjectToWorld._m01_m11_m21));
                return o;
            }

            fixed4 frag(v2f i) : SV_Target
            {
                // Distance to the edge of the rounded rectangle: negative inside.
                float2 p = (i.uv - 0.5) * i.size;
                float radius = min(_Radius, 0.5 * min(i.size.x, i.size.y));
                float2 q = abs(p) - (i.size * 0.5 - radius);
                float d = length(max(q, 0.0)) + min(max(q.x, q.y), 0.0) - radius;
                float aa = max(fwidth(d), 0.00001);

                float shape = saturate(0.5 - d / aa);               // 1 inside the shape
                float inner = saturate(0.5 - (d + _Border) / aa);   // 1 inside the border

                fixed4 fill = lerp(_BottomColor, _BaseColor, saturate(i.uv.y + _Flat));
                fixed4 col = fill;
                col.rgb = lerp(fill.rgb, _BorderColor.rgb, _BorderColor.a * (1.0 - inner));
                col.a = fill.a * shape;
                clip(col.a - 0.004);
                return col;
            }
            ENDCG
        }
    }
    Fallback Off
}
