// Kerbin Fauna's creature shader: Unity's Standard lighting with the properties the bundle's materials use (colour texture, tint,
// smoothness, glow map), GPU instancing with a colour per animal (_Tint), plus KSP's underwater fog (UnderwaterFog.cginc), which Standard lacks. The bundle build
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
		[HideInInspector] _Poses ("Its movements (FaunaWorld.Poses.cs)", 2D) = "black" {}
		[HideInInspector] _PoseSize ("Their texture: width, height, lines a pose; 0: the mesh as it is", Vector) = (0, 0, 0, 0)
		_Tint ("Variety", Color) = (1, 1, 1, 0)   // per animal (instanced): rgb multiplies, a washes out toward light grey (Logic/Variety.cs)
	}
	SubShader
	{
		Tags { "RenderType" = "Opaque" }
		Cull [_Cull]
		CGPROGRAM
		#pragma surface surf Creature vertex:pose finalcolor:fog addshadow exclude_path:deferred
		#pragma multi_compile_instancing
		#pragma shader_feature _EMISSION
		#pragma multi_compile_local _ _ALPHATEST_ON
		#pragma multi_compile_local _ _BITTEN
		#pragma target 3.0
		#include "UnityPBSLighting.cginc"
		#include "UnderwaterFog.cginc"

		sampler2D _MainTex, _EmissionMap;
		fixed4 _Color, _EmissionColor; float _KFDay;   // _KFDay: 1 in full daylight, 0 at night (FaunaWorld.SkyLight)
		half _Glossiness, _Metallic, _Cutoff;

		UNITY_INSTANCING_BUFFER_START(Variety)
			UNITY_DEFINE_INSTANCED_PROP(half4, _Tint)
			UNITY_DEFINE_INSTANCED_PROP(float4, _Pose)   // which pose, the one it fades from, how much of that; with _BITTEN: the plane a plant is bitten off at
		UNITY_INSTANCING_BUFFER_END(Variety)

		#include "Poses.cginc"
		void pose(inout appdata_full v)
		{
			if (_PoseSize.x < 1) return;
			float4 p = UNITY_ACCESS_INSTANCED_PROP(Variety, _Pose); float3 n, m;
			float3 at = KFPose(v.texcoord3.xy, p.x, n);
			if (p.z > 0) { at = lerp(at, KFPose(v.texcoord3.xy, p.y, m), p.z); n = lerp(n, m, p.z); }
			v.vertex.xyz = at; v.normal = normalize(n);
		}

		struct Input
		{
			float2 uv_MainTex; float3 worldPos; float3 worldNormal;
			#ifdef _BITTEN
			float side : VFACE;
			#endif
		};

		// Unity's Standard. Setting o.Normal in surf instead would need tangents, which these models don't have: everything turned white (2026-12-24)
		half4 LightingCreature(SurfaceOutputStandard s, float3 viewDir, UnityGI gi)
		{
			#ifdef _BITTEN
			if (s.Alpha < 0) s.Normal = UNITY_ACCESS_INSTANCED_PROP(Variety, _Pose).xyz;
			#endif
			return LightingStandard(s, viewDir, gi);
		}
		void LightingCreature_GI(SurfaceOutputStandard s, UnityGIInput data, inout UnityGI gi) { LightingStandard_GI(s, data, gi); }

		void surf(Input IN, inout SurfaceOutputStandard o)
		{
			fixed4 c = tex2D(_MainTex, IN.uv_MainTex) * _Color;
			#ifdef _ALPHATEST_ON
			clip(c.a - _Cutoff);
			#endif
			half4 t = UNITY_ACCESS_INSTANCED_PROP(Variety, _Tint);
			o.Albedo = lerp(c.rgb * t.rgb, 0.55 + 0.45 * dot(c.rgb, half3(0.3, 0.59, 0.11)), t.a);
			#ifdef _BITTEN
			// a plant eaten down: nothing above the plane, its edge in bites as wide as a mouth, browned
			float4 cut = UNITY_ACCESS_INSTANCED_PROP(Variety, _Pose); float3 on = (IN.worldPos - unity_ObjectToWorld._m03_m13_m23) * 14, bite = abs(sin(on + float3(1, 2, 3)));
			float under = cut.w - dot(cut.xyz, IN.worldPos) - 0.12 * bite.x * bite.y * bite.z - 0.16 * abs(sin(on.x * 0.31 + 0.7) * sin(on.z * 0.27 + on.y * 0.2)); clip(under);
			o.Albedo *= lerp(half3(0.5, 0.36, 0.22), 1, smoothstep(0.005, 0.04, under));
			#ifndef _ALPHATEST_ON
			if (IN.side < 0)
			{
				// its hollow inside is seen: shown as if full, the pale flesh where the line of sight meets the plane, flecked, its rings faint
				float3 sight = IN.worldPos - _WorldSpaceCameraPos, r = IN.worldPos + sight * (cut.w - dot(cut.xyz, IN.worldPos)) / min(dot(cut.xyz, sight), -1e-4) - unity_ObjectToWorld._m03_m13_m23;
				r -= cut.xyz * dot(cut.xyz, r); float far = length(r);
				o.Albedo = t.rgb * lerp(half3(0.42, 0.47, 0.24), half3(0.66, 0.68, 0.44), 0.55 + 0.25 * sin(dot(r, float3(23, 31, 17)) + 2 * sin(dot(r, float3(-41, 19, 37)))) * sin(dot(r, float3(13, -29, 43)) + 2 * sin(dot(r, float3(47, 11, -31))))
					+ 0.12 * sin(dot(r, float3(170, 90, -130))) * sin(dot(r, float3(-110, 160, 140))) + 0.08 * sin(70 * far + 3 * sin(dot(r, float3(9, 7, -8)))));
				o.Alpha = -1;   // lit as the plane (below)
			}
			#endif
			#endif
			o.Smoothness = _Glossiness;
			o.Metallic = _Metallic;
			#ifdef _EMISSION
			// the glow fades out from 30 to 60 m: further off a glowing patch is a pixel or two, white specks on a far herd (2026-12-10)
			half nearGlow = saturate((60.0 - distance(IN.worldPos, _WorldSpaceCameraPos)) / 30.0);
			o.Emission = tex2D(_EmissionMap, IN.uv_MainTex).rgb * _EmissionColor.rgb * nearGlow * lerp(1, 0.08, _KFDay);
			#endif
			o.Emission += KFAmbient(o.Albedo, IN.worldNormal);
		}

		void fog(Input IN, SurfaceOutputStandard o, inout fixed4 color) { KFUnderwaterFog(IN.worldPos, color); }
		ENDCG

		// how each pixel of a far animal moved since the last picture, for temporal anti-aliasing (FaunaWorld.Motion.cs draws it): Unity knows that of
		// renderers only, and without it they smear when they move
		Pass
		{
			Name "KFMOTION"
			Tags { "LightMode" = "KFMotion" }
			ZTest Always ZWrite Off
			CGPROGRAM
			#pragma vertex vert
			#pragma fragment frag
			#pragma multi_compile_instancing
			#pragma target 3.0
			#include "UnityCG.cginc"
			#include "Poses.cginc"
			#include "Motion.cginc"
			UNITY_INSTANCING_BUFFER_START(Motion)
				UNITY_DEFINE_INSTANCED_PROP(float4x4, _Was)      // where it was then
				UNITY_DEFINE_INSTANCED_PROP(float4, _Pose)
				UNITY_DEFINE_INSTANCED_PROP(float4, _PoseWas)
			UNITY_INSTANCING_BUFFER_END(Motion)

			float3 At(float2 at, float4 p)
			{
				float3 n, a = KFPose(at, p.x, n);
				return p.z > 0 ? lerp(a, KFPose(at, p.y, n), p.z) : a;
			}

			KFLook vert(appdata_full v)
			{
				UNITY_SETUP_INSTANCE_ID(v);
				float4 at = float4(At(v.texcoord3.xy, UNITY_ACCESS_INSTANCED_PROP(Motion, _Pose)), 1), before = float4(At(v.texcoord3.xy, UNITY_ACCESS_INSTANCED_PROP(Motion, _PoseWas)), 1);
				return KFMoved(mul(unity_ObjectToWorld, at), mul(UNITY_ACCESS_INSTANCED_PROP(Motion, _Was), before));
			}
			ENDCG
		}
	}
	FallBack "Diffuse"
}
