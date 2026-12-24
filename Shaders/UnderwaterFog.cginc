// KSP's underwater fog for Kerbin Fauna's own shaders (KSP's shaders have it built in, Unity's Standard does not). UnderwaterFog.cs
// sets these globals from the current body; _LocalCameraDir.w is 1 with the camera under water. Same blend as KSP's: toward the fog
// colour by distance, then darker past the alpha fog distance. KSP's blend stops at _UnderwaterMaxAlbedoFog (95 %); over the last
// fifth before 1 / _UnderwaterAlbedoDistanceScalar it goes on to 100 %, so a creature is exactly fog colour where FaunaWorld.FogFar
// stops drawing it (no pop).
#ifndef KF_UNDERWATER_FOG
#define KF_UNDERWATER_FOG

float4 _LocalCameraPos, _LocalCameraDir, _UnderwaterFogColor;
float _UnderwaterMaxAlbedoFog, _UnderwaterAlbedoDistanceScalar, _UnderwaterMaxAlphaFog, _UnderwaterMinAlphaFogDistance, _UnderwaterAlphaDistanceScalar;

void KFUnderwaterFog(float3 worldPos, inout fixed4 color)
{
	if (_LocalCameraDir.w < 0.5) return;
	float d = distance(worldPos, _LocalCameraPos.xyz);
	#ifdef UNITY_PASS_FORWARDADD
	float3 fc = 0;   // the add pass is summed onto the base pass: its share of the fog is none
	#else
	float3 fc = _UnderwaterFogColor.rgb;
	#endif
	float f = d * _UnderwaterAlbedoDistanceScalar;
	color.rgb = lerp(color.rgb, fc, lerp(_UnderwaterMaxAlbedoFog * saturate(f), 1, saturate((f - 0.8) * 5)));
	color.rgb *= 1 - _UnderwaterMaxAlphaFog * saturate((d - _UnderwaterMinAlphaFogDistance) * _UnderwaterAlphaDistanceScalar);
}


// KSP sets a flat ambient (RenderSettings.ambientLight, read here as UNITY_LIGHTMODEL_AMBIENT) but leaves the ambient probe the
// Standard lighting reads at zero (measured in game): without this the side the sun misses is pitch black. Add as Emission (base pass only).
// shortcut: assumes the probe stays zero, if a mod ever fills it this counts the sky twice: then read ShadeSH9 instead
// The Deferred mod lights ground, plants and craft by the picture of the sky round them (KSP's reflection probe) instead: then the
// animals too (FaunaWorld.SkyLight sets it), or they stand black on bright grass. _KFSkyHow: brightness (0: no such mod), share of its colour, blur
samplerCUBE _KFSky; float4 _KFSkyHow;
inline half3 KFAmbient(half3 albedo, float3 normal)
{
	if (_KFSkyHow.x <= 0) return albedo * UNITY_LIGHTMODEL_AMBIENT.rgb;
	half3 sky = texCUBElod(_KFSky, float4(normal, _KFSkyHow.z)).rgb;
	return albedo * max(lerp(dot(sky, half3(0.3, 0.59, 0.11)), sky, _KFSkyHow.y) * _KFSkyHow.x, UNITY_LIGHTMODEL_AMBIENT.rgb);
}

#endif
