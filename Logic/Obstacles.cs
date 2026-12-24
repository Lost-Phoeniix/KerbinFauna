// Pure C#: what a land animal can't walk through (tree trunks, big rocks) as round posts in the herd's frame. An animal looks ahead
// and takes the tangent past a post (Steer); its body, a capsule, never overlaps one (KeepOut). Low rocks it doesn't
// go round it steps onto (Lift). What is too low to matter is left out by the game side (FaunaWorld.Obstruct).
using System;
using System.Collections.Generic;
using System.Linq;

namespace KerbinFauna.Logic
{
	public struct Post { public double X, Y, R, Height; public int Rock; public bool Tree; }   // Rock: the same for the posts of one rock; Tree: never stood on

	public sealed class Obstacles
	{
		// It goes round a low rock only where it fits between that and the next one it goes round (body lengths of room), else it steps onto it
		// (Lift): in a patch of rocks a herd got caught (Tylo, KSP 2026-12-22). What is over half as tall as the animal, a trunk above all, it
		// always goes round.
		// 1.5: of 240 fleeing on the rocks KSP found on Duna and on Tylo (tests/rocks) none got caught; at 0.3 and at 4 some did.
		const double Gap = 1.5;
		const double Cell = 8;

		public readonly List<Post> Posts = new List<Post>();
		readonly Dictionary<long, List<int>> cells = new Dictionary<long, List<int>>();
		readonly Dictionary<long, List<Post>> low = new Dictionary<long, List<Post>>();   // the rest, by cell
		readonly double wide, ends;   // the capsule: half its width, and how far its round ends lie from the middle
		readonly double half;   // of its height: what is no taller it can step onto
		readonly double look, fastest;   // s it looks ahead; m/s it is moved aside at most

		public Obstacles(List<Post> found, SpeciesStats s, double width, double height)
		{
			wide = Math.Min(width, s.BodyLength) / 2; ends = s.BodyLength / 2 - wide; look = 1.5; fastest = s.RunSpeed; half = height / 2;
			double room = Gap * s.BodyLength;
			foreach (IGrouping<int, Post> rock in found.GroupBy(p => p.Rock).OrderByDescending(r => r.Max(p => p.Height)))
			{
				bool tall = rock.Max(p => p.Height) > half;
				if (!tall && rock.Any(p => Near(p.X, p.Y)?.Any(i => Herd.Dist(Posts[i].X - p.X, Posts[i].Y - p.Y) < Posts[i].R + p.R + room) ?? false))
				{
					// a tree is no floor (nor what is twice as tall as wide): the 50 m colossus rose onto 15 m trees and their hanging branches
					foreach (Post p in rock) if (!p.Tree && (p.Height < 4 * p.R || rock.Count() > 1)) Put(low, p, p.R + s.BodyLength + Ramp(s.RunSpeed), p);
					continue;
				}
				foreach (Post p in rock) { Put(cells, p, p.R + s.BodyLength + Ahead(s.RunSpeed), Posts.Count); Posts.Add(p); }
			}
		}

		static void Put<T>(Dictionary<long, List<T>> to, Post p, double reach, T what)
		{
			for (long x = At(p.X - reach); x <= At(p.X + reach); x++)
				for (long y = At(p.Y - reach); y <= At(p.Y + reach); y++)
				{
					long k = Key(x, y);
					if (!to.TryGetValue(k, out List<T> l)) to[k] = l = new List<T>();
					l.Add(what);
				}
		}

		static long Key(long x, long y) => (x << 32) ^ (y & 0xffffffffL);
		static double Ramp(double speed) => Math.Max(0.5, speed * 0.25);   // m before a rock it starts to rise

		/// <summary>How high its body stands over the ground on the low rocks it doesn't go round: on top of the highest under it, rising and coming down beside it.</summary>
		public double Lift(in Animal a)
		{
			double ux = Math.Cos(a.Heading), uy = Math.Sin(a.Heading), ramp = Ramp(a.Speed), lift = 0, x = a.X, y = a.Y;
			void On(Post p, double t)
			{
				if (t <= 0) return;
				t = Math.Min(1, t);
				lift = Math.Max(lift, p.Height * t * t * (3 - 2 * t));
			}
			double Beside(Post p)
			{
				double ox = x - p.X, oy = y - p.Y, e = Math.Max(-ends, Math.Min(ends, -(ox * ux + oy * uy)));
				return Herd.Dist(ox + e * ux, oy + e * uy) - p.R - wide;
			}
			if (low.TryGetValue(Key(At(x), At(y)), out List<Post> under)) foreach (Post p in under) On(p, 1 - Beside(p) / ramp);
			// one it goes round now but stood on when the rocks were looked up again: it stays up till it is off it
			List<int> near = Near(x, y);
			if (near != null) foreach (int i in near) if (Posts[i].Height <= half && !Posts[i].Tree) On(Posts[i], -Beside(Posts[i]) / wide);
			return lift;
		}

