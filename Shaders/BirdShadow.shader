// A flock's soft shadow (BirdFlock.Shade): a projector along the sunlight lays the share of sunlight the flock takes (_Shade, the
// compute shader's grid square to the light) on what is under it, darkening only faces turned to the sun.
Shader "KerbinFauna/BirdShadow"
{
	Properties { _Strength ("Strength", Float) = 0.6 }
	SubShader
	{
		Tags { "Queue" = "Transparent" }
		Pass
		{
			ZWrite Off
			ColorMask RGB
			Blend DstColor Zero
			Offset -1, -1
			CGPROGRAM
			#pragma vertex vert
			#pragma fragment frag
			#pragma target 4.5
			#pragma only_renderers d3d11
			#include "UnityCG.cginc"
			float4x4 unity_Projector;
			Texture2D<float> _Shade;
			float _Strength;
			float3 _SunW, _ShadeO; float _Near, _Far;
			struct v2f { float4 pos : SV_POSITION; float4 uv : TEXCOORD0; float3 n : TEXCOORD1; float d : TEXCOORD2; };
			v2f vert(appdata_base v)
			{
				v2f o;
				o.pos = UnityObjectToClipPos(v.vertex);
				// the flocks and schools draw on the ground's layer as DrawMeshInstancedIndirect (no object matrix): the projector would lay
				// their raw meshes, untransformed and giant, at the world origin (seen in KSP 2026-12-07). Ground and craft always have one.
				float4x4 m = unity_ObjectToWorld;
				if (m._m00 == 1 && m._m11 == 1 && m._m22 == 1 && m._m03 == 0 && m._m13 == 0 && m._m23 == 0) o.pos = float4(0, 0, -1, 1);
				// meshes that ride on the camera (Scatterer's sky and ocean grid, EVE's particle holder: screen effects whose raw vertices
				// mean nothing here) are on the ground's layer too: skip them. Terrain quads and craft never sit on the camera.
				if (distance(float3(m._m03, m._m13, m._m23), _WorldSpaceCameraPos) < 2) o.pos = float4(0, 0, -1, 1);
				o.uv = mul(unity_Projector, v.vertex);
				o.n = UnityObjectToWorldNormal(v.normal);
				o.d = dot(mul(unity_ObjectToWorld, v.vertex).xyz - _ShadeO, -_SunW);   // how far down the light from the projector
				return o;
			}
			float Cell(int2 c) { return all(c >= 0) && all(c < 128) ? _Shade.Load(int3(c, 0)) : 0; }
			fixed4 frag(v2f i) : SV_Target
			{
				// a projector draws every receiver whose bounds touch it, whole: the sky dome and the camera's quads (Scatterer, EVE)
				// took the shade as a dark blob behind the flock (KSP 2026-12-08). Only what lies past the flock, down to the far plane.
				if (i.d < _Near || i.d > _Far) discard;
				float2 t = i.uv.xy / i.uv.w * 128 - 0.5;   // bilinear by hand: cell (x, y) of the grid is texel (x, y), whichever way the API stores it
				int2 c = (int2)floor(t); float2 f = t - c;
				float s = lerp(lerp(Cell(c), Cell(c + int2(1, 0)), f.x), lerp(Cell(c + int2(0, 1)), Cell(c + int2(1, 1)), f.x), f.y);
				return 1 - s * _Strength * saturate(dot(normalize(i.n), _SunW) * 4);
			}
			ENDCG
		}
	}
}
