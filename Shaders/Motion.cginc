// How far a pixel moved since the last picture, for temporal anti-aliasing: the common part of the KFMOTION passes (FaunaWorld.Motion.cs)
UNITY_DECLARE_DEPTH_TEXTURE(_CameraDepthTexture);
float4x4 _KFView, _KFViewWas;   // world to the picture without jitter: now, and as the last picture was taken

struct KFLook { float4 pos : SV_POSITION; float4 now : TEXCOORD0; float4 was : TEXCOORD1; float4 screen : TEXCOORD2; float eye : TEXCOORD3; };

KFLook KFMoved(float4 world, float4 before)
{
	KFLook o; o.pos = mul(UNITY_MATRIX_VP, world); o.screen = ComputeScreenPos(o.pos); o.eye = -mul(UNITY_MATRIX_V, world).z;
	o.now = mul(_KFView, world); o.was = mul(_KFViewWas, before);
	return o;
}

float4 frag(KFLook i) : SV_Target
{
	float seen = LinearEyeDepth(SAMPLE_DEPTH_TEXTURE_PROJ(_CameraDepthTexture, UNITY_PROJ_COORD(i.screen)));
	clip(0.05 + 0.003 * seen - abs(seen - i.eye));   // only where it is what one sees
	float2 d = 0.5 * (i.now.xy / i.now.w - i.was.xy / i.was.w);
	#if UNITY_UV_STARTS_AT_TOP
	d.y = -d.y;
	#endif
	return float4(d, 0, 1);
}
