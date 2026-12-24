// Animals acting on craft: bird strikes; a pack's animals made to (pushesCraft, ramsBoats) shoving a craft they walk into and ramming
// boats, none of ours; and pack makers' own behaviours (FaunaBehaviour). One physical rule for every hit (Logic/Impact.cs,
// FaunaApi.Hit). Only simulated animals near a loaded craft count; the settings page switches each kind off.
using System;
using System.Collections.Generic;
using System.Linq;
using KerbinFauna.Logic;
using UnityEngine;

namespace KerbinFauna
{
	public sealed partial class FaunaWorld
	{
		internal static int Strikes, Shoves, Rams, Broken, Touches, Bumps, Runover;   // since the scene started (the in-game tests read them)
		// a steady shove, applied every physics step while the animal leans on the part (renewed each frame it still does)
		struct Lean { public Part part; public Vector3d force, at; public float until; }
		readonly List<Lean> leans = new List<Lean>();
		readonly Dictionary<Part, Collider[]> partColliders = new Dictionary<Part, Collider[]>();
		// a ram: one swimmer of the herd heads for a boat at burst speed until it hits or gives up; then the herd rests from it
		sealed class Ram { public int i; public Vessel v; public float until; }
		readonly Dictionary<LiveHerd, Ram> ramming = new Dictionary<LiveHerd, Ram>();
		readonly Dictionary<LiveHerd, float> ramRest = new Dictionary<LiveHerd, float>();
		readonly System.Random ramDice = new System.Random(11);
		internal static float RamChance = 1f / 3, RamRest = 60;   // the in-game test makes every alarm a ram
		internal static Vector3d? TestCraftVelocity;   // the in-game test carries a craft on rails, where KSP's speed reading is garbage
		static Vector3d VelocityOf(Vessel v) => TestCraftVelocity ?? (v.packed && v.LandedOrSplashed ? Vector3d.zero : v.srf_velocity);   // parked on rails (a scene just loaded): it stands still, whatever KSP reads

		// ---- world helpers for behaviours ----

		internal static Vector3d AnimalVelocity(LiveHerd h, int i)
		{
			Animal a = h.herd.A[i];
			Vector3d o = HerdWorld(h, 0, 0), east = (HerdWorld(h, 1, 0) - o).normalized, north = (HerdWorld(h, 0, 1) - o).normalized, up = (o - h.body.position).normalized;
			return (east * Math.Cos(a.Heading) + north * Math.Sin(a.Heading)) * a.Speed + up * a.VZ;
		}

		internal void KillAnimal(LiveHerd h, int i)
		{
			if (!h.herd.A[i].Alive) return;
			h.herd.Kill(i, h.sp.Stats.Medium == Medium.Air && h.flock == null);
			RecordDeath(h, i);
		}

		// ---- pack makers' behaviours ----

		static readonly Dictionary<string, Type> behaviourTypes = new Dictionary<string, Type>();
		static readonly HashSet<string> brokenBehaviours = new HashSet<string>();

		// the class named in the species' cfg, from any loaded DLL (full name or plain name); null: none, or not found (warned once)
		static Type BehaviourType(SpeciesDef s)
		{
			if (s.Behaviour == null || brokenBehaviours.Contains(s.Name)) return null;
			if (behaviourTypes.TryGetValue(s.Behaviour, out Type t)) return t;
			foreach (AssemblyLoader.LoadedAssembly la in AssemblyLoader.loadedAssemblies)
			{
				Type[] all; try { all = la.assembly.GetTypes(); } catch (System.Reflection.ReflectionTypeLoadException e) { all = e.Types.Where(x => x != null).ToArray(); }
				t = all.FirstOrDefault(x => typeof(FaunaBehaviour).IsAssignableFrom(x) && !x.IsAbstract && (x.FullName == s.Behaviour || x.Name == s.Behaviour));
				if (t != null) break;
			}
			if (t == null) Debug.LogWarning("[KerbinFauna] " + s.Name + ": behaviour " + s.Behaviour + " is in no loaded DLL (a FaunaBehaviour subclass); it behaves as the mod's own");
			return behaviourTypes[s.Behaviour] = t;
		}

