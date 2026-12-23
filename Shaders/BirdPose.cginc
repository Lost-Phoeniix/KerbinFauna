// The GPU flock's birds: their buffers, and a vertex of one of them in its pose (BirdFlock.shader)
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

#define FRAMES 57
static const float clipStart[5] = { 0, 16, 17, 33, 45 };
static const float clipFrames[5] = { 16, 1, 16, 12, 12 };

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

// where a vertex of a bird is in the flock's frame, and its outward normal (a mirroring frame maps it as it maps the surface, no flip)
void KFBird(float3 vertex, float4 uv, float4 uv2, uint bird, out float3 pos, out float3 n)
{
	float4 p = _Pos[bird], vel = _Vel[bird], an = _Anim[bird];
	bool air = p.w < 1.5;
	if (air) p.xyz += vel.xyz * _Ahead;
	float3 local, nrm;
	if (_Model > 0.5)
	{
		uint vid = (uint)(uv2.x + 0.5);
		float3 a, na, b, nb;
		Pose(an.x, vel.w, vid, a, na);
		if (an.w < 0.999) { Pose(an.y, an.z, vid, b, nb); local = lerp(b, a, an.w); nrm = normalize(lerp(nb, na, an.w) + 1e-6); }   // the old clip only while it blends out: half the texture reads otherwise
		else { local = a; nrm = normalize(na + 1e-6); }
	}
	else
	{
		// the far bird: tips up and down with the flap, level gliding, folded along the back on the ground
		local = vertex; nrm = float3(0, 0, 1);
		if (uv.x > 0.5)
		{
			float side = sign(local.y);
			if (an.x == 0) { float s = sin(vel.w * 6.2832); local.z += s * 0.45; local.y = side * 0.95 * sqrt(1 - 0.2 * s * s); }
			else if (an.x >= 2) local = float3(-0.3, side * 0.12, 0.2);
		}
	}
	// its axes: along its flight (pitched with the climb, at most 35 degrees), level on the ground; banked into turns
	float hl = length(vel.xy);
	float2 h = hl > 1e-7 ? vel.xy / hl : float2(1, 0);
	float pitch = air ? clamp(atan2(vel.z, max(hl, 0.5)), -0.6, 0.6) : 0;
	float3 f = float3(h * cos(pitch), sin(pitch));
	float3 left = float3(-h.y, h.x, 0);
	float3 up = cross(f, left);
	float bank = air ? _Roll[bird] : 0, cb = cos(bank), sb = sin(bank);
	float3 l2 = left * cb - up * sb; up = up * cb + left * sb; left = l2;
	pos = p.xyz + (f * local.x + left * local.y + up * local.z) * _Scale * KFSize(bird);
	n = f * nrm.x + left * nrm.y + up * nrm.z;
}
