// The dim patch under an animal: its body keeps the sky's light off the ground, which makes it stand there instead of hovering. One flat
// quad per animal in the ground's plane (FaunaWorld.Contact), multiplied onto what is drawn there; _Tint.x: how dark in the middle.
Shader "KerbinFauna/Contact"
{
	Properties { _Tint ("Darkness", Vector) = (0.5, 0, 0, 0) }
	SubShader
	{
		Tags { "Queue" = "Transparent-400" "IgnoreProjector" = "True" }
		Pass
		{
			ZWrite Off
			ColorMask RGB
			Blend DstColor Zero
			CGPROGRAM
			#pragma vertex vert
			#pragma fragment frag
			#pragma multi_compile_instancing
			#include "UnityCG.cginc"
			float4 _LocalCameraDir; float _UnderwaterAlbedoDistanceScalar;   // KSP's underwater fog (UnderwaterFog.cginc): the patch fades with the ground
			UNITY_INSTANCING_BUFFER_START(Props)
				UNITY_DEFINE_INSTANCED_PROP(float4, _Tint)
			UNITY_INSTANCING_BUFFER_END(Props)
			struct v2f { float4 pos : SV_POSITION; float3 at : TEXCOORD0; };
			v2f vert(appdata_base v)
			{
				v2f o;
				UNITY_SETUP_INSTANCE_ID(v);
				float3 w = mul(unity_ObjectToWorld, v.vertex).xyz, eye = _WorldSpaceCameraPos - w; float d = length(eye);
				o.pos = UnityWorldToClipPos(w);
				// tested as if a little nearer: the drawn ground's bumps stand up to two hands' breadth out of the plane. By the animal's size: a bump
				// under a big one shows more, and a hand-long one's own feet would be dimmed
				float wide = length(unity_ObjectToWorld._m00_m10_m20);
				float4 near = UnityWorldToClipPos(w + eye / max(d, 1e-3) * min(min(0.45, 0.4 * wide), 0.3 * d));
				o.pos.z = near.z / near.w * o.pos.w;
				float dark = UNITY_ACCESS_INSTANCED_PROP(Props, _Tint).x;
				if (_LocalCameraDir.w > 0.5) dark *= 1 - saturate(1.25 * d * _UnderwaterAlbedoDistanceScalar);
				o.at = float3(v.vertex.xz * 2, dark);
				return o;
			}
			fixed4 frag(v2f i) : SV_Target
			{
				float s = saturate(1 - dot(i.at.xy, i.at.xy));
				return 1 - i.at.z * s * s;
			}
			ENDCG
		}
	}
}