		static bool Moved(LiveHerd h) => h.Rooted || h.trails != null;   // not by the herd's own step
		void StartBehaviour(LiveHerd h)
		{
			Type t = BehaviourType(h.sp); if (t == null) return;
			try { h.behaviour = (FaunaBehaviour)Activator.CreateInstance(t); h.view = new FaunaHerd(h); h.member.OwnsMotion = Moved(h) || h.behaviour.OwnsMotion; h.behaviour.Start(h.view); }
			catch (Exception e) { BehaviourFailed(h, "Start", e); }
		}

		void BehaviourFailed(LiveHerd h, string where, Exception e)
		{
			if (brokenBehaviours.Add(h.sp.Name)) Debug.LogError("[KerbinFauna] " + h.sp.Name + ": its behaviour " + h.sp.Behaviour + " failed in " + where + " and is switched off: " + e);
			foreach (LiveHerd o in herds) if (o.sp == h.sp) { o.behaviour = null; o.member.OwnsMotion = Moved(o); }
			h.behaviour = null; h.member.OwnsMotion = Moved(h);
		}

		void EndBehaviour(LiveHerd h)
		{
			if (h.behaviour == null) return;
			try { h.behaviour.End(h.view); } catch (Exception e) { BehaviourFailed(h, "End", e); }
		}

		void Behave(float dt)
		{
			for (int k = 0; k < herds.Count; k++)
			{
				LiveHerd h = herds[k];
				if (h.behaviour == null) continue;
				try { h.behaviour.Step(h.view, dt); } catch (Exception e) { BehaviourFailed(h, "Step", e); }
			}
		}

		// ---- contact with craft ----

		void FixedUpdate()
		{
			float now = Time.time;
			for (int k = leans.Count - 1; k >= 0; k--)
			{
				Lean l = leans[k];
				if (l.until < now || l.part == null || l.part.vessel == null || l.part.Rigidbody == null) { leans.RemoveAt(k); continue; }
				l.part.AddForceAtPosition(l.force, l.at);
			}
		}

		// the part of v whose colliders the sphere (p, r) touches, and where; null: none
		Part Touching(Vessel v, Vector3d p, double r, out Vector3d at)
		{
			at = p; Vector3 q = p; double best = r;
			Part found = null;
			foreach (Part part in v.parts)
			{
				if (part == null) continue;
				if (!partColliders.TryGetValue(part, out Collider[] cs)) { try { cs = part.GetPartColliders(); } catch (NullReferenceException) { cs = new Collider[0]; } partColliders[part] = cs; }
				foreach (Collider c in cs)
				{
					if (c == null || !c.enabled || c.isTrigger) continue;
					if (!c.bounds.Contains(q) && c.bounds.SqrDistance(q) > best * best) continue;
					Vector3 cp = c.ClosestPoint(q);
					double d = (cp - q).magnitude;
					if (d <= best) { best = d; found = part; at = cp; }
				}
			}
			return found;
		}

		// a fast meeting: where the animal was against the craft over the last frame, every radius along the way (a pod at 70 m/s moves
		// 2.3 m a frame; a 30 cm bird fell between two looks, KSP 2026-12-16)
		Part Swept(Vessel v, Vector3d p, double r, Vector3d meet, float dt, out Vector3d at)
		{
			double path = meet.magnitude * dt;
			int n = Math.Min(64, (int)Math.Ceiling(path / Math.Max(r, 0.05)));
			for (int k = 0; k <= n; k++) { Part part = Touching(v, p - meet * (dt * k / Math.Max(n, 1)), r, out at); if (part != null) return part; }
			at = p; return null;
		}

		// ---- trees and rocks (Parallax) ----

