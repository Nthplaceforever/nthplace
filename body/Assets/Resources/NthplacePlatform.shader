// The platform under the user in a room with a painted sky (RoomVista.cs): a
// dark sheet of glass that mirrors the nebula above it, with a faint grid, and
// no edge: it thins to nothing at its rim, so the sky below shows past it.
//
// The mirror reads the sky's six painted faces, blurred (a lower level of each
// texture), so the reflection is soft, as on glass that is not quite clean.
Shader "Nthplace/Platform"
{
    SubShader
    {
        Tags { "Queue" = "AlphaTest" "RenderType" = "Transparent" "IgnoreProjector" = "True" }
        Cull Off ZWrite On
        Blend SrcAlpha OneMinusSrcAlpha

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
                float3 world : TEXCOORD1;
                UNITY_VERTEX_OUTPUT_STEREO
            };

            sampler2D _Sky0, _Sky1, _Sky2, _Sky3, _Sky4, _Sky5;
            float4x4 _ToSky;        // from the world to the turning sky
            float _UvScale, _Blur, _Reflect, _Radius, _Spacing, _LineWidth, _Level;
            float4 _Color, _LineColor;
            float4 _RoomArrive;
            float4 _Fade;

            v2f vert(appdata v)
            {
                v2f o;
                UNITY_SETUP_INSTANCE_ID(v);
                UNITY_INITIALIZE_OUTPUT(v2f, o);
                UNITY_INITIALIZE_VERTEX_OUTPUT_STEREO(o);
                o.pos = UnityObjectToClipPos(v.vertex);
                o.at = v.vertex.xyz;
                o.world = mul(unity_ObjectToWorld, v.vertex).xyz;
                return o;
            }

            // The painted sky along a direction: pick the face it points through.
            // The faces are laid out in RoomVista.Faces.
            float3 sky(float3 d)
            {
                float3 a = abs(d);
                float2 uv;
                float3 seen;
                if (a.x >= a.y && a.x >= a.z)
                {
                    uv = float2(-d.z, d.y) / d.x;
                    if (d.x > 0.0) seen = tex2Dlod(_Sky0, float4(uv * _UvScale * 0.5 + 0.5, 0, _Blur)).rgb;
                    else { uv = float2(d.z, d.y) / -d.x; seen = tex2Dlod(_Sky1, float4(uv * _UvScale * 0.5 + 0.5, 0, _Blur)).rgb; }
                }
                else if (a.y >= a.z)
                {
                    if (d.y > 0.0) { uv = float2(d.x, -d.z) / d.y; seen = tex2Dlod(_Sky2, float4(uv * _UvScale * 0.5 + 0.5, 0, _Blur)).rgb; }
                    else { uv = float2(d.x, d.z) / -d.y; seen = tex2Dlod(_Sky3, float4(uv * _UvScale * 0.5 + 0.5, 0, _Blur)).rgb; }
                }
                else
                {
                    if (d.z > 0.0) { uv = float2(d.x, d.y) / d.z; seen = tex2Dlod(_Sky4, float4(uv * _UvScale * 0.5 + 0.5, 0, _Blur)).rgb; }
                    else { uv = float2(-d.x, d.y) / -d.z; seen = tex2Dlod(_Sky5, float4(uv * _UvScale * 0.5 + 0.5, 0, _Blur)).rgb; }
                }
                return seen;
            }

            fixed4 frag(v2f i) : SV_Target
            {
                float r = length(i.at.xz);
                clip(_Radius - r);
                if (_RoomArrive.y > 0) clip(_RoomArrive.y - r);

                float3 see = normalize(_WorldSpaceCameraPos - i.world);
                float3 up = float3(0, 1, 0);
                float steep = saturate(abs(dot(see, up)));
                float3 back = reflect(-see, up);
                if (see.y < 0.0) back.y = -back.y;      // seen from below, it mirrors the sky beneath
                float3 mirrored = sky(mul((float3x3)_ToSky, back)) * _Level;
                // Glass mirrors most at a glancing angle.
                float shine = _Reflect * (0.22 + 0.78 * pow(1.0 - steep, 3.0));

                // The grid: thin lines that keep their width on screen and fade before they shimmer.
                float2 cell = abs(frac(i.at.xz / _Spacing - 0.5) - 0.5) * _Spacing;
                float2 grain = fwidth(i.at.xz);
                float2 near = smoothstep(_LineWidth * 0.5 + grain, _LineWidth * 0.5, cell);
                float lines = max(near.x, near.y) * saturate(1.0 - max(grain.x, grain.y) * 5.0 / _Spacing);

                float3 seen = _Color.rgb + mirrored * shine + _LineColor.rgb * lines;
                seen *= (1.0 - _RoomArrive.x) * _Fade.x;
                float rim = 1.0 - smoothstep(_Radius * 0.5, _Radius, r);
            #ifndef UNITY_COLORSPACE_GAMMA
                seen = GammaToLinearSpace(saturate(seen));
            #endif
                return fixed4(seen, rim * rim);
            }
            ENDCG
        }
    }
}
