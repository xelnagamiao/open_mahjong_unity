Shader "UI/CountdownPixelCoverage" {
 Properties {
   [PerRendererData] _MainTex ("Glyph coverage", 2D) = "white" {}
   _StencilComp ("Stencil comparison", Float) = 8
   _Stencil ("Stencil ID", Float) = 0
   _StencilOp ("Stencil operation", Float) = 0
   _StencilWriteMask ("Stencil write mask", Float) = 255
   _StencilReadMask ("Stencil read mask", Float) = 255
   _ColorMask ("Color mask", Float) = 15
 }
 SubShader {
  Tags { "Queue"="Transparent" "RenderType"="Transparent" "IgnoreProjector"="True" }
  Stencil { Ref [_Stencil] Comp [_StencilComp] Pass [_StencilOp] ReadMask [_StencilReadMask] WriteMask [_StencilWriteMask] }
  Cull Off ZWrite Off ZTest [unity_GUIZTestMode]
  Blend SrcAlpha OneMinusSrcAlpha
  ColorMask [_ColorMask]
  Pass {
   CGPROGRAM
   #pragma target 3.0
   #pragma vertex vert
   #pragma fragment frag
   #pragma multi_compile_local _ UNITY_UI_CLIP_RECT
   #include "UnityCG.cginc"
   #include "UnityUI.cginc"
   float4 _ClipRect;
   struct Input { float4 vertex : POSITION; float4 color : COLOR; float2 uv : TEXCOORD0; };
   struct Pixel { float4 pos : SV_POSITION; float4 color : COLOR; float2 uv : TEXCOORD0; float2 localPos : TEXCOORD1; };
   sampler2D _MainTex;
   float _UIVertexColorAlwaysGammaSpace;
   Pixel vert(Input v) {
      Pixel p;
      p.pos = UnityObjectToClipPos(v.vertex);
      p.uv = v.uv;
      p.localPos = v.vertex.xy;
      p.color = v.color;
      #ifndef UNITY_COLORSPACE_GAMMA
      if (_UIVertexColorAlwaysGammaSpace > 0.5) p.color.rgb = GammaToLinearSpace(v.color.rgb);
      #endif
      return p;
   }
   half4 frag(Pixel p) : SV_Target {
      float2 dx = ddx(p.uv), dy = ddy(p.uv);
      half coverage = 0;
      // Integrate only the projected area of this screen pixel.
      [unroll] for (int y=0; y<4; y++) {
         [unroll] for (int x=0; x<4; x++) {
            float2 offset = ((x + 0.5) * 0.25 - 0.5) * dx + ((y + 0.5) * 0.25 - 0.5) * dy;
            coverage += tex2Dlod(_MainTex, float4(p.uv + offset, 0, 0)).a;
         }
      }
      #ifdef UNITY_UI_CLIP_RECT
      coverage *= UnityGet2DClipping(p.localPos,_ClipRect);
      #endif
      return half4(p.color.rgb, p.color.a * coverage * (1.0h / 16.0h));
   }
   ENDCG
  }
 }
}