		int cursorPosts;
		internal static double PostsMs, PostsWorst;   // the last frame's share of a look-up and the longest: read by the in-game test
		internal static bool TestObstruct = true;

		// the trunks and big rocks round the land herds near the eye, looked up again when a herd has moved on or its world's detail
		// may have changed; one herd a frame.
		void Obstruct()
		{
			Camera cam = FlightCamera.fetch != null ? FlightCamera.fetch.mainCamera : null;
			for (int n = 0; cam != null && n < herds.Count; n++)
			{
				LiveHerd h = herds[cursorPosts = (cursorPosts + 1) % herds.Count];
				if (h.postsComing != null)
				{
					var ms = System.Diagnostics.Stopwatch.StartNew(); bool more = true;
					while (ms.Elapsed.TotalMilliseconds < 1 && (more = h.postsComing.MoveNext())) if (h.postsComing.Current.R > 0) h.posts.Add(h.postsComing.Current);
					PostsMs = ms.Elapsed.TotalMilliseconds; PostsWorst = Math.Max(PostsWorst, PostsMs);
					if (more) { cursorPosts--; return; }   // on with it next frame
					List<Post> all = h.posts; h.postsComing = null; h.posts = null;
					if (all.Count > 0) h.postsSorting = System.Threading.Tasks.Task.Factory.StartNew(() => new Obstacles(all, h.sp.Stats, h.sp.Width, h.sp.Height));
					else h.herd.Posts = null;
					return;
				}
				if (h.postsSorting != null)
				{
					if (!h.postsSorting.IsCompleted) continue;
					var done = h.postsSorting; h.postsSorting = null;
					bool fresh = h.herd.Posts == null;
					h.herd.Posts = done.Result;
					if (fresh) h.herd.StandClear();
				}
				if (h.sp.Stats.Medium != Medium.Land || h.sp.SeaFloor || h.member.OwnsMotion || !TestObstruct) continue;
				double cx = 0, cy = 0, wide = 0; int alive = 0, first = -1;
				for (int i = 0; i < h.herd.A.Length; i++) if (h.herd.A[i].Alive) { cx += h.herd.A[i].X; cy += h.herd.A[i].Y; alive++; if (first < 0) first = i; }
				if (alive == 0) continue;
				cx /= alive; cy /= alive;
				if (Time.time - h.postsTime < 5 && Herd.Dist(cx - h.postsX, cy - h.postsY) < 15) continue;
				foreach (Animal a in h.herd.A) if (a.Alive) wide = Math.Max(wide, Herd.Dist(a.X - cx, a.Y - cy));
				double alt = h.shownAlt[first]; Vector3d centre = SpotWorld(h, cx, cy, alt);
				if ((centre - (Vector3d)cam.transform.position).magnitude > wide + 600) continue;   // too far off to see one walk through a tree
				double radius = wide + 40;
				h.postsComing = PostsRound(h, () => SpotWorld(h, cx, cy, alt), radius).GetEnumerator(); h.posts = new List<Post>(); PlantPosts(h, cx, cy, radius, h.posts);
				h.postsTime = Time.time; h.postsX = cx; h.postsY = cy;
				return;
			}
		}

		internal static Vector3d SpotWorld(LiveHerd h, double x, double y, double alt) { ToLatLon(h, x, y, out double lat, out double lon); return h.body.GetWorldSurfacePosition(lat, lon, alt); }

		// a point's height over the drawn ground
		internal static float OverGround(CelestialBody b, Vector3d at)
		{
			double lat = b.GetLatitude(at), lon = b.GetLongitude(at);
			return (float)(b.GetAltitude(at) - (DrawnGround.Sample(b, lat, lon, out double g, out _) ? g : b.TerrainAltitude(lat, lon, true)));
		}

