// What the passes of the stirred water share (GlowSea.shader, GlowSea.cs). Both maps lie over the same piece of sea, _StirAt.
sampler2D _Flow; float _FlowSize, _Dt; float2 _Moved;   // xy: m/s, z: pressure, w: curl; points across; s; how far that piece moved on, in its widths
float4 F(float2 u) { return tex2Dlod(_Flow, float4(u, 0, 0)); }

// a point of a map between its own, by the cubic of Catmull and Rom (nine looks instead of sixteen): plain blending would wash out every thread
// within a second. Never beyond the four round it
float4 Sharp(sampler2D s, float2 uv, float size)
{
	float2 at = uv * size, m = floor(at - 0.5) + 0.5, f = at - m;
	float2 w0 = f * (-0.5 + f * (1 - 0.5 * f)), w1 = 1 + f * f * (-2.5 + 1.5 * f), w2 = f * (0.5 + f * (2 - 1.5 * f)), w3 = f * f * (-0.5 + 0.5 * f), w12 = w1 + w2;
	float2 p0 = (m - 1) / size, p3 = (m + 2) / size, p12 = (m + w2 / w12) / size;
	#define T(x, y) tex2Dlod(s, float4(x, y, 0, 0))
	float4 c = (T(p0.x, p0.y) * w0.x + T(p12.x, p0.y) * w12.x + T(p3.x, p0.y) * w3.x) * w0.y + (T(p0.x, p12.y) * w0.x + T(p12.x, p12.y) * w12.x + T(p3.x, p12.y) * w3.x) * w12.y + (T(p0.x, p3.y) * w0.x + T(p12.x, p3.y) * w12.x + T(p3.x, p3.y) * w3.x) * w3.y;
	float2 q = m / size, e = float2(1 / size, 0); float4 a0 = T(q.x, q.y), a1 = T(q.x + e.x, q.y), a2 = T(q.x, q.y + e.x), a3 = T(q.x + e.x, q.y + e.x);
	return clamp(c, min(min(a0, a1), min(a2, a3)), max(max(a0, a1), max(a2, a3)));
}

// how many cells float at a spot before anything stirs them: nearly as many everywhere. A pattern here would lie there ready, and the light would
// only uncover it; it has to be made by what goes through
float Cells(float2 p) { return 0.42 + 0.3 * (Even(p / 29) - 0.5); }

// how hard the water is pulled apart (1/s)
float Shear(float2 u)
{
	float2 e = float2(1 / _FlowSize, 0), x = F(u + e.xy).xy - F(u - e.xy).xy, y = F(u + e.yx).xy - F(u - e.yx).xy;
	return (length(float2(x.x - y.y, x.y + y.x)) + 0.4 * abs(x.y - y.x)) * _FlowSize / (2 * _StirAt.z);
}

struct quad { float4 pos : SV_POSITION; float4 at : TEXCOORD0; float4 power : TEXCOORD1; float2 uv : TEXCOORD2; };
struct app { float4 v : POSITION; float4 at : TEXCOORD0; float4 power : TEXCOORD1; };   // at: along and across the way (in its radius), the way's length, that radius in m if it leaves ribbons; power: light, the water's speed there (m/s), how firmly it takes the water along
quad vertQuad(app i)
{
	quad o; float2 u = (i.v.xz - _StirAt.xy) / _StirAt.z; o.uv = u + 0.5; o.pos = float4(u * 2, 0.5, 1);
	#if UNITY_UV_STARTS_AT_TOP
	o.pos.y = -o.pos.y;
	#endif
	o.at = i.at; o.power = i.power; return o;
}
// 1 in its middle, 0 at its rim
float Round(quad i) { float along = i.at.x < 0 ? -i.at.x : max(0, i.at.x - i.at.z), r = dot(float2(along, i.at.y), float2(along, i.at.y)); return saturate(1 - r); }
