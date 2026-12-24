// Own behaviour for pack makers: a class in their DLL, named in the species' cfg (behaviour = MyPack.MyBehaviour), gets each herd of that
// species. It runs after the mod's own step (or instead of it, OwnsMotion) and when one of its animals touches a craft. CREATORS.md: "Own
// behaviour (code)"; Examples/Behaviour is a worked one. Keep these signatures: packs compile against them.
using System;
using KerbinFauna.Logic;
using UnityEngine;

namespace KerbinFauna
{
	/// <summary>Subclass this in your pack's DLL. One instance per herd; errors switch it off for that species and are logged once.</summary>
	public abstract class FaunaBehaviour
	{
		/// <summary>True: the mod's own herd step is left out, Step moves the animals (X, Y east and north of the herd's centre in m,
		/// Z the height above the ground, or for swimmers the altitude, Heading in radians from east anticlockwise, Speed in m/s).</summary>
		public virtual bool OwnsMotion => false;
		/// <summary>The herd was just made near the craft.</summary>
		public virtual void Start(FaunaHerd herd) { }
		/// <summary>Every frame, after the mod's own step (if any).</summary>
		public virtual void Step(FaunaHerd herd, double dt) { }
		/// <summary>Animal i touches a craft part this frame; meet: its velocity against the part's (m/s, world). The mod's own push and
		/// bird strike still happen; call herd.Hit for your own.</summary>
		public virtual void Touch(FaunaHerd herd, int i, Part part, Vector3d meet) { }
		/// <summary>The herd goes (left behind, or the scene ends).</summary>
		public virtual void End(FaunaHerd herd) { }
	}

	/// <summary>A herd as a behaviour sees it: its animals, where they are in the world, and what they can do to craft.</summary>
	public sealed class FaunaHerd
	{
		internal readonly FaunaWorld.LiveHerd h;
		internal FaunaHerd(FaunaWorld.LiveHerd herd) { h = herd; }

		public SpeciesDef Species => h.sp;
		public SpeciesStats Stats => h.sp.Stats;
		public CelestialBody Body => h.body;
		/// <summary>The animals (Herd.A): change X, Y, Z, Heading, Speed, State as you like; Alive false is gone.</summary>
		public Herd Herd => h.herd;
		public int Count => h.herd.A.Length;
		/// <summary>True: the mod's own step leaves this herd to you from now on (switch it on and off as you need).</summary>
		public bool OwnsMotion { get => h.member.OwnsMotion; set => h.member.OwnsMotion = value; }
		/// <summary>Its size against its kind's, 0.9 to 1.1 (its mass: the cube).</summary>
		public float Size(int i) => FaunaWorld.SizeOf(h, i);
		/// <summary>Where animal i is (world space, at its feet).</summary>
		public Vector3d World(int i) => FaunaWorld.AnimalWorld(h, i);
		/// <summary>A world position in the herd's frame: m east and north of its centre.</summary>
		public void Local(Vector3d world, out double x, out double y) => FaunaWorld.FromWorld(h, world, out x, out y);
		/// <summary>The ground (or sea floor) under animal i, m above sea level.</summary>
		public double Ground(int i) => h.shownAlt[i];
		/// <summary>Animal i's velocity against the ground (world space, m/s).</summary>
		public Vector3d Velocity(int i) => FaunaWorld.AnimalVelocity(h, i);
		/// <summary>The nearest loaded craft to animal i within range (m), or null.</summary>
		public Vessel Craft(int i, double range)
		{
			Vector3d p = World(i); Vessel best = null; double d = range;
			foreach (Vessel v in FlightGlobals.VesselsLoaded) if (v != null && v.mainBody == h.body && (v.CoMD - p).magnitude < d) { d = (v.CoMD - p).magnitude; best = v; }
			return best;
		}
		/// <summary>Animal i hits a part at meet (m/s, its velocity against the part's): the part takes its momentum and breaks when the
		/// hit carries more energy than the part survives (Logic/Impact.cs). True: it broke.</summary>
		public bool Hit(int i, Part part, Vector3d meet, Vector3d at) => FaunaApi.Hit(part, h.sp.Mass * Math.Pow(Size(i), 3), meet, at);
		/// <summary>Animal i dies (its place fills again after the species' regrow time).</summary>
		public void Kill(int i) => FaunaWorld.Instance?.KillAnimal(h, i);
	}
}