		// centre: where that spot is in the world now. R 0: nothing, only a place to stop
		internal static IEnumerable<Post> PostsRound(LiveHerd h, Func<Vector3d> centre, double radius)
		{
			foreach (Vessel v in FlightGlobals.VesselsLoaded.ToArray())
				if (v != null && !v.isEVA && v.LandedOrSplashed && VelocityOf(v).magnitude < 0.3)
					foreach (Post p in CraftPosts(h, v, centre, radius)) yield return p;
			foreach (LiveHerd o in Instance.herds.ToArray())
				if (o.nests != null && o.body == h.body)
					for (int i = 0; i < o.nests.Length; i++)
						if (o.herd.A[i].Alive && (AnimalWorld(o, i) - centre()).magnitude < radius + 2) { FromWorld(h, AnimalWorld(o, i), out double x, out double y); yield return new Post { X = x, Y = y, R = 0.8 * o.nests[i].size, Height = 1.5, Rock = -1, Tree = true }; }
			foreach (ParallaxTrees.Round r in ParallaxTrees.InTheWay(centre(), (float)radius, (float)h.sp.Height, at => OverGround(h.body, centre() + (Vector3d)at)))
			{
				FromWorld(h, centre() + (Vector3d)r.at, out double x, out double y);
				yield return new Post { X = x, Y = y, R = r.radius, Height = r.height, Rock = r.rock, Tree = r.tree };
			}
		}

		// a parked craft: a grid of round posts where a body as tall as this animal's would touch it. What hangs higher is not in its way
		static IEnumerable<Post> CraftPosts(LiveHerd h, Vessel v, Func<Vector3d> centre, double radius)
		{
			double wide = v.vesselSize.magnitude * 0.5, tall = h.sp.Height, step = Math.Max(Math.Max(0.4, 0.5 * h.sp.Width), wide / 40);
			if ((v.CoMD - centre()).magnitude > radius + wide) yield break;
			int n = (int)Math.Ceiling(wide / step);
			for (int ix = -n; ix <= n && v != null; ix++)
				for (int iy = -n; iy <= n && v != null; iy++)
				{
					Vector3d c = v.CoMD, up = (c - h.body.position).normalized, east = Vector3d.Cross(h.body.transform.up, up).normalized, north = Vector3d.Cross(up, east);
					Vector3d at = c + east * (ix * step) + north * (iy * step); at -= up * OverGround(h.body, at);
					float r = (float)Math.Min(0.6 * step, 0.4 * tall);
					if (!Physics.CheckCapsule(at + up * (0.15 * tall + r), at + up * Math.Max(tall - r, 0.15 * tall + r), r, 1, QueryTriggerInteraction.Ignore)) { yield return new Post(); continue; }   // layer 0: parts
					FromWorld(h, at, out double x, out double y);
					yield return new Post { X = x, Y = y, R = 0.7 * step, Height = tall, Rock = -1, Tree = true };
				}
		}

