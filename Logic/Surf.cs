// Waves run at a shore: how long one still needs to the waterline from each point of the sea, by the depth it runs over (speed sqrt(g depth)).
// Points of the same time are one wave's front, so the fronts bend round with the shore as real ones do.
using System;
using System.Collections.Generic;

namespace KerbinFauna.Logic
{
	public static class Surf
	{
		public const float None = 1e4f;   // no way to a shore

		/// <summary>Points in the water right at its edge (x, y in m from the middle), at most `most`, spread over the whole shore; good: whether one counts.</summary>
		public static List<float[]> Line(float[] bed, int n, float cell, int most, Func<float, float, bool> good)
		{
			var all = new List<float[]>();
			for (int y = 1; y < n - 1; y++) for (int x = 1; x < n - 1; x++)
			{
				int i = y * n + x; if (bed[i] >= 0f || bed[i - 1] < 0f && bed[i + 1] < 0f && bed[i - n] < 0f && bed[i + n] < 0f) continue;
				float px = (x + 0.5f - 0.5f * n) * cell, py = (y + 0.5f - 0.5f * n) * cell; if (good(px, py)) all.Add(new[] { px, py });
			}
			int each = (all.Count + most - 1) / most; return each < 2 ? all : all.FindAll(q => all.IndexOf(q) % each == 0);
		}

		/// <param name="bed">the ground's height over the sea (m), n x n points, cell m apart</param>
		/// <returns>seconds to the waterline; 0 on land</returns>
		public static float[] Travel(float[] bed, int n, float cell)
		{
			var t = new float[n * n]; var done = new bool[n * n]; var queue = new SortedSet<long>();   // a time in microseconds and its point in one number (n < 1024)
			long Key(float at, int i) => ((long)(at * 1e6f) << 20) | (long)i;
			for (int i = 0; i < t.Length; i++) t[i] = bed[i] >= 0f ? 0f : None;
			float Slow(int i) => cell / (float)Math.Sqrt(9.81 * Math.Max(0.4, Math.Min(8, -bed[i])));   // s for one cell; waves this short don't feel the ground below 8 m
			for (int y = 0; y < n; y++) for (int x = 0; x < n; x++)
			{
				int i = y * n + x; if (bed[i] >= 0f) continue;
				// beside land: the waterline lies between the two points
				void Edge(int xx, int yy) { if (xx < 0 || yy < 0 || xx >= n || yy >= n || bed[yy * n + xx] < 0f) return; t[i] = Math.Min(t[i], Slow(i) * -bed[i] / (bed[yy * n + xx] - bed[i])); }
				Edge(x - 1, y); Edge(x + 1, y); Edge(x, y - 1); Edge(x, y + 1);
				if (t[i] < None) queue.Add(Key(t[i], i));
			}
			float At(int x, int y) => x < 0 || y < 0 || x >= n || y >= n ? None : t[y * n + x];
			while (queue.Count > 0)
			{
				long first = queue.Min; queue.Remove(first); int i = (int)(first & 0xfffff); if (done[i]) continue; done[i] = true;
				void Next(int x, int y)
				{
					if (x < 0 || y < 0 || x >= n || y >= n) return; int j = y * n + x; if (done[j] || bed[j] >= 0f) return;
					float a = Math.Min(At(x - 1, y), At(x + 1, y)), b = Math.Min(At(x, y - 1), At(x, y + 1)), s = Slow(j);
					float v = Math.Abs(a - b) >= s ? Math.Min(a, b) + s : 0.5f * (a + b + (float)Math.Sqrt(2 * s * s - (a - b) * (a - b)));
					if (v < t[j]) { t[j] = v; queue.Add(Key(v, j)); }
				}
				Next(i % n - 1, i / n); Next(i % n + 1, i / n); Next(i % n, i / n - 1); Next(i % n, i / n + 1);
			}
			return t;
		}
	}
}
