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

		#ifdef SHADER_TARGET_SURFACE_ANALYSIS   // the surface analysis compile has no structured buffers: stand-ins
		float4 _Pos[1], _Vel[1]; float _Roll[1]; uint _Visible[1];
		#else
		StructuredBuffer<float4> _Pos;
		StructuredBuffer<float4> _Vel;
		StructuredBuffer<uint> _Visible;
		StructuredBuffer<float> _Roll;   // its roll into the turn (FishSchool.compute)
		#endif
		float4x4 _ToWorld;   // school frame (x east, y north, z up) to world
		float _Scale, _Wave, _Ahead;   // _Ahead: seconds since the last simulation step (FishSchool.Advance)
		fixed4 _Color, _Belly, _Glow;
		half _Gloss;
		sampler2D _MainTex, _EmissionMap;
		half _Cutoff;
		float _Model, _GlowGain, _VisBase;   // _VisBase: where this draw's level starts in _Visible   // per draw (FishSchool): 1 for the species' own model, textured
		#include "UnderwaterFog.cginc"   // KSP's underwater fog
		#include "Variety.cginc"   // each fish's own size and shade

		// the vertex works in world space already: identity object matrices
		void setup()
		{
		#ifdef UNITY_PROCEDURAL_INSTANCING_ENABLED
			unity_ObjectToWorld = float4x4(1, 0, 0, 0, 0, 1, 0, 0, 0, 0, 1, 0, 0, 0, 0, 1);
			unity_WorldToObject = unity_ObjectToWorld;
		#endif
		}

		struct Input { float along; float side; float2 tex; float3 worldPos; float3 tint; };

		void vert(inout appdata_full v, out Input o)
		{
			UNITY_INITIALIZE_OUTPUT(Input, o);
		#ifdef UNITY_PROCEDURAL_INSTANCING_ENABLED
			uint fish = _Visible[(uint)_VisBase + unity_InstanceID];
		#else
			uint fish = 0;
		#endif
			float4 p = _Pos[fish];
			float4 vel = _Vel[fish];
			float k = KFSize(fish); o.tint = KFTint(fish);
			// between simulation steps: on along its velocity, the tail beat on at the compute shader's rate
			p.xyz += vel.xyz * _Ahead;
			vel.w += _Ahead * (1.5 + length(vel.xyz) / max(_Scale * k, 0.01) * 0.8);
			float along = v.vertex.x + 0.5;   // from the shape, not the uv: the model's uv is its texture's
			o.along = along; o.side = saturate(0.5 + v.vertex.z * 2.5); o.tex = v.texcoord.xy;
			// local fish shape: x forward, y left, z up (metres before _Scale); the rear half swings in a travelling wave
			float3 local = v.vertex.xyz * _Scale * k;
			float rear = saturate(1 - along * 1.6);
			local.y += sin(vel.w * 6.2832 - along * 7) * _Wave * _Scale * k * rear * rear;
			float3 f = vel.xyz;
			float fl = length(f);
			f = fl > 1e-4 ? f / fl : float3(1, 0, 0);
			float3 left = normalize(cross(float3(0, 0, 1), f) + float3(0, 1e-5, 0));
			float3 up = cross(f, left);
			// rolled a little into its turn: a silvery flank catches the light
			float bank = _Roll[fish];
			float cb = cos(bank), sb = sin(bank);
			float3 l2 = left * cb - up * sb, u2 = up * cb + left * sb;
			left = l2; up = u2;
			float3 pos = p.xyz + f * local.x + left * local.y + up * local.z;
			v.vertex = mul(unity_WorldToObject, mul(_ToWorld, float4(pos, 1)));
			float3 n = f * v.normal.x + left * v.normal.y + up * v.normal.z;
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
				o.Emission += KFAmbient(o.Albedo);
				return;
			}
			float belly = saturate((0.35 - IN.side) * 4);
			o.Albedo = lerp(_Color.rgb, _Belly.rgb, belly) * IN.tint;
			float stripe = saturate(1 - abs(IN.side - 0.55) * 14) * saturate(IN.along * 3);
			o.Emission = _Glow.rgb * stripe;
			o.Smoothness = lerp(_Gloss, 0.85, belly);   // a wet, silvery flank and belly: they flash as the fish roll
			o.Metallic = lerp(0.1, 0.45, belly);
			o.Emission += KFAmbient(o.Albedo);
		}
		void fog(Input IN, SurfaceOutputStandard o, inout fixed4 color) { KFUnderwaterFog(IN.worldPos, color); }
		ENDCG
	}
}