		void Contacts(float dt)
		{
			if (partColliders.Count > 4000) partColliders.Clear();   // parts of craft long gone
			bool strikes = FaunaParams.Strikes(), pushes = FaunaParams.PacksAttack(), rams = pushes, hits = FaunaParams.CraftHit();
			foreach (LiveHerd h in AllFlocks()) h.flock.TrackAll = false;
			foreach (Vessel v in FlightGlobals.VesselsLoaded.ToArray())   // a copy: a part that breaks off makes a new vessel
			{
				if (v == null || v.state == Vessel.State.DEAD || v.mainBody != frameBody || v.parts.Count == 0) continue;   // a craft on rails too: it is touched, but a push does nothing to it
				Vector3d c = v.CoMD, sv = VelocityOf(v);
				double vr = Math.Max(v.vesselSize.magnitude * 0.5, 2) + 1;
				if (strikes && sv.magnitude > Impact.StrikeSpeed) foreach (LiveHerd h in AllFlocks()) FlockStrikes(h, v, c, vr, sv, dt);   // a flock put here by hand strikes too
				foreach (LiveHerd h in herds)
				{
					if (h.body != v.mainBody || h.school != null || h.flock != null || h.Rooted) continue;
					Medium m = h.sp.Stats.Medium;
					bool strike = strikes && m == Medium.Air, push = pushes && m == Medium.Land && h.sp.PushesCraft, hit = hits && !push && m != Medium.Water &&   // a bird on the ground too
						 !v.isEVA && sv.magnitude > 1;
					if (!strike && !push && !hit && h.behaviour == null) continue;
					if ((HerdWorld(h, 0, 0) - c).magnitude > h.herd.S.Range + h.herd.S.Spread + vr + 2000) continue;   // the whole herd far off (the centre at sea level: generous)
					Vector3d up = (c - h.body.position).normalized;
					for (int i = 0; i < h.herd.A.Length; i++)
					{
						Animal a = h.herd.A[i];
						if (!a.Alive) continue;
						float k = SizeOf(h, i);
						double r = 0.5 * Math.Max(h.sp.Length, h.sp.Height) * k;
						Vector3d p = AnimalWorld(h, i) + up * (h.sp.Height * 0.5 * k);
						Vector3d meet = AnimalVelocity(h, i) - sv;
						double reach = vr + r + (strike || hit ? meet.magnitude * dt : 0);
						if ((p - c).sqrMagnitude > reach * reach) continue;
						Part part = strike && a.Z > 1 || hit ? Swept(v, p, r, meet, dt, out Vector3d at) : Touching(v, p, r, out at);
						if (part == null) continue;
						if (h.behaviour != null) { Touches++; try { h.behaviour.Touch(h.view, i, part, meet); } catch (Exception e) { BehaviourFailed(h, "Touch", e); } }
						double kg = h.sp.Mass * k * k * k;
						if (strike && a.Z > 1 && meet.magnitude > Impact.StrikeSpeed)
						{
							Strikes++; if (FaunaApi.Hit(part, kg, meet, at)) Broken++;
							KillAnimal(h, i);
						}
						else if (push) Shove(h, i, part, at, p, meet, kg);
						else if (hit && (m == Medium.Land || a.Z <= 1)) RunInto(h, i, v, part, at, p, c, sv, kg, k, dt);
					}
				}
				if (rams && (v.Splashed || v.altitude < 0)) RamFrom(v, c);
			}
		}

		// a moving craft runs into a land animal: both go on at one speed. Nudged it is pushed aside and its herd bolts; a hard hit kills it
		// and its body slides on with the craft's speed
		void RunInto(LiveHerd h, int i, Vessel v, Part part, Vector3d at, Vector3d p, Vector3d c, Vector3d sv, double kg, double k, float dt)
		{
			ref Animal a = ref h.herd.A[i];
			Vector3d up = (p - h.body.position).normalized;
			FromWorld(h, at, out double tx, out double ty);
			// its body is a capsule, not the ball it was looked for with: past its flank by more than half its width is a miss
			double ux = Math.Cos(a.Heading), uy = Math.Sin(a.Heading), ends = Math.Max(0, 0.5 * (h.sp.Length - h.sp.Width) * k), along = Math.Max(-ends, Math.Min(ends, (tx - a.X) * ux + (ty - a.Y) * uy));
			double ox = a.X + along * ux - tx, oy = a.Y + along * uy - ty, gap = 0.5 * h.sp.Width * k - Herd.Dist(ox, oy);
			if (gap < -0.1) return;
			Vector3d n = (p - at).magnitude > 0.05 ? (p - at).normalized : sv.normalized, meet = sv - AnimalVelocity(h, i);
			double closing = Vector3d.Dot(meet, n), craft = Math.Max(v.totalMass * 1000, 1);
			if (closing <= 0) return;
			double kick = Impact.Kick(kg, craft, closing);
			if (FaunaApi.Hit(part, kg * craft / (kg + craft), -closing * n, at)) Broken++;
			if (kick > Impact.Deadly)
			{
				Runover++;
				FromWorld(h, p + sv.normalized, out double fx, out double fy); FromWorld(h, p, out double px, out double py);
				a.Heading = Math.Atan2(fy - py, fx - px) + 0.6 * (2 * Mathf.Repeat(i * 0.618f, 1f) - 1); a.Speed = Vector3d.Exclude(up, sv).magnitude * craft / (kg + craft);
				KillAnimal(h, i);
			}
			else
			{
				// aside: away from what touches it, or from the craft's middle if that is right on top of it
				Bumps++;
				if (Herd.Dist(ox, oy) < 0.05) { FromWorld(h, c, out double cx, out double cy); ox = a.X - cx; oy = a.Y - cy; }
				double d = Math.Max(Herd.Dist(ox, oy), 1e-6), by = Math.Max(0, gap) + kick * dt;
				by = Math.Min(by, (kick + 1) * dt * 2);
				a.X += ox / d * by; a.Y += oy / d * by;
			}
			if (a.State != AnimalState.Flee || !a.Alive) h.herd.Threaten(tx, ty, 8, h.sp.Stats.FleeRadius);
		}