		static long At(double v) => (long)Math.Floor(v / Cell);
		double Ahead(double speed) => Math.Max(4 * wide, speed * look);
		List<int> Near(double x, double y) => cells.TryGetValue(Key(At(x), At(y)), out List<int> l) ? l : null;

		/// <summary>m to the nearest part of a craft (posts with Rock -1); double.MaxValue: none near.</summary>
		public double ToHull(double x, double y) { double d = double.MaxValue; foreach (Post p in Posts) if (p.Rock == -1) d = Math.Min(d, Herd.Dist(p.X - x, p.Y - y) - p.R); return d; }

		/// <summary>Room for an animal to stand at (x, y), whichever way it faces.</summary>
		public bool Free(double x, double y)
		{
			List<int> near = Near(x, y);
			if (near != null) foreach (int i in near) if (Herd.Dist(Posts[i].X - x, Posts[i].Y - y) < Posts[i].R + wide + ends) return false;
			return true;
		}

		/// <summary>Turns the wanted direction past the posts in the way, the shorter way round. `far`: m to where it is going (posts beyond don't matter); least: by the smaller turn, whatever way it faces.</summary>
		public void Steer(in Animal a, ref double dx, ref double dy, double far, bool least = false)
		{
			List<int> near = Near(a.X, a.Y);
			double len = Herd.Dist(dx, dy);
			if (near == null || len < 1e-6) return;
			double want = Math.Atan2(dy, dx);
			int first = Blocked(near, a, want, far);
			if (first < 0) return;
			// the side it already heads for, or the one its way passes on
			double off = Herd.Wrap(Math.Atan2(Posts[first].Y - a.Y, Posts[first].X - a.X) - want), now = Herd.Wrap(Math.Atan2(Posts[first].Y - a.Y, Posts[first].X - a.X) - a.Heading);
			int side = !least && Math.Abs(now) > 0.02 && Math.Abs(now) < Math.PI / 2 ? -Math.Sign(now) : off > 0 ? -1 : 1;
			double t = Round(near, a, want, far, side), other = Math.Abs(Herd.Wrap(t - want)) > 1.7 ? Round(near, a, want, far, -side) : t;
			if (Math.Abs(Herd.Wrap(other - want)) < Math.Abs(Herd.Wrap(t - want)) - 0.5) t = other;
			dx = Math.Cos(t) * len; dy = Math.Sin(t) * len;
		}

		double Round(List<int> near, in Animal a, double t, double far, int side)
		{
			for (int k = 0; k < 6; k++)   // past one post may lie the next
			{
				int i = Blocked(near, a, t, far);
				if (i < 0) break;
				double ox = Posts[i].X - a.X, oy = Posts[i].Y - a.Y;
				t = Math.Atan2(oy, ox) + side * (Math.Asin(Math.Min(1, Clear(i) / Math.Max(Herd.Dist(ox, oy), 1e-6))) + 0.01);
			}
			return t;
		}

		double Clear(int i) => Posts[i].R + 1.3 * wide;

		// the nearest post within its look ahead that it would touch going that way, or -1
		int Blocked(List<int> near, in Animal a, double t, double far, double sight = 0)
		{
			double ux = Math.Cos(t), uy = Math.Sin(t), ahead = Math.Min(far, Math.Max(sight, ends + Ahead(a.Speed))), best = double.MaxValue; int found = -1;
			foreach (int i in near)
			{
				double ox = Posts[i].X - a.X, oy = Posts[i].Y - a.Y, along = ox * ux + oy * uy;
				if (along <= 0 || along - Posts[i].R > ahead || along >= best || Math.Abs(ux * oy - uy * ox) >= Clear(i)) continue;
				best = along; found = i;
			}
			return found;
		}

		/// <summary>Its way that far along (dx, dy) lies behind rocks: it would have to turn back, or is held already.</summary>
		public bool Shut(in Animal a, double dx, double dy, double far, double want)
		{
			List<int> near = Near(a.X, a.Y);
			if (near == null || Blocked(near, a, Math.Atan2(dy, dx), far) < 0) return false;
			double x = dx, y = dy;
			Steer(a, ref x, ref y, far);
			return a.Speed < 0.2 * want || x * dx + y * dy < 0;
		}

		/// <summary>Is there one near?</summary>
		public bool Any(double x, double y) => Near(x, y) != null;

		public bool Open(in Animal a, double x, double y)
		{
			List<int> near = Near(a.X, a.Y);
			double d = Herd.Dist(x - a.X, y - a.Y);
			return near == null || Blocked(near, a, Math.Atan2(y - a.Y, x - a.X), d, d) < 0;
		}

