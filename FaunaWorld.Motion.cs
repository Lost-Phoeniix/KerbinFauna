using System.Collections.Generic;
using UnityEngine;
using UnityEngine.Rendering;

namespace KerbinFauna
{
	// Temporal anti-aliasing (Scatterer's) blends each picture with the last ones, every pixel fetched from where it was then. Unity works out how
	// things moved for renderers only; our far animals are drawn without, so they smeared as soon as they moved. This draws their motion into the
	// camera's motion texture, after Unity's own and before the blending. Without such anti-aliasing there is no motion texture and nothing to do.
	public sealed partial class FaunaWorld
	{
		static readonly CommandBuffer motion = new CommandBuffer { name = "KerbinFauna motion" };
		static readonly MaterialPropertyBlock motionProps = new MaterialPropertyBlock();
		static readonly Matrix4x4[] motionAt = new Matrix4x4[250], motionWas = new Matrix4x4[250]; static readonly Vector4[] motionPose = new Vector4[250], motionPoseWas = new Vector4[250];
		static Camera motionCam; static Matrix4x4 motionView; static int motionFrame = -9;
		internal static bool TestNoMotion;

		// each frame, once the far animals and the swarms are listed (Drawn.was: where it was in the last frame)
		void Motion(Camera cam)
		{
			if (motionCam != cam)
			{
				if (motionCam != null) motionCam.RemoveCommandBuffer(CameraEvent.BeforeForwardAlpha, motion);
				motionCam = cam; if (cam != null) cam.AddCommandBuffer(CameraEvent.BeforeForwardAlpha, motion);
				Camera.onPreRender -= MotionView; if (cam != null) Camera.onPreRender += MotionView;
			}
			motion.Clear();
			if (cam == null || TestNoMotion || (cam.depthTextureMode & DepthTextureMode.MotionVectors) == 0) return;
			bool any = false;
			foreach (Visual v in visuals.Values)
				foreach (Level lv in v.levels)
				{
					if (lv.poses == null || lv.draw.Count == 0) continue;
					motionProps.SetVector("_PoseSize", lv.poseSize); motionProps.SetTexture("_Poses", lv.poses);
					foreach (DrawPart part in lv.parts)
						for (int k = 0, n = 0; k <= lv.draw.Count; k++)
						{
							if (k < lv.draw.Count && lv.draw[k].moved)
							{
								Drawn d = lv.draw[k]; motionAt[n] = d.at * part.local; motionWas[n] = d.was * part.local; motionPose[n] = d.pose; motionPoseWas[n] = d.poseWas; n++;
							}
							if (n == 0 || n < motionAt.Length && k < lv.draw.Count) continue;
							if (!any) { any = true; motion.SetRenderTarget(BuiltinRenderTextureType.MotionVectors); }
							motionProps.SetMatrixArray("_Was", motionWas); motionProps.SetVectorArray("_Pose", motionPose); motionProps.SetVectorArray("_PoseWas", motionPoseWas);
							for (int sub = 0; sub < part.mats.Length && sub < part.mesh.subMeshCount; sub++)
								if (part.mats[sub] != null && part.mats[sub].FindPass("KFMOTION") is int pass && pass >= 0) motion.DrawMeshInstanced(part.mesh, sub, part.mats[sub], pass, motionAt, n, motionProps);
							n = 0;
						}
				}
			foreach (LiveHerd h in AllFlocks())
			{
				if (!h.flock.Moving) continue;
				if (!any) { any = true; motion.SetRenderTarget(BuiltinRenderTextureType.MotionVectors); }
				h.flock.Motion(motion);
			}
			if (any) motion.SetRenderTarget(BuiltinRenderTextureType.CameraTarget);
		}

		// shortcut: GPU fish have none (their fog hides most of it), when a school is seen to smear: the birds' way
		static void MotionView(Camera cam)
		{
			if (cam != motionCam) return;
			Matrix4x4 now = GL.GetGPUProjectionMatrix(cam.nonJitteredProjectionMatrix, true) * cam.worldToCameraMatrix;
			Shader.SetGlobalMatrix("_KFView", now); Shader.SetGlobalMatrix("_KFViewWas", motionFrame == Time.frameCount - 1 ? motionView : now);
			if (motionFrame == Time.frameCount) return;   // drawn twice in one frame (a screenshot)
			motionView = now; motionFrame = Time.frameCount;
		}
	}
}