		// a heavy animal walking into a craft: it leans on it with what its feet hold, a charge also gives its momentum once; it can't
		// walk through, and turns aside
		void Shove(LiveHerd h, int i, Part part, Vector3d at, Vector3d p, Vector3d meet, double kg)
		{
			Vector3d up = (p - h.body.position).normalized, into = Vector3d.Exclude(up, at - p);
			if (into.magnitude < 1e-3 || Vector3d.Dot(meet, into) <= 0) return;   // not moving into it
			into = into.normalized;
			ref Animal a = ref h.herd.A[i];
			if (a.Speed > h.herd.S.TrotSpeed) { Shoves++; if (FaunaApi.Hit(part, kg, Vector3d.Dot(meet, into) * into, at)) Broken++; }
			leans.Add(new Lean { part = part, force = into * Impact.Push(kg, h.body.GeeASL * 9.81), at = at, until = Time.time + 0.1f });
			if (a.Speed > h.herd.S.TrotSpeed) a.Speed = h.herd.S.WalkSpeed;   // the charge is spent on the craft
			// stopped by it: its motion into the craft goes, and it heads along the craft's side
			FromWorld(h, p + into, out double ix, out double iy);
			double dx = ix - a.X, dy = iy - a.Y, n = Math.Sqrt(dx * dx + dy * dy);
			if (n < 1e-6) return;
			dx /= n; dy /= n;
			double hx = Math.Cos(a.Heading), hy = Math.Sin(a.Heading), along = hx * -dy + hy * dx;
			a.Heading = Math.Atan2(along >= 0 ? dx : -dx, along >= 0 ? -dy : dy);
			a.TargetX = a.X + Math.Cos(a.Heading) * 20; a.TargetY = a.Y + Math.Sin(a.Heading) * 20;
		}

		// birds of a GPU flock: every bird's position comes back twice a second while a fast craft is near (moved on by its velocity since)
		void FlockStrikes(LiveHerd h, Vessel v, Vector3d c, double vr, Vector3d sv, float dt)
		{
			BirdFlock f = h.flock;
			Matrix4x4 to = SchoolFrame(h);
			Vector3 cl = to.inverse.MultiplyPoint3x4(c);
			if (new Vector2(cl.x - f.Centre.x, cl.y - f.Centre.y).magnitude > f.Width + 500 + vr || Math.Abs(cl.z - f.Centre.z) > 500 + vr) return;
			f.TrackAll = true;
			Vector4[] ps = f.Last, vs = f.LastVel;
			if (ps == null || vs == null || ps.Length != vs.Length) return;
			float age = Time.time - f.LastTime;
			double r0 = Math.Max(0.5 * f.Body, 0.15);
			for (int k = 0; k < ps.Length; k++)
			{
				if (ps[k].w != 1f) continue;   // dead or on the ground
				float size = Variety.SwarmSize((uint)k); double r = r0 * size;   // its own size, as the GPU draws it
				Vector3 lp = (Vector3)ps[k] + (Vector3)vs[k] * age;
				Vector3d p = to.MultiplyPoint3x4(lp), meet = (Vector3d)to.MultiplyVector(vs[k]) - sv;
				double reach = vr + r + meet.magnitude * dt;
				if ((p - c).sqrMagnitude > reach * reach || meet.magnitude < Impact.StrikeSpeed) continue;
				Part part = Swept(v, p, r, meet, dt, out Vector3d at);
				if (part == null) continue;
				Strikes++; if (FaunaApi.Hit(part, h.sp.Mass * size * size * size, meet, at)) Broken++;
				f.Kill(k); ps[k].w = 0f;
			}
		}

