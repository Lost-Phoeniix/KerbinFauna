// The Tithers of a nest (FaunaWorld.Nest.cs): one mesh holds hundreds of them, this shader puts each on its trail. Where one is follows from
// the metres walked since the start (_Walked) alone. A foot on the ground stays on its spot while the body moves on over it, by construction.
Shader "KerbinFauna/Crawlers"
{
	Properties { _MainTex ("Colour", 2D) = "white" {} }
	SubShader
	{
		Tags { "RenderType" = "Opaque" }
		Cull Off
		CGPROGRAM
		#pragma surface surf Standard finalcolor:fog vertex:vert exclude_path:deferred
		#pragma target 3.0
		#include "UnderwaterFog.cginc"

		float4 _Path[64];        // the trail's middle line, points equally far apart (m, in the nest's frame)
		float4 _Trail;           // points, length (m), half the walkable width (m), share of the walkers that are out (0..1)
		float4 _Across;          // the surface across the trail: slope and curve (height = x * (slope + curve * x)), the walkers' size, 1: guards (all one way round, wide apart)
		float _Walked, _Light;

		struct Input { float3 tint; float3 worldPos; float3 worldNormal; };

		// v.vertex: the point on the walker (m, z forward); color: its colour, a: 1 for what it carries home
		// texcoord: start along the trail, its place across it; texcoord1: 0..1 which share it belongs to, pace; texcoord2: the leg's place in the step (-1: body), 1 at the foot
		void At(float s, float x, out float3 p, out float3 fwd, out float3 side, out float3 up)
		{
			float n = _Trail.x - 1, u = clamp(s / _Trail.y, 0, 0.9999) * n; int i = (int)u; float f = u - i;
			float3 a = _Path[max(i - 1, 0)].xyz, b = _Path[i].xyz, c = _Path[i + 1].xyz, d = _Path[min(i + 2, (int)n)].xyz;
			// through the points, smooth in direction (Catmull-Rom): no jerk of the body at each
			float3 m0 = (c - a) * 0.5, m1 = (d - b) * 0.5; float f2 = f * f, f3 = f2 * f;
			p = (2 * f3 - 3 * f2 + 1) * b + (f3 - 2 * f2 + f) * m0 + (3 * f2 - 2 * f3) * c + (f3 - f2) * m1;
			fwd = normalize((6 * f2 - 6 * f) * (b - c) + (3 * f2 - 4 * f + 1) * m0 + (3 * f2 - 2 * f) * m1);
			side = normalize(cross(float3(0, 1, 0), fwd));
			p += side * x; p.y += x * (_Across.x + _Across.y * x);
			side = normalize(side + float3(0, _Across.x + 2 * _Across.y * x, 0)); up = cross(fwd, side);
		}

		void vert(inout appdata_full v, out Input o)
		{
			UNITY_INITIALIZE_OUTPUT(Input, o);
			float guard = _Across.w, home = guard < 0.5 && frac(v.texcoord1.x * 7.31) < 0.5 ? 1 : 0, size = _Across.z * (0.8 + 0.4 * frac(v.texcoord1.x * 13.7));
			// paces in sixteenths, so that _Walked can start again at 16 lengths without a jump
			float pace = 1 + floor(v.texcoord1.y * 7 - 3) / 16, gone = frac(v.texcoord.x + _Walked * pace / _Trail.y) * _Trail.y, s = home > 0.5 ? _Trail.y - gone : gone;
			// homeward ones keep to the middle, outward ones to both sides; each weaves a little
			float r = v.texcoord.y * 2 - 1, lane = guard > 0.5 ? r : home > 0.5 ? r * 0.4 : (r < 0 ? -1 : 1) * (0.35 + 0.6 * abs(r));
			float w1 = 5 + 4 * frac(v.texcoord1.x * 3.3), w2 = 11 + 5 * frac(v.texcoord1.x * 5.9), ph = v.texcoord1.x * 60;
			float amp = guard > 0.5 ? 0.12 : 0.025, x = lane * _Trail.z * 0.9 + amp * (sin(s * w1 * 0.3 + ph) + 0.4 * sin(s * w2 * 0.3 + ph * 2));
			float dx = amp * 0.3 * (w1 * cos(s * w1 * 0.3 + ph) + 0.4 * w2 * cos(s * w2 * 0.3 + ph * 2));
			float3 p, fwd, side, up; At(s, x, p, fwd, side, up);
			float dir = home > 0.5 ? -1 : 1;
			float3 ahead = normalize(fwd + side * dx) * dir, right = normalize(cross(up, ahead));
			// in and out of the hole at each end; those not out now are nowhere
			float out1 = saturate(min(s, _Trail.y - s) / 0.25) * step(v.texcoord1.x, _Trail.w);
			float3 q = v.vertex.xyz * size;
			if (v.texcoord2.x >= 0)
			{
				// two sets of three legs in turn: half the cycle a foot stands (it falls back under the body as fast as that walks on), half it swings
				float stride = 0.075 * size, c = frac(gone / stride + v.texcoord2.x), stand = step(c, 0.5), k = stand > 0.5 ? c * 2 : 2 - c * 2;
				float reach = stride * 0.5 * (0.5 - k), lift = stand > 0.5 ? 0 : 0.012 * size * sin(3.14159 * (c * 2 - 1));
				q.z += reach * v.texcoord2.y; q.y += lift * v.texcoord2.y;
			}
			else q.y += 0.0015 * size * sin(gone / (0.0375 * size) * 6.2832);
			if (v.color.a > 0.5) out1 *= home * step(0.35, frac(v.texcoord1.x * 23.1));   // two in three carry something home
			p += (right * q.x + up * q.y + ahead * q.z) * out1;
			v.vertex.xyz = p; v.normal = normalize(right * v.normal.x + up * v.normal.y + ahead * v.normal.z);
			o.tint = v.color.rgb * (0.8 + 0.4 * frac(v.texcoord1.x * 31.7));
			if (v.color.a > 0.5) o.tint = lerp(float3(0.42, 0.10, 0.07), float3(0.30, 0.40, 0.12), step(0.4, frac(v.texcoord1.x * 41.3)));
		}

		void surf(Input IN, inout SurfaceOutputStandard o)
		{
			o.Albedo = IN.tint; o.Smoothness = 0.55; o.Metallic = 0; o.Emission = KFAmbient(o.Albedo, IN.worldNormal);
		}
		void fog(Input IN, SurfaceOutputStandard o, inout fixed4 color) { KFUnderwaterFog(IN.worldPos, color); }
		ENDCG
	}
	FallBack Off
}
