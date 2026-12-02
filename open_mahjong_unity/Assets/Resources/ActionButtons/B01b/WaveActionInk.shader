Shader "UI/Studio Ripple Pigments" {
    Properties {
        [PerRendererData] _MainTex ("Pigment weights", 2D) = "black" {}
        _WaveBase ("Base", Color) = (0,0.6,0.7,1)
        _WaveInk ("Ink", Color) = (0.05,0.15,0.2,1)
        _WaveLight ("Highlight", Color) = (0.5,0.9,1,1)
        _WavePaper ("Lettering", Color) = (0.97,1,1,1)
        _WaveShadow ("Shadow", Color) = (0.02,0.03,0.05,1)
        _WaveShadowShape ("Side reach, depth, softness, opacity", Vector) = (2.5,7,1.1,.9)
        _StencilComp ("Stencil Comparison", Float) = 8
        _Stencil ("Stencil ID", Float) = 0
        _StencilOp ("Stencil Operation", Float) = 0
        _StencilWriteMask ("Stencil Write Mask", Float) = 255
        _StencilReadMask ("Stencil Read Mask", Float) = 255
        _ColorMask ("Color Mask", Float) = 15
        [Toggle(UNITY_UI_ALPHACLIP)] _UseUIAlphaClip ("Use Alpha Clip", Float) = 0
    }
    SubShader {
        Tags { "Queue"="Transparent" "IgnoreProjector"="True" "RenderType"="Transparent" "CanUseSpriteAtlas"="True" }
        Stencil { Ref [_Stencil] Comp [_StencilComp] Pass [_StencilOp] ReadMask [_StencilReadMask] WriteMask [_StencilWriteMask] }
        Cull Off ZWrite Off ZTest [unity_GUIZTestMode]
        Blend SrcAlpha OneMinusSrcAlpha
        ColorMask [_ColorMask]
        Pass {
            CGPROGRAM
            #pragma vertex vert
            #pragma fragment frag
            #pragma multi_compile_local _ UNITY_UI_CLIP_RECT
            #pragma multi_compile_local _ UNITY_UI_ALPHACLIP
            #pragma multi_compile_local _ WAVE_PREVIEW_FILTER
            #include "UnityCG.cginc"
            #include "UnityUI.cginc"
            struct Vertex { float4 position : POSITION; fixed4 color : COLOR; float2 uv : TEXCOORD0; };
            struct Pixel { float4 position : SV_POSITION; fixed4 color : COLOR; float2 uv : TEXCOORD0; float2 local : TEXCOORD1; };
            sampler2D _MainTex;
            half4 _WaveBase, _WaveInk, _WaveLight, _WavePaper, _WaveShadow;
            float4 _WaveShadowShape;
            float4 _MainTex_TexelSize;
            float4 _ClipRect;
            Pixel vert(Vertex v) {
                Pixel o;
                o.position = UnityObjectToClipPos(v.position);
                o.local = v.position.xy;
                o.color = v.color;
                o.uv = v.uv;
                return o;
            }
            half4 frag(Pixel i) : SV_Target {
                #ifdef WAVE_PREVIEW_FILTER
                // Integrate the pigment weights over the screen pixel. A single
                // bilinear lookup aliases the narrow strokes as the gallery scrolls.
                float2 dx = ddx(i.uv) * .25;
                float2 dy = ddy(i.uv) * .25;
                half4 weights = .25h * (tex2D(_MainTex, i.uv - dx - dy) + tex2D(_MainTex, i.uv + dx - dy)
                    + tex2D(_MainTex, i.uv - dx + dy) + tex2D(_MainTex, i.uv + dx + dy));
                #else
                half4 weights = tex2D(_MainTex, i.uv);
                #endif
                half face = saturate(weights.a);
                half3 pigment = weights.rgb / max(face, 0.0001h);
                half3 color = max(0, 1 - pigment.r - pigment.g - pigment.b) * _WaveBase.rgb
                    + pigment.r * _WaveInk.rgb + pigment.g * _WaveLight.rgb + pigment.b * _WavePaper.rgb;
                // make-waves.py uses 240 x 132 cells. Model only the rounded button body,
                // independently of the overhanging text. Coordinates here run upwards.
                float2 cell = frac(i.uv * _MainTex_TexelSize.zw / float2(240,132)) * float2(240,132);
                // The backing rectangle in make-waves.py spans x=8..232 and y=9..97
                // (bottom-up), with radius 15. Extrude that entire contour downward.
                float depth = _WaveShadowShape.y;
                float radius = 15.0;
                float2 center = float2(120,53-depth*.5);
                // Side exposure grows toward the lower half; the top lip stays on the face.
                float side = _WaveShadowShape.x * smoothstep(0,1,(97-cell.y)/55.0);
                float2 q = abs(cell-center) - float2(112+side,44+depth*.5) + radius;
                float distanceToShadow = length(max(q,0)) + min(max(q.x,q.y),0) - radius;
                float2 atlasPx = i.uv * _MainTex_TexelSize.zw;
                float edge = max(max(fwidth(atlasPx.x),fwidth(atlasPx.y)), _WaveShadowShape.z);
                half shadow = (1-smoothstep(-edge*.5,edge*.5,distanceToShadow))*_WaveShadowShape.w;
                // Source-over: the two partial coverages add at the contact edge.
                half visibleShadow = shadow*(1-face);
                half alpha = face+visibleShadow;
                color = (color*face+_WaveShadow.rgb*visibleShadow)/max(alpha,0.0001h);
                alpha *= i.color.a;
                #ifdef UNITY_UI_CLIP_RECT
                alpha *= UnityGet2DClipping(i.local, _ClipRect);
                #endif
                #ifdef UNITY_UI_ALPHACLIP
                clip(alpha - 0.001h);
                #endif
                return half4(color * i.color.rgb, alpha);
            }
            ENDCG
        }
    }
}
