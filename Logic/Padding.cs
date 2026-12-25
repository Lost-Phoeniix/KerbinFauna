// Pure C#: the unused parts of a texture take the colours beside them.
using System;
using System.Collections.Generic;

namespace KerbinFauna.Logic
{
	// Painters leave the ground between a texture's pieces black or white. Small pictures of it (mipmaps) and simpler models, whose
	// straight edges cut across a piece's curved border, would show that ground as dark seams.
	public static class Padding
	{
		const int N = 512;   // the used parts and the fill are worked out at this size

		/// <summary>True where nothing of the model is painted, N x N; null: all of it is used (or the texture repeats).</summary>
		/// <param name="parts">texture coordinates, u and v per vertex, with the triangles that use this texture</param>
		public static bool[] Unused(IEnumerable<KeyValuePair<float[], int[]>> parts)
		{
			var used = new bool[N * N]; long steps = 0;
			foreach (KeyValuePair<float[], int[]> part in parts)
			{
				float[] uv = part.Key; int[] t = part.Value;
				for (int i = 0; i + 2 < t.Length; i += 3)
				{
					double ax = uv[2 * t[i]] * N - 0.5, ay = uv[2 * t[i] + 1] * N - 0.5, bx = uv[2 * t[i + 1]] * N - 0.5, by = uv[2 * t[i + 1] + 1] * N - 0.5, cx = uv[2 * t[i + 2]] * N - 0.5, cy = uv[2 * t[i + 2] + 1] * N - 0.5;
					double x0 = Math.Floor(Math.Min(ax, Math.Min(bx, cx))), x1 = Math.Ceiling(Math.Max(ax, Math.Max(bx, cx))), y0 = Math.Floor(Math.Min(ay, Math.Min(by, cy))), y1 = Math.Ceiling(Math.Max(ay, Math.Max(by, cy)));
					if (!(x1 - x0 <= N && y1 - y0 <= N) || (steps += (long)((x1 - x0 + 1) * (y1 - y0 + 1))) > 200L * N * N) return null;
					// every cell the triangle touches: within half a cell's diagonal of its inside
					double area = (bx - ax) * (cy - ay) - (by - ay) * (cx - ax), s = area < 0 ? -1 : 1;
					double e0 = 0.71 * Math.Sqrt((bx - ax) * (bx - ax) + (by - ay) * (by - ay)), e1 = 0.71 * Math.Sqrt((cx - bx) * (cx - bx) + (cy - by) * (cy - by)), e2 = 0.71 * Math.Sqrt((ax - cx) * (ax - cx) + (ay - cy) * (ay - cy));
					for (int y = (int)y0; y <= y1; y++)
						for (int x = (int)x0; x <= x1; x++)
							if (s * ((bx - ax) * (y - ay) - (by - ay) * (x - ax)) >= -e0 && s * ((cx - bx) * (y - by) - (cy - by) * (x - bx)) >= -e1 && s * ((ax - cx) * (y - cy) - (ay - cy) * (x - cx)) >= -e2) used[(y & N - 1) * N + (x & N - 1)] = true;
				}
			}
			int free = 0; for (int i = 0; i < used.Length; i++) if (used[i] = !used[i]) free++;
			return free == 0 || free == used.Length ? null : used;
		}

		/// <summary>Fills the unused parts of a w x h picture (r, g, b, a bytes, the row of v = 0 first) with the colours nearest to them; alpha stays.</summary>
		public static void Fill(byte[] px, int w, int h, bool[] free)
		{
			// the used colours, small; then smaller and smaller pictures of them until no hole is left, and back up into the holes
			var levels = new List<float[]> { new float[4 * N * N] }; float[] c = levels[0];
			int sx = Math.Max(1, w / N / 2), sy = Math.Max(1, h / N / 2);   // up to four samples a cell are enough
			for (int y = 0; y < h; y += sy)
				for (int x = 0; x < w; x += sx)
				{
					int i = y * N / h * N + x * N / w, p = 4 * (y * w + x);
					if (free[i]) continue;
					i *= 4; c[i] += px[p]; c[i + 1] += px[p + 1]; c[i + 2] += px[p + 2]; c[i + 3]++;
				}
			for (int i = 0; i < c.Length; i += 4) if (c[i + 3] > 0) { c[i] /= c[i + 3]; c[i + 1] /= c[i + 3]; c[i + 2] /= c[i + 3]; c[i + 3] = 1; }
			for (int n = N / 2; n > 0; n /= 2)
			{
				float[] big = levels[levels.Count - 1]; var small = new float[4 * n * n];
				for (int y = 0; y < n; y++)
					for (int x = 0; x < n; x++)
					{
						int o = 4 * (y * n + x);
						for (int k = 0; k < 4; k++) { int b = 4 * ((2 * y + (k >> 1)) * 2 * n + 2 * x + (k & 1)); if (big[b + 3] > 0) { for (int q = 0; q < 3; q++) small[o + q] += big[b + q]; small[o + 3]++; } }
						if (small[o + 3] > 0) { for (int q = 0; q < 3; q++) small[o + q] /= small[o + 3]; small[o + 3] = 1; }
					}
				levels.Add(small);
			}
			for (int l = levels.Count - 2; l >= 0; l--)
			{
				int n = N >> l; float[] big = levels[l], small = levels[l + 1];
				for (int y = 0; y < n; y++) for (int x = 0; x < n; x++) { int o = 4 * (y * n + x), s = 4 * (y / 2 * (n / 2) + x / 2); if (big[o + 3] == 0) for (int q = 0; q < 3; q++) big[o + q] = small[s + q]; }
			}
			for (int y = 0; y < h; y++)
				for (int x = 0, row = y * N / h * N; x < w; x++)
				{
					int i = row + x * N / w;
					if (!free[i]) continue;
					int p = 4 * (y * w + x); px[p] = (byte)c[4 * i]; px[p + 1] = (byte)c[4 * i + 1]; px[p + 2] = (byte)c[4 * i + 2];
				}
		}
	}
}
