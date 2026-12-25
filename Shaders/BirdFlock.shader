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

		fixed4 _Color;
		half _Gloss, _Cutoff;
		sampler2D _MainTex;
		#include "UnderwaterFog.cginc"
		#include "Variety.cginc"   // each bird's own size and shade
		#include "BirdPose.cginc"

		void setup()
		{
		#ifdef UNITY_PROCEDURAL_INSTANCING_ENABLED
			unity_ObjectToWorld = float4x4(1, 0, 0, 0, 0, 1, 0, 0, 0, 0, 1, 0, 0, 0, 0, 1);
			unity_WorldToObject = unity_ObjectToWorld;
		#endif
		}

		struct Input { float2 tex; float3 worldPos; float3 worldNormal; float3 tint; };

		void vert(inout appdata_full v, out Input o)
		{
			UNITY_INITIALIZE_OUTPUT(Input, o);
		#ifdef UNITY_PROCEDURAL_INSTANCING_ENABLED
			uint bird = _Visible[(uint)_VisBase + unity_InstanceID];
		#else
			uint bird = 0;
		#endif
			float3 pos, n; KFBird(v.vertex.xyz, v.texcoord, v.texcoord1, bird, pos, n);
			o.tex = v.texcoord.xy; o.tint = KFTint(bird);
			v.vertex = float4(pos, 1); v.normal = n;   // in the world already
		}

		void surf(Input IN, inout SurfaceOutputStandard o)
		{
			fixed4 c = tex2D(_MainTex, IN.tex);
			#ifdef _ALPHATEST_ON
			if (_Model > 0.5) clip(c.a - _Cutoff);
			#endif
			o.Albedo = (_Model > 0.5 ? c.rgb : _Color.rgb) * IN.tint;
			o.Smoothness = _Gloss;
			o.Emission = KFAmbient(o.Albedo, IN.worldNormal);
		}
		void fog(Input IN, SurfaceOutputStandard o, inout fixed4 color) { KFUnderwaterFog(IN.worldPos, color); }
		ENDCG

		// how each pixel of a bird moved since the last picture (FaunaWorld.Motion.cs): its way through the air, not its wingbeat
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
			#include "BirdPose.cginc"
			#include "Motion.cginc"
			float4x4 _ToWorldWas; float _Since;   // the flock's frame then; s since the last picture
			void setup() { }
			KFLook vert(appdata_full v)
			{
				UNITY_SETUP_INSTANCE_ID(v);
				#ifdef UNITY_PROCEDURAL_INSTANCING_ENABLED
				uint bird = _Visible[(uint)_VisBase + unity_InstanceID];
				#else
				uint bird = 0;
				#endif
				float3 pos, n; KFBird(v.vertex.xyz, v.texcoord, v.texcoord1, bird, pos, n);
				// all of it as its middle: how far it turned since doesn't show
				float4 p = _Pos[bird]; float3 was = p.xyz - (p.w < 1.5 ? _Vel[bird].xyz * _Since : 0);
				return KFMoved(float4(pos, 1), float4(pos + mul(_ToWorldWas, float4(was, 1)).xyz - mul(_ToWorld, float4(p.xyz, 1)).xyz, 1));
			}
			ENDCG
		}
	}
}
