// The sea in a bloom of glowing plankton (GlowSea.cs; after Lingulodinium off California). The cells flash where the water is sheared:
// at the edge of a breaking wave, in the foam it leaves, at the last film on the sand, and round all that swims or drives through.
// Pass 0: the surface, own waves on a grid round the camera. Pass 1: a step of the stirred water. Pass 2: something stirs it.
Shader "KerbinFauna/GlowSea"
{
	SubShader
	{
		Tags { "Queue" = "Transparent+50" "IgnoreProjector" = "True" }
		CGINCLUDE
		#include "UnityCG.cginc"
		sampler2D _Noise, _Shore, _Stir; float4 _Shore_TexelSize;    // noise: smooth, ridges, cells, single values
		float4 _StirAt;                     // the stirred part: its middle (xz), its width
		float _ShoreWide, _Clock, _Bloom, _Period, _Tall, _Curve, _Dark;
		float4 _Rust;                       // the bloom's colour by day, lit; w: how much of it
		float4 N(float2 p) { return tex2Dlod(_Noise, float4(p, 0, 0)); }

		// how thick they float: thinning out to the rim, in patches
		float Thick(float2 p) { float r = length(p) / _Bloom; return saturate(3 * (1 - r)) * lerp(0.3, 1, smoothstep(0.35, 0.6, N(p / 700).x)); }

		// blended here: the texture unit's own steps of 1/256 showed as a hatch in the line on the sand
		float2 Bed(float2 p)
		{
			float2 u = (p / _ShoreWide + 0.5) * _Shore_TexelSize.zw - 0.5, f = frac(u); u = (floor(u) + 0.5) * _Shore_TexelSize.xy; float2 e = _Shore_TexelSize.xy;
			float2 a = tex2Dlod(_Shore, float4(u, 0, 0)).xy, b = tex2Dlod(_Shore, float4(u.x + e.x, u.y, 0, 0)).xy, c = tex2Dlod(_Shore, float4(u.x, u.y + e.y, 0, 0)).xy, d = tex2Dlod(_Shore, float4(u + e, 0, 0)).xy;
			return lerp(lerp(a, b, f.x), lerp(c, d, f.x), f.y);
		}

		struct Wave { float age, ahead, tall, next, breaks, nextBreaks, depth, bed, id; };
		float Tall(float id, float2 p) { float set = 0.7 + 0.3 * sin(id * 0.9) * sin(id * 0.37 + 1); return _Tall * set * (0.45 + 0.9 * N(p / 260 + id * 0.173).x); }
		Wave Front(float2 p)
		{
			Wave w; float2 s = Bed(p); w.bed = s.x; w.depth = max(0, -s.x);
			// a front is never a clean line, and it reaches one end of a beach seconds before the other: some of the shore is always alight
			float t = s.y + 11 * (tex2Dlod(_Noise, float4(p / 230, 0, 4)).x - 0.5) + 0.35 * (N(p / 37).x - 0.5), at = (_Clock + t) / _Period; w.id = floor(at);
			w.age = (at - w.id) * _Period; w.ahead = _Period - w.age;
			w.tall = Tall(w.id, p); w.next = Tall(w.id + 1, p);
			float far = step(s.y, 1000), early = 2.7 * (0.55 + 0.9 * N(p / 85 + w.id * 0.41).x);   // no shore, no breakers; it topples here and there first
			w.breaks = far * smoothstep(w.tall * early, w.tall * early * 0.7, w.depth); w.nextBreaks = far * smoothstep(w.next * early, w.next * early * 0.7, w.depth);
			w.tall *= far; w.next *= far;
			return w;
		}
		float Height(Wave w)
		{
			float most = 0.6 * w.depth + 0.06;   // a broken wave shrinks with the depth
			return max(min(w.tall, most) * exp(-w.age / 0.8), min(w.next, most) * exp(-w.ahead / 0.3)) * smoothstep(9, 2, w.depth);
		}
		ENDCG

		Pass
		{
			ZTest Always ZWrite Off Cull Off   // tested by itself, against the depth of the solid things: the sea drawn by the game has waves of its own and cut holes into ours
			Blend One OneMinusSrcAlpha
			ColorMask RGB
			CGPROGRAM
			#pragma vertex vert
			#pragma fragment frag
			#pragma target 3.0
			float4 _Middle; float _Wider;   // where the grid's middle is (xz); how much wider than made
			float4 _LocalCameraDir; float _UnderwaterAlbedoDistanceScalar;
			UNITY_DECLARE_DEPTH_TEXTURE(_CameraDepthTexture);
			struct v2f { float4 pos : SV_POSITION; float3 at : TEXCOORD0; float3 world : TEXCOORD1; float4 screen : TEXCOORD2; };
			v2f vert(float4 v : POSITION)
			{
				v2f o; float2 p = v.xz * _Wider + _Middle.xz; Wave w = Front(p);
				float y = max(Height(w), w.bed > 0 ? w.bed + 0.03 : 0) - dot(p, p) * _Curve;
				o.at = float3(p.x, y, p.y); o.world = mul(unity_ObjectToWorld, float4(o.at, 1)).xyz;
				o.pos = UnityWorldToClipPos(o.world);
				o.screen = ComputeScreenPos(o.pos); o.screen.z = -mul(UNITY_MATRIX_V, float4(o.world, 1)).z;
				return o;
			}
			// foam as lace: thin walls round holes that grow as it ages
			float Lace(float2 p, float age, float id, float plain)
			{
				float2 q = p + 1.1 * (N(p / 11 + id * 0.31).xy - 0.5);
				float a = N(q / 5.1 + id * 0.27).z, b = N(q / 2.3 - id * 0.19).z, open = saturate(age / 2.2);
				float lace = smoothstep(0.25 + 0.5 * open, 0.95, 1 - a) * 0.65 + smoothstep(0.35 + 0.45 * open, 1, 1 - b) * 0.55 + 0.35 * (1 - open);
				return lerp(lace, 0.84 - 0.77 * open, plain);   // holes smaller than a pixel: what they come to
			}
			float4 frag(v2f i) : SV_Target
			{
				float2 p = i.at.xz; float r = length(p) / _Bloom; if (r >= 1) discard;
				// something solid nearer than the water hides it, unless that lies as low as the water does: bumps in the sand, a hull's foot
				float nearer = LinearEyeDepth(SAMPLE_DEPTH_TEXTURE_PROJ(_CameraDepthTexture, UNITY_PROJ_COORD(i.screen))) / i.screen.z, eyeHigh = mul(unity_WorldToObject, float4(_WorldSpaceCameraPos, 1)).y;
				float d = length(_WorldSpaceCameraPos - i.world), shown = nearer >= 1 ? 1 : eyeHigh < 0 ? 0 : smoothstep(0.35, 0.12, (lerp(eyeHigh, i.at.y, nearer) - i.at.y) / clamp(d * d / 90000, 1, 200)); if (shown <= 0) discard;   // from far off depths are coarse: at 1 km the sea itself hid it
				Wave w = Front(p); float thick = Thick(p), light = 0, fine = N(p / 1.7 + _Clock * 0.03).x;
				float water = smoothstep(0.12, -0.02, w.bed); float2 g = p / 0.035; float px = max(length(ddx(g)), length(ddy(g)));
				// m of water in a pixel. From far off the lines of light are thinner than that: drawn wider, and hardly fainter
				float foot = 0.035 * min(length(ddx(g)), length(ddy(g))), soft = max(1, foot / 0.4), faint = pow(soft, -0.25), plain = saturate(foot * 1.5 - 0.5);
				UNITY_BRANCH if (_Dark > 0) {   // by day none of it shows
				// the breaking edge, ragged; round it the water itself is lit
				float rag = 0.55 + 0.9 * N(p / 3.1 + w.id * 0.7).y, late = w.age - 0.22 * N(p / 2.2 + w.id * 0.3).x;
				float edge = faint * (w.breaks * exp(-abs(late) / (0.13 * soft)) * rag + w.nextBreaks * exp(-w.ahead / (0.09 * soft)) * 0.8);
				float foam = w.breaks * (exp(-w.age / 1.9) + 0.6 * exp(-w.age / 6)) * Lace(p, w.age, w.id, plain) * smoothstep(0, 0.15, w.age), halo = w.breaks * exp(-w.age / 1.6) + w.nextBreaks * exp(-w.ahead / 0.4);
				// just before it breaks only the crest's ridge shows, faint
				float ridge = 0.12 * smoothstep(w.tall * 5, w.tall * 2, w.depth) * exp(-min(w.age, w.ahead) / 0.16) * N(p / 6 + w.id).y;
				light += water * (2.2 * edge * smoothstep(0, 0.25, w.tall) + 1.15 * foam + 0.34 * halo * (0.6 + 0.8 * N(p / 9 + w.id).x) + ridge);
				// the last film runs up the sand and back; its edge is the brightest line, the wet sand keeps a few sparks
				float run = saturate(w.age / (0.75 * _Period)), up = w.tall * 0.4 * 4 * run * (1 - run) * (0.6 + 0.8 * N(p / 95 + w.id * 0.21).x) + 0.05 * (N(p / 21 + w.id * 0.33).x - 0.5), over = up - max(w.bed, 0);
				float sand = smoothstep(-0.06, 0.02, w.bed);
				light += sand * (faint * exp(-abs(over) / (0.012 * soft)) * (run < 0.5 ? 1.6 : 0.35) * rag + step(0, over) * exp(-w.age / 2) * 0.7 * Lace(p * 1.6, w.age, w.id, plain));
				// far out: here and there a small crest topples
				float2 gust = p / 23 + _Clock * float2(0.021, 0.013); float cap = smoothstep(0.80, 0.97, N(gust).x * 0.6 + 0.5 * N(p / 71 - _Clock * 0.011).x) * N(p / 4 + _Clock * 0.05).y;
				light += 0.5 * cap * smoothstep(1.5, 4, w.depth);
				// each ripple a breath of light, seen only from near by
				light += 0.02 * water * N(p / 2.6 + _Clock * float2(0.04, -0.03)).y * saturate(1.5 - d / 60);
				// what is stirred: young light in threads, old in clouds
				float2 at = (p - _StirAt.xy) / _StirAt.z; float2 in2 = abs(at);
				if (max(in2.x, in2.y) < 0.5)
				{
					float4 e = tex2Dlod(_Stir, float4(at + 0.5, 0, log2(max(1, foot * 1024 / _StirAt.z)))) * sqrt(max(1, foot)); float fade = saturate(10 * (0.5 - max(in2.x, in2.y)));
					float thread = N(p / 2.9 + 0.06 * e.xy).y + 0.5 * N(p / 0.9).y, cloud = 0.35 + 0.9 * N(p / 3.3 + _Clock * 0.02).x;
					light += fade * (1.5 * e.x * (0.3 + 0.9 * thread) + 0.5 * e.y * cloud) * smoothstep(_Tall * 0.8, _Tall * 0.2, w.bed);
				}
				// single cells, near by: grains that go on and off
				float near = saturate(1.5 - d / 9);
				if (near > 0 && light > 0.02)
				{
					float2 cell = floor(g); float4 h = N((cell + 0.5) / 256), h2 = N((cell + float2(37.5, 11.5)) / 256);
					float far = length(g - cell - 0.25 - 0.5 * float2(h.w, h2.w)), wide = max(0.16, 0.7 * px);
					light += near * step(0.93, N((cell + float2(91.5, 53.5)) / 256).w) * smoothstep(wide, 0.3 * wide, far) * saturate(0.16 / wide) * saturate(light * 3) * (0.5 + 0.5 * sin(_Clock * 9 + h.w * 900)) * 2;
				}
				}
				light *= 1 + 1.5 * saturate(foot * 0.6 - 0.1);
				light = 1.9 * (1 - exp(-light / 1.9)) * thick * _Dark * (0.8 + 0.4 * fine);   // never burnt out to white
				// deep blue where weak, cyan where strong, nearly white in the brightest edge
				float3 c = float3(0.01, 0.16, 0.62) * light + float3(0.02, 0.42, 0.55) * light * light + float3(0.10, 0.12, 0.08) * light * light * light;
				c = 1 - exp(-c);
				float rust = _Rust.w * thick * saturate(-w.bed / 1.5) * (0.5 + 0.7 * N(p / 90).x) * (0.6 + 0.6 * N(p / 21).x) * exp(-d / 10000);   // no haze lies over it here
				if (_LocalCameraDir.w > 0.5) c *= 1 - saturate(1.25 * d * _UnderwaterAlbedoDistanceScalar);
				// at night the sea itself is nearly black, shallow too, and the sand is dark as far up as it is wet: the light needs that beside it
				float wet = smoothstep(_Tall * 0.42, _Tall * 0.1, w.bed), body = _LocalCameraDir.w > 0.5 ? 0 : _Dark * saturate(4 * (1 - r)) * wet * (0.45 + 0.45 * water * (1 - exp(-1.6 * w.depth))) * saturate(1.3 - d / 900);   // from high up it would be a dark blot on the sea
				return shown * float4(c + _Rust.rgb * rust + float3(0.002, 0.005, 0.010) * body, 1 - (1 - saturate(rust)) * (1 - body));
			}
			ENDCG
		}

		// a step of the stirred water. x: cells flashing now; y: their afterglow; z: how tired they are
		Pass
		{
			Tags { "LightMode" = "Step" }   // no camera draws it by itself
			ZTest Always ZWrite Off Cull Off
			CGPROGRAM
			#pragma vertex vert_img
			#pragma fragment frag
			#pragma target 3.0
			float2 _Moved; float _Dt;   // the window moved on by this part of its width
			float4 Was(float2 u) { return tex2Dlod(_Stir, float4(u, 0, 0)); }
			float4 frag(v2f_img i) : SV_Target
			{
				float2 p = (i.uv - 0.5) * _StirAt.z + _StirAt.xy, e = float2(0.35, 0);
				// it curls: along the lines of equal value of a slow noise
				float a = N(p / 23 + _Clock * 0.007).x, dx = N((p + e.xy) / 23 + _Clock * 0.007).x - a, dy = N((p + e.yx) / 23 + _Clock * 0.007).x - a;
				float b = N(p / 6.5 - _Clock * 0.011).x, bx = N((p + e.xy) / 6.5 - _Clock * 0.011).x - b, by = N((p + e.yx) / 6.5 - _Clock * 0.011).x - b;
				float2 flow = float2(dy, -dx) * 9 + float2(by, -bx) * 2.2;
				float2 from = i.uv + _Moved - flow * _Dt / _StirAt.z; if (any(abs(from - 0.5) > 0.499)) return 0;
				float2 px = 1.0 / 1024; float4 c = Was(from), round = (Was(from + float2(px.x, 0)) + Was(from - float2(px.x, 0)) + Was(from + float2(0, px.y)) + Was(from - float2(0, px.y))) / 4;
				c = lerp(c, round, saturate(_Dt * 1.5));
				float3 n; n.y = (c.y + c.x * _Dt * 1.6) * exp(-_Dt / 2.6); n.z = saturate(c.z + c.x * _Dt * 0.25) * exp(-_Dt / 25); n.x = c.x * exp(-_Dt / 0.45);
				return float4(n, 0);
			}
			ENDCG
		}
		Pass
		{
			Tags { "LightMode" = "Step" }   // no camera draws it by itself
			ZTest Always ZWrite Off Cull Off
			Blend One One
			ColorMask R
			CGPROGRAM
			#pragma vertex vert
			#pragma fragment frag
			#pragma target 3.0
			struct v2f { float4 pos : SV_POSITION; float4 at : TEXCOORD0; float power : TEXCOORD1; float2 uv : TEXCOORD2; };
			struct app { float4 v : POSITION; float4 at : TEXCOORD0; float2 power : TEXCOORD1; };   // at: along and across the way (in its radius), the way's length; power
			sampler2D _Tired; float _Dt;
			v2f vert(app i)
			{
				v2f o; float2 u = (i.v.xz - _StirAt.xy) / _StirAt.z; o.uv = u + 0.5; o.pos = float4(u * 2, 0.5, 1);
				#if UNITY_UV_STARTS_AT_TOP
				o.pos.y = -o.pos.y;
				#endif
				o.at = i.at; o.power = i.power.x; return o;
			}
			float4 frag(v2f i) : SV_Target
			{
				float along = i.at.x < 0 ? -i.at.x : max(0, i.at.x - i.at.z); float r = length(float2(along, i.at.y)); if (r > 1) discard;
				return i.power * min(30 * _Dt, 3) * (1 - r * r) * (1 - r * r) * (1 - 0.8 * saturate(tex2D(_Tired, i.uv).z));
			}
			ENDCG
		}
	}
}
