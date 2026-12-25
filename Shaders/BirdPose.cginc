// The GPU flock's birds as they are drawn: Cull (BirdFlock.compute) works out once a picture where each bird it shows is, how it lies in the air
// and where in its clip it is; here a vertex of it in its pose (BirdFlock.shader)
#ifndef KF_BIRDPOSE
#define KF_BIRDPOSE
// rows of its body (lengths; x forward, y left, z up) to the world; its clip: the frame's row in _VAT, the next one's, how far between them, and
// how far it has blended in from its last clip (1: all the way)
struct KFShown { float4 x, y, z, clip; };

#define FRAMES 57
static const float clipStart[5] = { 0, 16, 17, 33, 45 };
static const float clipFrames[5] = { 16, 1, 16, 12, 12 };
float3 KFFrame(float clip, float phase)   // the frame's row, the next one's, how far between them
{
	uint c = (uint)clip;
	float n = clipFrames[c], f = frac(phase) * n, f0 = floor(f);
	return float3(clipStart[c] + f0, clipStart[c] + fmod(f0 + 1, n), f - f0);
}

#ifndef KF_COMPUTE
#ifdef SHADER_TARGET_SURFACE_ANALYSIS
float4 _Pos[1], _Vel[1], _Anim[1]; uint _Visible[1]; KFShown _Shown[1];
#else
StructuredBuffer<float4> _Pos, _Vel, _Anim;
StructuredBuffer<uint> _Visible;
StructuredBuffer<KFShown> _Shown;
Texture2D<float4> _VAT;
#endif
float4x4 _ToWorld;
float _Model, _VisBase;

// a vertex at a place in a clip (between frames linear)
void Pose(float3 at, uint vid, out float3 pos, out float3 nrm)
{
	pos = 0; nrm = float3(0, 0, 1);
#ifndef SHADER_TARGET_SURFACE_ANALYSIS
	int a = (int)at.x, b = (int)at.y;
	pos = _VAT.Load(int3(vid, a, 0)).xyz; nrm = _VAT.Load(int3(vid, a + FRAMES, 0)).xyz;
	[branch] if (at.z > 0) { pos = lerp(pos, _VAT.Load(int3(vid, b, 0)).xyz, at.z); nrm = lerp(nrm, _VAT.Load(int3(vid, b + FRAMES, 0)).xyz, at.z); }
#endif
}

// where a vertex of a bird is in the world, and its outward normal (a mirroring frame maps it as it maps the surface, no flip)
void KFBird(float3 vertex, float4 uv, float4 uv2, uint bird, out float3 pos, out float3 n)
{
	KFShown s = _Shown[bird]; float3 local, nrm;
	if (_Model > 0.5)
	{
		uint vid = (uint)(uv2.x + 0.5);
		Pose(s.clip.xyz, vid, local, nrm);
		[branch] if (s.clip.w < 0.999) { float4 an = _Anim[bird]; float3 b, nb; Pose(KFFrame(an.y, an.z), vid, b, nb); local = lerp(b, local, s.clip.w); nrm = lerp(nb, nrm, s.clip.w); }   // the old clip only while it blends out
	}
	else
	{
		// the far bird: tips up and down with the flap, level gliding, folded along the back on the ground
		local = vertex; nrm = float3(0, 0, 1);
		if (uv.x > 0.5)
		{
			float side = sign(local.y), clip = _Anim[bird].x;
			if (clip == 0) { float beat = sin(_Vel[bird].w * 6.2832); local.z += beat * 0.45; local.y = side * 0.95 * sqrt(1 - 0.2 * beat * beat); }
			else if (clip >= 2) local = float3(-0.3, side * 0.12, 0.2);
		}
	}
	pos = float3(dot(s.x, float4(local, 1)), dot(s.y, float4(local, 1)), dot(s.z, float4(local, 1)));
	n = normalize(float3(dot(s.x.xyz, nrm), dot(s.y.xyz, nrm), dot(s.z.xyz, nrm)) + 1e-9);
}
#endif
#endif
