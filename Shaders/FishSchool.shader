// The GPU school's fish (Kerbin Fauna): one mesh holds every fish, each vertex knows its fish (uv.z) and where it lies along the
// body (uv.x: 0 tail .. 1 nose). The vertex reads that fish's position and velocity (FishSchool.compute), faces it along the velocity,
// and bends the rear of the body in a travelling wave (tail beat from the phase in _Vel.w). Standard lighting, so the sun, shadows
// and KSP's deferred mods treat it like any surface. _Glow: a bright stripe along the flank (uv.y near 0.5).
Shader "KerbinFauna/FishSchool"
{
	Properties
	{
		_Color ("Body", Color) = (0.05, 0.1, 0.12, 1)   // as the lumenfin model's texture: the tiers must not change colour
		_Belly ("Belly", Color) = (0.1, 0.16, 0.18, 1)
		_Glow ("Stripe glow", Color) = (0.2, 0.9, 1, 1)
		_Gloss ("Smoothness", Range(0, 1)) = 0.6
		_MainTex ("Model colour", 2D) = "white" {}
		_EmissionMap ("Model glow", 2D) = "black" {}
		_Cutoff ("See-through below", Range(0, 1)) = 0.5
		_Vary ("Colour variation", Float) = 1
		_Tint ("Variant colour", Color) = (1, 1, 1, 1)
	}
	SubShader
	{
		Tags { "RenderType" = "Opaque" }
		Cull Off   // the school frame to world may mirror (z up vs Unity's y up): the normal is turned by the mapping's sign below
		CGPROGRAM
		#pragma surface surf Standard vertex:vert finalcolor:fog addshadow exclude_path:deferred
		#pragma instancing_options procedural:setup   // DrawMeshInstancedIndirect: one instance per visible fish
		#pragma multi_compile_local _ _ALPHATEST_ON   // an imported fish with see-through fins
		#pragma target 4.5
		#pragma only_renderers d3d11

		fixed4 _Color, _Belly, _Glow;
		half _Gloss;
		sampler2D _MainTex, _EmissionMap;
		half _Cutoff;
		float _Model, _GlowGain;   // per draw (FishSchool): 1 for the species' own model, textured
		#include "UnderwaterFog.cginc"   // KSP's underwater fog
		#include "Variety.cginc"   // each fish's own size and shade
		#include "FishPose.cginc"

		// the vertex works in world space already: identity object matrices
		void setup()
		{
		#ifdef UNITY_PROCEDURAL_INSTANCING_ENABLED
			unity_ObjectToWorld = float4x4(1, 0, 0, 0, 0, 1, 0, 0, 0, 0, 1, 0, 0, 0, 0, 1);
			unity_WorldToObject = unity_ObjectToWorld;
		#endif
		}

		struct Input { float along; float side; float2 tex; float3 worldPos; float3 worldNormal; float3 tint; };

		void vert(inout appdata_full v, out Input o)
		{
			UNITY_INITIALIZE_OUTPUT(Input, o);
		#ifdef UNITY_PROCEDURAL_INSTANCING_ENABLED
			uint fish = _Visible[(uint)_VisBase + unity_InstanceID];
		#else
			uint fish = 0;
		#endif
			float3 pos, n;
			KFFish(v.vertex.xyz, v.normal, fish, o.along, pos, n); o.tint = KFTint(fish);
			o.side = saturate(0.5 + v.vertex.z * 2.5); o.tex = v.texcoord.xy;
			v.vertex = mul(unity_WorldToObject, mul(_ToWorld, float4(pos, 1)));
			float3x3 m3 = (float3x3)_ToWorld;
			n *= sign(determinant(m3));
			v.normal = normalize(mul((float3x3)unity_WorldToObject, mul((float3x3)_ToWorld, n)));
		}

		void surf(Input IN, inout SurfaceOutputStandard o)
		{
			if (_Model > 0.5)
			{
				bool eye = IN.tex.x < -0.5;
				fixed4 c = tex2D(_MainTex, IN.tex);
				#ifdef _ALPHATEST_ON
				if (!eye) clip(c.a - _Cutoff);
				#endif
				o.Albedo = eye ? 0.02 : c.rgb * IN.tint;
				o.Emission = eye ? 0 : tex2D(_EmissionMap, IN.tex).rgb * _GlowGain;
				o.Smoothness = eye ? 0.95 : _Gloss;
				o.Metallic = 0.1;
				o.Emission += KFAmbient(o.Albedo, IN.worldNormal);
				return;
			}
			float belly = saturate((0.35 - IN.side) * 4);
			o.Albedo = lerp(_Color.rgb, _Belly.rgb, belly) * IN.tint;
			float stripe = saturate(1 - abs(IN.side - 0.55) * 14) * saturate(IN.along * 3);
			o.Emission = _Glow.rgb * stripe;
			o.Smoothness = lerp(_Gloss, 0.85, belly);   // a wet, silvery flank and belly: they flash as the fish roll
			o.Metallic = lerp(0.1, 0.45, belly);
			o.Emission += KFAmbient(o.Albedo, IN.worldNormal);
		}
		void fog(Input IN, SurfaceOutputStandard o, inout fixed4 color) { KFUnderwaterFog(IN.worldPos, color); }
		ENDCG

		// how each pixel of a fish moved since the last picture (FaunaWorld.Motion.cs): its way through the water, not its tail beat
		Pass
		{
			Name "KFMOTION"
			Tags { "LightMode" = "KFMotion" }
			ZTest Always ZWrite Off
			CGPROGRAM
			#pragma vertex vert
			#pragma fragment frag
			#pragma multi_compile_instancing
			#pragma instancing_options procedural:setup
			#pragma target 4.5
			#pragma only_renderers d3d11
			#include "UnityCG.cginc"
			#include "Variety.cginc"
			#include "FishPose.cginc"
			#include "Motion.cginc"
			float4x4 _ToWorldWas; float _Since;   // the school's frame then; s since the last picture
			void setup() { }
			KFLook vert(appdata_full v)
			{
				UNITY_SETUP_INSTANCE_ID(v);
				#ifdef UNITY_PROCEDURAL_INSTANCING_ENABLED
				uint fish = _Visible[(uint)_VisBase + unity_InstanceID];
				#else
				uint fish = 0;
				#endif
				float along; float3 pos, n; KFFish(v.vertex.xyz, v.normal, fish, along, pos, n);
				return KFMoved(mul(_ToWorld, float4(pos, 1)), mul(_ToWorldWas, float4(pos - _Vel[fish].xyz * _Since, 1)));
			}
			ENDCG
		}
	}
}