		// a boat or submarine in the flee radius of a swimmer herd made to ram (ramsBoats): one of them may ram it
		void RamFrom(Vessel v, Vector3d c)
		{
			foreach (LiveHerd h in herds)
			{
				if (h.body != v.mainBody || h.school != null || h.sp.Stats.Medium != Medium.Water || h.behaviour != null || !h.sp.RamsBoats) continue;
				if (ramming.ContainsKey(h) || ramRest.TryGetValue(h, out float rest) && Time.time < rest) continue;
				int best = -1; double bd = h.sp.Stats.FleeRadius;
				for (int i = 0; i < h.herd.A.Length; i++) if (h.herd.A[i].Alive) { double d = (AnimalWorld(h, i) - c).magnitude; if (d < bd) { bd = d; best = i; } }
				if (best < 0) continue;
				ramRest[h] = Time.time + RamRest;   // one alarm, one chance
				if (ramDice.NextDouble() >= RamChance) continue;
				ramming[h] = new Ram { i = best, v = v, until = Time.time + 8f };
			}
		}

		// after the herds' step: a ramming swimmer heads for its boat at burst speed (its herd's step would have it flee)
		void RamSteer(float dt)
		{
			if (ramming.Count == 0) return;
			foreach (var kv in ramming.ToList())
			{
				LiveHerd h = kv.Key; Ram ram = kv.Value;
				bool gone = !herds.Contains(h) || ram.v == null || !ram.v.loaded || !h.herd.A[ram.i].Alive || Time.time > ram.until;
				if (gone) { ramming.Remove(h); continue; }
				ref Animal a = ref h.herd.A[ram.i];
				Vector3d c = ram.v.CoMD;
				FromWorld(h, c, out double tx, out double ty);
				double dx = tx - a.X, dy = ty - a.Y, n = Math.Sqrt(dx * dx + dy * dy), burst = h.herd.S.RunSpeed;
				a.Heading = Math.Atan2(dy, dx); a.Speed = burst; a.State = AnimalState.Chase;
				double step = Math.Min(n, burst * dt);
				if (n > 1e-6) { a.X += dx / n * step; a.Y += dy / n * step; }
				double want = Math.Min(h.body.GetAltitude(c) - 0.5, -0.5);   // up to just under the hull, never out of the water
				a.VZ = Math.Max(-burst, Math.Min(burst, (want - a.Z) / Math.Max(dt, 1e-3)));
				a.Z += Math.Max(-burst * dt, Math.Min(burst * dt, want - a.Z));
				float k = SizeOf(h, ram.i);
				double r = 0.5 * h.sp.Length * k;
				Vector3d p = AnimalWorld(h, ram.i);
				if ((p - c).magnitude > Math.Max(ram.v.vesselSize.magnitude * 0.5, 2) + r + 1) continue;
				Part part = Touching(ram.v, p, r, out Vector3d at);
				if (part == null) continue;
				Rams++; if (FaunaApi.Hit(part, h.sp.Mass * k * k * k, AnimalVelocity(h, ram.i) - VelocityOf(ram.v), at)) Broken++;
				h.herd.Threaten(a.X, a.Y, 10, h.sp.Stats.FleeRadius);   // then it and its herd make off
				ramming.Remove(h);
			}
		}
	}
}
