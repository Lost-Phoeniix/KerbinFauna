using System.Collections.Generic;

namespace KerbinFauna.Logic
{
	/// <summary>Bites the top off a mesh: what grazers leave of a plant.</summary>
	public static class Crop
	{
		/// <summary>One corner of the new mesh, inside a triangle A, B, C of the old one: at A + OnB (B - A) + OnC (C - A).</summary>
		public struct Corner { public int A, B, C; public float OnB, OnC; }

		/// <summary>The triangles below the cut; those it crosses are torn along it, a notch in the middle of each. height: how far above the cut each corner lies.</summary>
		public static List<Corner> Below(int[] triangles, float[] height)
		{
			var to = new List<Corner>();
			for (int t = 0; t + 2 < triangles.Length; t += 3)
			{
				int low = 0; for (int k = 0; k < 3; k++) if (height[triangles[t + k]] <= 0) low++;
				if (low == 0) continue;
				// turned so that A is the only low one, or C the only high one
				int s = 0; if (low < 3) while (low == 1 ? height[triangles[t + s]] > 0 : height[triangles[t + (s + 2) % 3]] <= 0) s++;
				int a = triangles[t + s], b = triangles[t + (s + 1) % 3], c = triangles[t + (s + 2) % 3];
				Corner At(float onB, float onC) => new Corner { A = a, B = b, C = c, OnB = onB, OnC = onC };
				float Cut(int from, int over) => height[from] / (height[from] - height[over]);
				if (low == 3) { to.Add(At(0, 0)); to.Add(At(1, 0)); to.Add(At(0, 1)); continue; }
				float torn = 0.1f + 0.35f * (t * 0.206f % 1f);   // 0.206: t / 3 times 0.618, so neighbours differ
				if (low == 1)
				{
					float p = Cut(a, b), q = Cut(a, c); Corner m = At(p / 2 * (1 - torn), q / 2 * (1 - torn));
					to.Add(At(0, 0)); to.Add(At(p, 0)); to.Add(m); to.Add(At(0, 0)); to.Add(m); to.Add(At(0, q));
				}
				else
				{
					float p = Cut(b, c), q = Cut(a, c); Corner m = At((1 - p) / 2 * (1 - torn) + torn / 2, (p + q) / 2 * (1 - torn));
					to.Add(At(0, 0)); to.Add(At(1, 0)); to.Add(m); to.Add(At(1, 0)); to.Add(At(1 - p, p)); to.Add(m); to.Add(At(0, 0)); to.Add(m); to.Add(At(0, q));
				}
			}
			return to;
		}
	}
}
