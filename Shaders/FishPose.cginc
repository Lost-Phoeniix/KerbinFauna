// The GPU school's fish: their buffers, and a vertex of one of them in its swimming pose (FishSchool.shader)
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
float _VisBase;   // where this draw's level starts in _Visible

// where a vertex of a fish is in the school's frame, its normal before the mapping's sign, and how far along the body it lies
void KFFish(float3 vertex, float3 normal, uint fish, out float along, out float3 pos, out float3 n)
{
	float4 p = _Pos[fish];
	float4 vel = _Vel[fish];
	float k = KFSize(fish);
	// between simulation steps: on along its velocity, the tail beat on at the compute shader's rate
	p.xyz += vel.xyz * _Ahead;
	vel.w += _Ahead * (1.5 + length(vel.xyz) / max(_Scale * k, 0.01) * 0.8);
	along = vertex.x + 0.5;   // from the shape, not the uv: the model's uv is its texture's
	// local fish shape: x forward, y left, z up (metres before _Scale); the rear half swings in a travelling wave
	float3 local = vertex.xyz * _Scale * k;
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
	pos = p.xyz + f * local.x + left * local.y + up * local.z;
	n = f * normal.x + left * normal.y + up * normal.z;
}
