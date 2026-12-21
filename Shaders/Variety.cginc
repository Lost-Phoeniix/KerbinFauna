// Each swarm animal's own size and shade from its number, as Logic/Variety.cs gives a herd's animals theirs: 0.9 to 1.1 of its kind's
// size, most near 1; brightness up to 7 % and warmth up to 4 % either way, times _Vary (the species' colourVariation, 1 the usual);
// all times _Tint, a variant's colour (white: none).
// No rare colouring in swarms (owner 2026-12-18). Included by the swarm shaders and their compute shaders (the same number, the same size).
#ifndef KF_VARIETY
#define KF_VARIETY
float _Vary;
float4 _Tint;

// a well-mixed number from 0 to 1 for animal i (salt: which of its numbers)
float KFHash(uint i, uint salt)
{
	uint h = i * 747796405u + salt * 2891336453u + 1u;
	h = ((h >> ((h >> 28u) + 4u)) ^ h) * 277803737u;
	h = (h >> 22u) ^ h;
	return h * (1.0 / 4294967296.0);
}

float KFSize(uint i) { return 1 + 0.1 * (KFHash(i, 1u) + KFHash(i, 2u) - 1); }

float3 KFTint(uint i)
{
	float shade = 1 + 0.07 * _Vary * (2 * KFHash(i, 3u) - 1), warm = 0.04 * _Vary * (2 * KFHash(i, 4u) - 1);
	return shade * float3(1 + warm, 1, 1 - warm) * _Tint.rgb;
}
#endif
