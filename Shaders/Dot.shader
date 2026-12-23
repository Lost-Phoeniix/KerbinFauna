// An animal too small on screen for its mesh, drawn as what it adds to the picture: its body and its shadow, each an ellipse blurred to at
// least a pixel. The strength summed over the pixels is the animal's true area, so a herd fades into fine grain with distance instead of
// flickering and going out (FaunaWorld.Dot). An elliptical Gaussian splat, the usual way to draw points without aliasing (Heckbert 1989).
// The instance's matrix: its middle, and the half axes of an ellipsoid with the model's own outline from the side, above and the front.
Shader "KerbinFauna/Dot"
{
	Properties { _Tint ("Colour, height of the middle", Vector) = (0.5, 0.5, 0.5, 1) }
	SubShader
	{
		// after the ground, before Scatterer's haze: that goes by the ground's depth, which is where the animal is
		Tags { "Queue" = "AlphaTest" "IgnoreProjector" = "True" "ForceNoShadowCasting" = "True" }
		Pass
		{
			ZWrite Off
			Cull Off
			Blend One OneMinusSrcAlpha
			ColorMask RGB
			CGPROGRAM
			#pragma vertex vert
			#pragma fragment frag
			#pragma multi_compile_instancing
			#include "UnityCG.cginc"
			float4 _DotSun, _DotSky, _DotTo;   // the sun's light, the sky's, the way to the sun
			UNITY_INSTANCING_BUFFER_START(Props)
				UNITY_DEFINE_INSTANCED_PROP(float4, _Tint)
			UNITY_INSTANCING_BUFFER_END(Props)
			struct v2f { float4 pos : SV_POSITION; float2 px : TEXCOORD0; nointerpolation float4 inv : TEXCOORD1; nointerpolation float4 col : TEXCOORD2; };   // inv.xyz: the inverse of the blurred ellipse, w: strength

			float2 Pixel(float3 w) { float4 c = UnityWorldToClipPos(w); return c.xy / c.w * 0.5 * _ScreenParams.xy; }

			v2f vert(appdata_base v)
			{
				v2f o;
				UNITY_SETUP_INSTANCE_ID(v);
				float4x4 m = unity_ObjectToWorld; float4 tint = UNITY_ACCESS_INSTANCED_PROP(Props, _Tint);
				float3 c = m._m03_m13_m23, a[3] = { m._m00_m10_m20, m._m01_m11_m21, m._m02_m12_m22 }, n = normalize(a[1]), l = _DotTo.xyz;
				float up = dot(n, l), dark = 0;
				if (v.vertex.z < 0.5)   // its shadow: the ellipsoid pressed onto the ground along the light
				{
					float s = max(up, 0.08); dark = saturate(up * 12);
					for (int k = 0; k < 3; k++) a[k] -= l * (dot(a[k], n) / s);
					c -= l * (tint.w / s);
				}
				float2 mid = Pixel(c);
				float xx = 0, xy = 0, yy = 0;
				for (int k = 0; k < 3; k++) { float2 s = Pixel(c + a[k]) - mid; xx += s.x * s.x; xy += s.x * s.y; yy += s.y * s.y; }
				float det = max(xx * yy - xy * xy, 0);
				xx = xx / 4 + 0.25; xy = xy / 4; yy = yy / 4 + 0.25;   // a disc's spread is a quarter of its radius squared; half a pixel of blur
				float d = xx * yy - xy * xy, amount = min(1, sqrt(det) / (2 * sqrt(d)));
				o.inv = float4(yy / d, -xy / d, xx / d, amount);
				o.px = v.vertex.xy * 3 * sqrt(float2(xx, yy));
				float3 eye = _WorldSpaceCameraPos - c;
				o.pos = UnityWorldToClipPos(c);
				float4 near = UnityWorldToClipPos(c + eye * 0.005 + n * 0.3);   // tested as if a little nearer: the drawn ground far off is coarser than ours
				o.pos.z = near.z / near.w * o.pos.w;
				o.pos.xy += o.px / (0.5 * _ScreenParams.xy) * o.pos.w;
				if (o.pos.w <= 0) o.pos = float4(2, 2, 2, 1);
				float sky = dot(_DotSky.rgb, 1) / max(dot(_DotSky.rgb, 1) + dot(_DotSun.rgb, 1) * max(up, 0), 1e-4);   // the light a shadow keeps
				float3 lit = tint.rgb * (_DotSky.rgb + _DotSun.rgb * saturate(up * 4 + 0.2) * (0.25 + 0.35 * saturate(dot(normalize(eye), l) + 0.5)));
				o.col = v.vertex.z < 0.5 ? float4(0, 0, 0, dark * (1 - sky)) : float4(lit, 1);
				return o;
			}

			float4 frag(v2f i) : SV_Target
			{
				float a = i.inv.w * exp(-0.5 * (i.inv.x * i.px.x * i.px.x + 2 * i.inv.y * i.px.x * i.px.y + i.inv.z * i.px.y * i.px.y)) * i.col.a;
				return float4(i.col.rgb * a, a);
			}
			ENDCG
		}
	}
}
