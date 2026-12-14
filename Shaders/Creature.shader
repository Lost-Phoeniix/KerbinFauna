// Kerbin Fauna's creature shader: Unity's Standard lighting with the properties the bundle's materials use (colour texture, tint,
// smoothness, glow map), GPU instancing, plus KSP's underwater fog (UnderwaterFog.cginc), which Standard lacks. The bundle build
// (work/kk/unity KFFaunaBuild) gives every creature material this shader; FaunaWorld switches Standard materials of other models to it.
Shader "KerbinFauna/Creature"
{
	Properties
	{
		_Color ("Tint", Color) = (1, 1, 1, 1)
		_MainTex ("Colour", 2D) = "white" {}
		_Glossiness ("Smoothness", Range(0, 1)) = 0.25
		_Metallic ("Metallic", Range(0, 1)) = 0
		_EmissionColor ("Glow", Color) = (0, 0, 0, 1)
		_EmissionMap ("Glow map", 2D) = "white" {}
		_Cutoff ("See-through below", Range(0, 1)) = 0.5   // with _ALPHATEST_ON: fins, feathers and fur of imported models
		_Cull ("Cull", Float) = 2
	}
	SubShader
	{
		Tags { "RenderType" = "Opaque" }
		Cull [_Cull]
		CGPROGRAM
		#pragma surface surf Standard finalcolor:fog addshadow exclude_path:deferred
		#pragma multi_compile_instancing
		#pragma shader_feature _EMISSION
		#pragma multi_compile_local _ _ALPHATEST_ON
		#pragma target 3.0
		#include "UnderwaterFog.cginc"

		sampler2D _MainTex, _EmissionMap;
		fixed4 _Color, _EmissionColor;
		half _Glossiness, _Metallic, _Cutoff;

		struct Input { float2 uv_MainTex; float3 worldPos; };

		void surf(Input IN, inout SurfaceOutputStandard o)
		{
			fixed4 c = tex2D(_MainTex, IN.uv_MainTex) * _Color;
			#ifdef _ALPHATEST_ON
			clip(c.a - _Cutoff);
			#endif
			o.Albedo = c.rgb;
			o.Smoothness = _Glossiness;
			o.Metallic = _Metallic;
			#ifdef _EMISSION
			// the glow fades out from 30 to 60 m: further off a glowing patch is a pixel or two, white specks on a far herd (2026-12-10)
			half nearGlow = saturate((60.0 - distance(IN.worldPos, _WorldSpaceCameraPos)) / 30.0);
			o.Emission = tex2D(_EmissionMap, IN.uv_MainTex).rgb * _EmissionColor.rgb * nearGlow;
			#endif
			o.Emission += KFAmbient(o.Albedo);
		}

		void fog(Input IN, SurfaceOutputStandard o, inout fixed4 color) { KFUnderwaterFog(IN.worldPos, color); }
		ENDCG
	}
	FallBack "Diffuse"
}