		/// <summary>The way round to (gx, gy), or as near as it gets, over the free ground 32 squares of half a body round it: its corners (x, y, x, y...).</summary>
		public List<double> Way(double x, double y, double gx, double gy)
		{
			const int N = 65, Mid = N / 2;
			double c = Math.Max(0.5, ends + wide);
			var shut = new bool[N * N]; var cost = new double[N * N]; var from = new int[N * N];
			for (int i = 0; i < N * N; i++) { cost[i] = double.MaxValue; from[i] = -1; }
			for (int i = 0; i < Posts.Count; i++)
			{
				double px = (Posts[i].X - x) / c + Mid, py = (Posts[i].Y - y) / c + Mid, r = Clear(i) / c;
				for (int u = Math.Max(0, (int)Math.Ceiling(px - r)); u <= Math.Min(N - 1, px + r); u++)
					for (int v = Math.Max(0, (int)Math.Ceiling(py - r)); v <= Math.Min(N - 1, py + r); v++)
						if (Herd.Dist(u - px, v - py) < r) shut[v * N + u] = true;
			}
			int start = Mid * N + Mid, goal = start; double best = 0, whole = Herd.Dist(gx - x, gy - y);
			var open = new Queue<int>(); cost[start] = 0; open.Enqueue(start);
			while (open.Count > 0)
			{
				int k = open.Dequeue(), ku = k % N, kv = k / N;
				for (int dv = -1; dv <= 1; dv++)
					for (int du = -1; du <= 1; du++)
					{
						int u = ku + du, v = kv + dv, to = v * N + u;
						if (u < 0 || v < 0 || u >= N || v >= N || to == k || shut[to] && !shut[k]) continue;
						if (du != 0 && dv != 0 && !shut[k] && (shut[kv * N + u] || shut[v * N + ku])) continue;   // not across a corner
						double w = cost[k] + c * (du != 0 && dv != 0 ? 1.4142 : 1) * (shut[to] ? 5 : 1);   // out of a rock it stands in by the nearest side
						if (w < cost[to] - 1e-9) { cost[to] = w; from[to] = k; open.Enqueue(to); }
					}
			}
			for (int k = 0; k < N * N; k++)
			{
				if (shut[k] || cost[k] == double.MaxValue) continue;
				double nearer = whole - Herd.Dist(gx - x - (k % N - Mid) * c, gy - y - (k / N - Mid) * c) - 0.3 * cost[k];   // a long way back for a few metres on is not worth it
				if (nearer > best) { best = nearer; goal = k; }
			}
			var path = new List<int>();
			for (int k = goal; k != start && k >= 0; k = from[k]) path.Insert(0, k);
			var way = new List<double>();
			for (int at = start, i = 0; i < path.Count; i++)
			{
				if (i + 1 < path.Count && Clean(shut, N, at, path[i + 1])) continue;   // straight on to the one after
				at = path[i]; way.Add(x + (at % N - Mid) * c); way.Add(y + (at / N - Mid) * c);
			}
			return way;
		}

		static bool Clean(bool[] shut, int n, int a, int b)
		{
			int du = b % n - a % n, dv = b / n - a / n, m = 2 * Math.Max(Math.Abs(du), Math.Abs(dv));
			for (int i = 1; i <= m; i++) if (shut[(int)Math.Round(a / n + (double)dv * i / m) * n + (int)Math.Round(a % n + (double)du * i / m)]) return false;
			return true;
		}

		/// <summary>Its body out of every post it overlaps; what that takes off its way comes off its speed.</summary>
		public void KeepOut(ref Animal a, double dt)
		{
			List<int> near = Near(a.X, a.Y);
			if (near == null) return;
			double ux = Math.Cos(a.Heading), uy = Math.Sin(a.Heading), x0 = a.X, y0 = a.Y;
			for (int pass = 0; pass < 3; pass++) foreach (int i in near)   // out of one may be into the next
			{
				// the point of its spine nearest the post
				double ox = a.X - Posts[i].X, oy = a.Y - Posts[i].Y, e = Math.Max(-ends, Math.Min(ends, -(ox * ux + oy * uy)));
				ox += e * ux; oy += e * uy;
				double d = Herd.Dist(ox, oy), over = Posts[i].R + wide - d;
				if (over <= 0) continue;
				if (d < 1e-6) { ox = -uy; oy = ux; d = 1; }
				a.X += ox / d * over; a.Y += oy / d * over;
			}
			// never faster than it runs: one that finds itself in a tree (the trees came in round it) walks out, it doesn't jump
			double moved = Herd.Dist(a.X - x0, a.Y - y0);
			if (moved > fastest * dt) { a.X = x0 + (a.X - x0) * fastest * dt / moved; a.Y = y0 + (a.Y - y0) * fastest * dt / moved; }
			double back = (a.X - x0) * ux + (a.Y - y0) * uy;
			if (back < 0 && dt > 0) a.Speed = Math.Max(0, a.Speed + back / dt);
		}
	}
}
