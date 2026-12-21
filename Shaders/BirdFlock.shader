// The GPU flock's birds (Kerbin Fauna). Near: the species' own model, animated from a vertex animation texture (_VAT, made by
// fauna-tools/bird_to_json.py: one column per vertex, rows = frames of the clips fly 16, glide 1, idle 16, eat 12, walk 12, positions
// then normals, in body lengths in the bird frame x forward, y left, z up); each vertex finds its column in uv2.x. A bird blends from
// its last clip into its new one (BirdFlock.compute _Anim). Far: four triangles, wing tips beating with the flap (uv.x 1 marks them).
// Faced along its flight (pitched with its climb, banked into its turns), level on the ground. Standard lighting, shadows.
Shader "KerbinFauna/BirdFlock"
{
	Properties
	{
		_Color ("Far colour", Color) = (0.18, 0.17, 0.12, 1)
		_MainTex ("Colour", 2D) = "white" {}
		_Gloss ("Smoothness", Range(0, 1)) = 0.2
		_Cutoff ("See-through below", Range(0, 1)) = 0.5
		_Vary ("Colour variation", Float) = 1
		_Tint ("Variant colour", Color) = (1, 1, 1, 1)
	}
	SubShader
	{
		Tags { "RenderType" = "Opaque" }
		Cull Off   // the flock frame to world mirrors (z up vs Unity's y up: the winding turns round), and the wings are single sheets
		CGPROGRAM
		// noforwardadd: lights besides the sun (a craft's floodlights) light the birds per vertex, not with another pass over every bird
		#pragma surface surf Standard vertex:vert finalcolor:fog addshadow exclude_path:deferred noforwardadd
		#pragma instancing_options procedural:setup
		#pragma multi_compile_local _ _ALPHATEST_ON   // an imported bird with see-through parts
		#pragma target 4.5
		#pragma only_renderers d3d11

		#ifdef SHADER_TARGET_SURFACE_ANALYSIS
		float4 _Pos[1], _Vel[1], _Anim[1]; float _Roll[1]; uint _Visible[1];
		#else
		StructuredBuffer<float4> _Pos, _Vel, _Anim;
		StructuredBuffer<float> _Roll;
		StructuredBuffer<uint> _Visible;
		Texture2D<float4> _VAT;
		#endif
		float4x4 _ToWorld;
		float _Scale, _Ahead, _Model, _VisBase;
		fixed4 _Color;
		half _Gloss, _Cutoff;
		sampler2D _MainTex;
		#include "UnderwaterFog.cginc"
		#include "Variety.cginc"   // each bird's own size and shade

		#define FRAMES 57
		static const float clipStart[5] = { 0, 16, 17, 33, 45 };
		static const float clipFrames[5] = { 16, 1, 16, 12, 12 };

		void setup()
		{
		#ifdef UNITY_PROCEDURAL_INSTANCING_ENABLED
			unity_ObjectToWorld = float4x4(1, 0, 0, 0, 0, 1, 0, 0, 0, 0, 1, 0, 0, 0, 0, 1);
			unity_WorldToObject = unity_ObjectToWorld;
		#endif
		}

		// a vertex in a clip at a phase (0..1, looping; between frames linear)
		void Pose(float clip, float phase, uint vid, out float3 pos, out float3 nrm)
		{
			pos = 0; nrm = float3(0, 0, 1);
		#ifndef SHADER_TARGET_SURFACE_ANALYSIS
			uint c = (uint)clip;
			float n = clipFrames[c], f = frac(phase) * n, f0 = floor(f), t = f - f0;
			int r0 = (int)(clipStart[c] + f0), r1 = (int)(clipStart[c] + fmod(f0 + 1, n));
			pos = lerp(_VAT.Load(int3(vid, r0, 0)).xyz, _VAT.Load(int3(vid, r1, 0)).xyz, t);
			nrm = lerp(_VAT.Load(int3(vid, r0 + FRAMES, 0)).xyz, _VAT.Load(int3(vid, r1 + FRAMES, 0)).xyz, t);
		#endif
		}

		struct Input { float2 tex; float3 worldPos; float3 tint; };

		void vert(inout appdata_full v, out Input o)
		{
			UNITY_INITIALIZE_OUTPUT(Input, o);
		#ifdef UNITY_PROCEDURAL_INSTANCING_ENABLED
			uint bird = _Visible[(uint)_VisBase + unity_InstanceID];
		#else
			uint bird = 0;
		#endif
			float4 p = _Pos[bird], vel = _Vel[bird], an = _Anim[bird];
			bool air = p.w < 1.5;
			if (air) p.xyz += vel.xyz * _Ahead;
			float3 local, nrm;
			if (_Model > 0.5)
			{
				uint vid = (uint)(v.texcoord1.x + 0.5);
				float3 a, na, b, nb;
				Pose(an.x, vel.w, vid, a, na);
				if (an.w < 0.999) { Pose(an.y, an.z, vid, b, nb); local = lerp(b, a, an.w); nrm = normalize(lerp(nb, na, an.w) + 1e-6); }   // the old clip only while it blends out: half the texture reads otherwise
				else { local = a; nrm = normalize(na + 1e-6); }
			}
			else
			{
				// the far bird: tips up and down with the flap, level gliding, folded along the back on the ground
				local = v.vertex.xyz; nrm = float3(0, 0, 1);
				if (v.texcoord.x > 0.5)
				{
					float side = sign(local.y);
					if (an.x == 0) { float s = sin(vel.w * 6.2832); local.z += s * 0.45; local.y = side * 0.95 * sqrt(1 - 0.2 * s * s); }
					else if (an.x >= 2) local = float3(-0.3, side * 0.12, 0.2);
				}
			}
			o.tex = v.texcoord.xy; o.tint = KFTint(bird);
			// its axes: along its flight (pitched with the climb, at most 35 degrees), level on the ground; banked into turns
			float hl = length(vel.xy);
			float2 h = hl > 1e-7 ? vel.xy / hl : float2(1, 0);
			float pitch = air ? clamp(atan2(vel.z, max(hl, 0.5)), -0.6, 0.6) : 0;
			float3 f = float3(h * cos(pitch), sin(pitch));
			float3 left = float3(-h.y, h.x, 0);
			float3 up = cross(f, left);
			float bank = air ? _Roll[bird] : 0, cb = cos(bank), sb = sin(bank);
			float3 l2 = left * cb - up * sb; up = up * cb + left * sb; left = l2;
			float3 pos = p.xyz + (f * local.x + left * local.y + up * local.z) * _Scale * KFSize(bird);
			v.vertex = mul(unity_WorldToObject, mul(_ToWorld, float4(pos, 1)));
			float3 n = f * nrm.x + left * nrm.y + up * nrm.z;   // outward normals: a mirroring frame maps them as it maps the surface, no flip
			v.normal = normalize(mul((float3x3)unity_WorldToObject, mul((float3x3)_ToWorld, n)));
		}

		void surf(Input IN, inout SurfaceOutputStandard o)
		{
			fixed4 c = tex2D(_MainTex, IN.tex);
			#ifdef _ALPHATEST_ON
			if (_Model > 0.5) clip(c.a - _Cutoff);
			#endif
			o.Albedo = (_Model > 0.5 ? c.rgb : _Color.rgb) * IN.tint;
			o.Smoothness = _Gloss;
		}
		void fog(Input IN, SurfaceOutputStandard o, inout fixed4 color) { KFUnderwaterFog(IN.worldPos, color); }
		ENDCG
	}
}
