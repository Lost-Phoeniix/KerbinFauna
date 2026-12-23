// A far animal's pose out of its texture (FaunaWorld.Poses.cs)
sampler2D_float _Poses; float4 _PoseSize;
// vertex `at` (its place in the texture) in pose p, between the two samples next to it
float3 KFPose(float2 at, float p, out float3 normal)
{
	float k = floor(p); float4 uv = float4((at.x + 0.5) / _PoseSize.x, 0, 0, 0); float a = 2 * (k * _PoseSize.z + at.y) + 0.5, b = a + 2 * _PoseSize.z;
	if (p == k) b = a;
	#define KF_AT(line) tex2Dlod(_Poses, float4(uv.x, (line) / _PoseSize.y, 0, 0)).xyz
	normal = lerp(KF_AT(a + 1), KF_AT(b + 1), p - k);
	return lerp(KF_AT(a), KF_AT(b), p - k);
}
