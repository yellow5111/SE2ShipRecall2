using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Linq;
using System.Reflection;
using Keen.Game2.Simulation.GameSystems.Identities;
using Keen.Game2.Simulation.GameSystems.Ownership;
using Keen.Game2.Simulation.WorldObjects.Characters;
using Keen.Game2.Simulation.WorldObjects.CubeBlocks;
using Keen.Game2.Simulation.WorldObjects.CubeBlocks.MechanicalBlocks;
using Keen.Game2.Simulation.WorldObjects.CubeBlocks.MechanicalBlocks.Wheels;
using Keen.Game2.Simulation.WorldObjects.CubeBlocks.Pilotable;
using Keen.Game2.Simulation.WorldObjects.CubeGrids;
using Keen.Game2.Simulation.WorldObjects.CubeGrids.Physicss;
using Keen.Game2.Simulation.WorldObjects.Movement;
using Keen.Game2.Simulation.WorldObjects.Shared.Movement;
using Keen.VRage.Core;
using Keen.VRage.Core.Game.Components;
using Keen.VRage.Core.Game.Data;
using Keen.VRage.Core.Game.GameSystems.Queries;
using Keen.VRage.Core.Game.Systems;
using Keen.VRage.DCS.Accessors;
using Keen.VRage.DCS.Components;
using Keen.VRage.DCS.Scenes;
using Keen.VRage.Library.Mathematics;
using Keen.VRage.Library.Memory;
using Keen.VRage.Physics;
using Keen.VRage.Physics.Data;
using Keen.VRage.Physics.Queries;
using Keen.VRage.Voxels.Components;
using Keen.VRage.Voxels.Components.Flora;
using SE2Core;

namespace SE2ShipRecall2.Game;

internal static class RecallFlight
{
	private enum Phase
	{
		Unlocking,
		Path,
		Hover,
		Descend,
		Settle,
		RoverPlace,
		RoverDrive,
		RoverPark,
		CraneRelease,
		CraneDepart
	}

	private enum HitKind
	{
		Ground,
		Foliage,
		Grid,
		Other
	}

	private sealed class Run
	{
		public ShipInfo Ship;

		public Phase Phase;

		public int PhaseTicks;

		public int Ticks;

		public bool Landing;

		public bool InGravity;

		public bool OnGrid;

		public float G;

		public bool Rover;

		public Vector3D Target;

		public float RideHeight;

		public int StuckTicks;

		public int ReverseTicks;

		public int Stucks;

		public float SteerHold;

		public Vector3 Up;

		public Vector3 LocalDown;

		public Vector3 LocalFwd;

		public Vector3D Land;

		public Vector3D Hover;

		public Vector3 FinalHeading;

		public Vector3 Heading;

		public FlightPath Path;

		public double S;

		public float Brake;

		public Vector3 CmdPrev;

		public Vector3 Disturbance;

		public Vector3 DesPrev;

		public Vector3 AccelSmooth;

		public Vector3 DesLimited;

		public float MaxAccel;

		public float MaxAngAccel;

		public Vector3 WLimited;

		public bool HasCmd;

		public Vector3 VelPrev;

		public Vector3 Bias;

		public int HookSeen;

		public int HookMissing;

		public int LastDriveTick = -2;

		public bool DirectDrive;

		public Vector3 PlayerVelocity;

		public int Stalled;

		public int Thumps;

		public int Bursts;

		public float GearDepth;

		public string SeatSource = "";

		public CranePayload? Payload;

		public Vector3 AttitudeUp;

		public bool Creeping;

		public List<MagneticBlockComponent> AutoLockOff = new List<MagneticBlockComponent>();

		public bool Foliage;

		public Vector3 Dodge;

		public bool HoverOnly;

		public float MinHoverH;
	}

	private sealed class CraneAssembly
	{
		public ShipInfo Rover;

		public PlayerView View;

		public List<Entity> Spawned = new List<Entity>();

		public Vector3 Up;

		public Vector3 Fwd;

		public float RideHeight;

		public ShipInfo? Crane;

		public Quaternion CraneQ;

		public int Ticks;
	}

	private static Run? _run;

	private static Session? _server;

	private static IPhysics? _physics;

	private static int _coreCheckTick;

	private static DateTime _lastTeleport = DateTime.MinValue;

	private static int _scanTick;

	private static int _errors;

	private static int _turnSide = 1;

	private static int _unknownHitsLogged;

	private const float Dt = 1f / 60f;

	public static volatile Entity? ActiveRoot;

	public static Vector3 Flames;

	public static volatile bool ThrustOn;

	public static Vector3 ThrustAccel;

	public static Vector3 ThrustAchieved;

	public static volatile int HookTicks;

	private static readonly Vector3[] SphereDirs = BuildSphereDirs();

	private static Quaternion _roverPlace;

	private static CraneAssembly? _crane;

	private static IdentityId? _npc;

	public static void Tick(Session server)
	{
		if (server != _server)
		{
			_server = server;
			_physics = server.Get<IPhysics>();
			Abort(null);
		}
		try
		{
			PlayerView view = Shared.View;
			if (Shared.MenuOpen && view != null && ++_scanTick % 30 == 1)
			{
				ShipScan.Scan(server, view, _run?.Ship.Root);
			}
			(object, PlayerView) result;
			while (Shared.Requests.TryDequeue(out result))
			{
				Start(result.Item1, result.Item2);
			}
			DropShip.ServerTick(server);
			if (_run != null)
			{
				Step(_run);
			}
			else if (_crane != null)
			{
				StepCraneAssembly();
			}
			if (++_coreCheckTick % 60 == 0)
			{
				CoreWatch.Check(server, _lastTeleport);
			}
		}
		catch (Exception value)
		{
			if (_errors++ < 10)
			{
				Log.Write($"Server tick failed: {value}");
			}
			Abort("internal error");
		}
	}

	public static void Begin(object handle, PlayerView view)
	{
		Start(handle, view);
	}

	private static void Start(object handle, PlayerView view)
	{
		if (_run != null || _crane != null)
		{
			Shared.Toast((_run?.Ship.Facts.Name ?? "A ship") + " is already on its way");
			return;
		}
		if (!(handle is Entity key) || !ShipScan.Known.ContainsKey(key))
		{
			Shared.Toast("That ship is gone");
			return;
		}
		ShipScan.Scan(_server, view, null);
		if (!ShipScan.Known.TryGetValue(key, out ShipInfo value) || !value.Verdict.Ok || value.Grid.GridClosing)
		{
			Shared.Toast((value?.Facts.Name ?? "Ship") + ": " + (value?.Verdict.Reason ?? "not available"));
		}
		else if (value.Verdict.Drive)
		{
			if (!TryStartCrane(value, view))
			{
				StartRover(value, view);
			}
		}
		else
		{
			Launch(value, view, null);
		}
	}

	private static bool Launch(ShipInfo ship, PlayerView view, CranePayload? payload)
	{
		Tuning current = Tuning.Current;
		Stopwatch stopwatch = Stopwatch.StartNew();
		Vector3 vector = NaturalGravity.At(_server, view.Position, view.Gravity);
		float num = M.Len(vector);
		Run run = new Run
		{
			Ship = ship,
			InGravity = (num >= current.GravityThreshold),
			G = num,
			Up = ((num > 0.01f) ? M.Norm(-vector) : M.Norm(view.CameraUp)),
			PlayerVelocity = view.Velocity
		};
		run.Landing = run.InGravity;
		run.Payload = payload;
		if (!run.InGravity && ship.GearsByDirAny)
		{
			string text = SupportGrid(view, ship);
			if (text != null)
			{
				run.Landing = true;
				run.Up = M.Norm(view.CharacterUp);
				Log.Write("Player is standing on a grid (" + text + "); the ship will land on it.");
			}
		}
		int num3;
		if (ship.Verdict.DownDir < 0)
		{
			int num2 = ship.MostGearDir();
			num3 = ((num2 >= 0) ? num2 : 3);
		}
		else
		{
			num3 = ship.Verdict.DownDir;
		}
		int num4 = num3;
		run.LocalDown = M.AxisVector(num4);
		if (ship.SeatForwardDir >= 0 && ship.SeatForwardDir / 2 != num4 / 2)
		{
			run.LocalFwd = M.AxisVector(ship.SeatForwardDir);
			run.SeatSource = ship.SeatSource;
		}
		else
		{
			run.LocalFwd = ((num4 / 2 != 2) ? M.Forward : M.Up);
			run.SeatSource = ((ship.SeatForwardDir >= 0) ? ("grid forward (" + ship.SeatSource + " faces along the gear axis)") : "grid forward (no cockpit)");
		}
		run.GearDepth = payload?.GearDepth ?? ship.GearDepthByDir[num4];
		float num5 = Math.Max(ship.Facts.Mass + (payload?.Rover.Facts.Mass ?? 0f), 1f);
		Thrust6 thrustThere = ship.Facts.ThrustThere;
		float x = thrustThere[4] / num5;
		x = ((!run.Landing) ? (MathF.Min(thrustThere[4], thrustThere[5]) / num5) : MathF.Max(x, (thrustThere[M.Opposite(num4)] / num5 - num) * 0.7f));
		run.Brake = Math.Clamp(x * 0.85f, 2f, current.BrakeAccel);
		float num6 = MathF.Max(MathF.Max(thrustThere[5], thrustThere[4]), run.Landing ? MathF.Max(0f, thrustThere[M.Opposite(num4)] - num5 * num) : 0f);
		run.MaxAccel = Math.Clamp(num6 / num5, 2f, current.MaxAccelCap);
		RigidBodyMassProperties rigidBodyMassProperties = ship.Root.Data.Get<RigidBodyMassProperties>();
		float num7 = MathF.Min(rigidBodyMassProperties.InvInertiaTensor.X, MathF.Min(rigidBodyMassProperties.InvInertiaTensor.Y, rigidBodyMassProperties.InvInertiaTensor.Z));
		float num8 = (ship.Root.Data.TryGet<MaxTorqueData>(out var data) ? data.MaxTorque : 0f);
		run.MaxAngAccel = ((num8 > 0f && num7 > 0f) ? Math.Clamp(num8 * num7, 0.05f, 6f) : 0.3f);
		Vector3 vector2 = M.Norm(M.Flatten(view.CameraForward, run.Up));
		if (M.Len(vector2) < 0.1f)
		{
			vector2 = M.Norm(M.Flatten(view.CameraUp, run.Up));
		}
		_turnSide = -_turnSide;
		if (run.InGravity)
		{
			Terrain.Bind(_server, view.Position);
		}
		else
		{
			Terrain.Unbind();
		}
		List<Vector3D> list;
		if (run.Landing)
		{
			if (!FindLandingSpot(view, ship, run.Up, vector2, out run.Land, out run.Foliage, out string why))
			{
				if (!current.HoverWhenNoSpot || !FindHoverSpot(view, ship, run, vector2, out run.Land, out run.MinHoverH))
				{
					Shared.Toast(ship.Facts.Name + ": " + why);
					Log.Write("Recall of '" + ship.Facts.Name + "' refused: " + why);
					return false;
				}
				run.HoverOnly = payload == null;
				run.Foliage = false;
				Log.Write("No flat ground (" + why + "); it will hover beside the player instead.");
			}
			run.OnGrid = IsGridUnder(run.Land, run.Up, ship);
			if (run.InGravity && !run.OnGrid)
			{
				Terrain.Calibrate(run.Land);
			}
			list = PlanetWaypoints(run, view, ship, vector2);
			Log.Write($"Landing spot {M.Len(run.Land - view.Position):0} m away{(run.OnGrid ? ", on a grid" : "")}{(run.Foliage ? ", trees on it will be blown down" : "")}.");
			Shared.Arrival = new ArrivalMarker(run.Land, run.Up);
		}
		else
		{
			list = SpaceWaypoints(run, view, ship);
		}
		run.Path = new FlightPath(list, current.CruiseSpeed, run.Landing ? current.CruiseSpeed : current.CruiseSpeedSpace, current.PathAccel, run.Brake, current.MaxLateralAccel);
		Vector3 item = run.Path.At(0.0).Dir;
		run.Heading = (run.Landing ? M.Norm(M.Flatten(item, run.Up)) : item);
		int num9 = 0;
		foreach (GearProbe gear in ship.Gears)
		{
			if (gear.Gear.IsLocked && payload == null)
			{
				gear.Gear.RequestUnlock();
				num9++;
			}
			try
			{
				if (gear.Gear.AutoLock)
				{
					gear.Gear.AutoLock = false;
					run.AutoLockOff.Add(gear.Gear);
				}
			}
			catch
			{
			}
		}
		ThrustAchieved = Vector3.Zero;
		if (Tuning.Current.RealThrust)
		{
			float num10 = 0f;
			float num11 = 0f;
			if (ship.Root.Data.TryGet<MaxThrustData>(out var data2))
			{
				num10 = Sum6(data2.Regular.Positive) + Sum6(data2.Regular.Negative);
			}
			Thrust6 thrustThere2 = ship.Facts.ThrustThere;
			num11 = thrustThere2.PX + thrustThere2.NX + thrustThere2.PY + thrustThere2.NY + thrustThere2.PZ + thrustThere2.NZ;
			if (num10 < 0.75f * num11)
			{
				run.DirectDrive = true;
				Log.Write($"'{ship.Facts.Name}': main grid has {num10 / 1000f:0} of {num11 / 1000f:0} kN thrust - flying it directly.");
			}
		}
		_run = run;
		run.Phase = Phase.Unlocking;
		ActiveRoot = ship.Root;
		Publish(RecallPhase.Inbound, run);
		Log.Write($"Recall '{ship.Facts.Name}': {((payload != null) ? "sky crane drop" : ((!run.Landing) ? "space park" : (run.HoverOnly ? "hover beside the player" : "landing")))}, mass {num5:0} kg, radius {ship.Radius:0.0} m, down axis {num4}, nose from {run.SeatSource}, gear depth {run.GearDepth:0.0} m, brake {run.Brake:0.0} m/s², accel {run.MaxAccel:0.0} m/s², turn {run.MaxAngAccel:0.00} rad/s², path {run.Path.Length:0} m through {list.Count} points, {num9} gear unlocked, planned in {stopwatch.ElapsedMilliseconds} ms.");
		if (payload == null)
		{
			Shared.Toast(ship.Facts.Name + " is on its way");
		}
		return true;
	}

	private static List<Vector3D> PlanetWaypoints(Run r, PlayerView view, ShipInfo ship, Vector3 fwdH)
	{
		Tuning current = Tuning.Current;
		Vector3 up = r.Up;
		Vector3D land = r.Land;
		float radius = ship.Radius;
		M.Len(M.Norm(M.Flatten(M.Sub(land, view.Position), up)));
		_ = 0.1f;
		float num = Canopy(land, up, ship, radius + 4f, radius + 14f);
		float num2 = Canopy(land, up, ship, radius + 14f, radius + 45f);
		float num3 = MathF.Max(MathF.Max(r.GearDepth + current.HoverHeight, num + radius * 0.5f + 2f), r.MinHoverH);
		float num4 = MathF.Max(MathF.Max(num3, current.ApproachHeight + radius * 0.5f), num2 + radius + 4f);
		r.Hover = land + M.D(up * num3);
		Vector3D vector3D = Project(view.Position - M.D(fwdH * current.SpawnDistance), land, up) + M.D(up * current.CruiseAltitude);
		Vector3 vector = M.Norm(M.Flatten(M.Sub(land, vector3D), up));
		if (M.Len(vector) < 0.1f)
		{
			vector = fwdH;
		}
		Vector3 vector2 = M.Norm(M.Flatten(M.Sub(view.Position, land), up));
		float num5 = ((Vector3.Dot(Vector3.Cross(vector, vector2), up) >= 0f) ? 1f : (-1f));
		r.FinalHeading = M.Norm(M.Rotate(Quaternion.CreateFromAxisAngle(up, num5 * current.FinalYawDeg * (float)Math.PI / 180f), vector));
		List<Vector3D> list = new List<Vector3D>
		{
			vector3D,
			land - M.D(vector * (current.ApproachDistance + radius)) + M.D(up * num4),
			r.Hover
		};
		LiftOverObstacles(list, up, ship, r);
		Log.Write($"Path heights over the spot: hover {num3:0} m, gate {Vector3.Dot(M.Sub(list[1], land), up):0} m (trees near {num:0} m, far {num2:0} m), entry {Vector3.Dot(M.Sub(list[0], land), up):0} m.");
		return list;
	}

	private static List<Vector3D> SpaceWaypoints(Run r, PlayerView view, ShipInfo ship)
	{
		Tuning current = Tuning.Current;
		Vector3 cameraForward = view.CameraForward;
		Vector3 vector = M.Norm(M.Flatten(view.CameraUp, cameraForward));
		Vector3 vector2 = M.Norm(Vector3.Cross(cameraForward, vector)) * _turnSide;
		float radius = ship.Radius;
		float num = radius + current.ParkGapSpace;
		Vector3D position = view.Position;
		r.Up = vector;
		Vector3D? vector3D = null;
		float[] array = new float[3] { 1f, 1.6f, 2.4f };
		foreach (float num2 in array)
		{
			Vector3[] array2 = new Vector3[10]
			{
				vector2 * 0.8f + cameraForward * 0.6f,
				-vector2 * 0.8f + cameraForward * 0.6f,
				vector * 0.8f + cameraForward * 0.6f,
				-vector * 0.8f + cameraForward * 0.6f,
				vector2,
				-vector2,
				vector,
				-vector,
				cameraForward,
				-cameraForward
			};
			foreach (Vector3 v in array2)
			{
				Vector3D vector3D2 = position + M.D(M.Norm(v) * (num * num2));
				if (SpaceClear(vector3D2, radius + 4f, ship) && LineClear(vector3D2, position, radius * 0.5f, ship, toPlayer: true))
				{
					vector3D = vector3D2;
					break;
				}
			}
		}
		if (!vector3D.HasValue)
		{
			Log.Write("Space: no fully clear parking spot near the player; using the default one.");
		}
		r.Land = vector3D ?? (position + M.D(vector2 * (num * 0.8f) + cameraForward * (num * 0.6f)));
		r.Hover = r.Land;
		List<Vector3D> list = null;
		int num3 = 0;
		(float, float)[] array3 = new (float, float)[12]
		{
			(0f, 0f),
			(40f, 0f),
			(-40f, 0f),
			(0f, 35f),
			(0f, -35f),
			(80f, 0f),
			(-80f, 0f),
			(40f, 35f),
			(-40f, -35f),
			(120f, 0f),
			(-120f, 0f),
			(180f, 0f)
		};
		for (int i = 0; i < array3.Length; i++)
		{
			(float, float) tuple = array3[i];
			float item = tuple.Item1;
			float item2 = tuple.Item2;
			num3++;
			Vector3 vector3 = M.Rotate(M.Mul(Quaternion.CreateFromAxisAngle(vector, item * (float)Math.PI / 180f), Quaternion.CreateFromAxisAngle(M.Norm(Vector3.Cross(cameraForward, vector)), item2 * (float)Math.PI / 180f)), -cameraForward);
			Vector3D vector3D3 = position + M.D(vector3 * current.SpawnDistanceSpace);
			Vector3 vector4 = M.Norm(M.Sub(r.Land, vector3D3));
			Vector3D vector3D4 = r.Land - M.D(vector4 * (60f + radius));
			List<Vector3D> list2 = new List<Vector3D> { vector3D3, vector3D4, r.Land };
			if (list == null)
			{
				list = list2;
			}
			if (SpaceClear(vector3D3, radius + 10f, ship) && LineClear(vector3D3, vector3D4, radius, ship) && LineClear(vector3D4, r.Land, radius, ship))
			{
				list = list2;
				if (num3 > 1)
				{
					Log.Write($"Space: approach from behind the camera was blocked; coming in {item:0}° / {item2:0}° round instead.");
				}
				break;
			}
			if (num3 == 12)
			{
				Log.Write("Space: no clear approach found; flying the default one (the guard will dodge).");
			}
		}
		Vector3 v2 = M.Norm(M.Sub(list[2], list[0]));
		r.FinalHeading = M.Norm(M.Flatten(v2, vector));
		return list;
	}

	private static bool SpaceClear(Vector3D c, float radius, ShipInfo ship)
	{
		Vector3[] sphereDirs = SphereDirs;
		foreach (Vector3 dir in sphereDirs)
		{
			if (CastAll(c, dir, radius, ship).Count > 0)
			{
				return false;
			}
		}
		return true;
	}

	private static bool LineClear(Vector3D a, Vector3D b, float halfWidth, ShipInfo ship, bool toPlayer = false)
	{
		Vector3 vector = M.Sub(b, a);
		float num = M.Len(vector);
		if (num < 1f)
		{
			return true;
		}
		Vector3 vector2 = vector * (1f / num);
		Vector3 vector3 = M.Norm(Vector3.Cross(vector2, (MathF.Abs(vector2.Y) < 0.9f) ? M.Up : M.Right));
		Vector3 vector4 = Vector3.Cross(vector2, vector3);
		Vector3[] array = new Vector3[5]
		{
			Vector3.Zero,
			vector3 * halfWidth,
			-vector3 * halfWidth,
			vector4 * halfWidth,
			-vector4 * halfWidth
		};
		foreach (Vector3 v in array)
		{
			using List<(SweepQueryHit, HitKind)>.Enumerator enumerator = CastAll(a + M.D(v), vector2, num, ship).GetEnumerator();
			if (enumerator.MoveNext())
			{
				HitKind item = enumerator.Current.Item2;
				if (!toPlayer || item != HitKind.Other)
				{
					return false;
				}
			}
		}
		return true;
	}

	private static Vector3[] BuildSphereDirs()
	{
		List<Vector3> list = new List<Vector3>
		{
			M.Right,
			-M.Right,
			M.Up,
			-M.Up,
			M.Forward,
			-M.Forward
		};
		int[] array = new int[2] { -1, 1 };
		foreach (int num in array)
		{
			int[] array2 = new int[2] { -1, 1 };
			foreach (int num2 in array2)
			{
				int[] array3 = new int[2] { -1, 1 };
				foreach (int num3 in array3)
				{
					list.Add(M.Norm(new Vector3(num, num2, num3)));
				}
			}
		}
		return list.ToArray();
	}

	private static void Step(Run r)
	{
		Tuning current = Tuning.Current;
		ShipInfo ship = r.Ship;
		if (ship.Grid.GridClosing)
		{
			Abort("ship destroyed");
			return;
		}
		r.Ticks++;
		r.PhaseTicks++;
		ThrustOn = false;
		if ((float)r.Ticks > current.TimeoutSeconds * 60f && (!r.HoverOnly || r.Phase != Phase.Hover) && r.Phase != Phase.CraneDepart)
		{
			Abort("timed out");
			return;
		}
		DEntityContext data = ship.Root.Data;
		WorldTransform worldTransform = data.GetWorldTransform();
		Vector3D vector3D = WorldTransform.Transform(M.D(data.Get<RigidBodyMassProperties>().CenterOfMass), in worldTransform);
		Vector3 vector = (data.TryGet<RigidBodyData>(out var data2) ? data2.LinearVelocity : Vector3.Zero);
		Vector3D vector3D2 = (r.Landing ? Vector3D.Zero : M.D(r.PlayerVelocity * ((float)r.Ticks * (1f / 60f))));
		float gearH = -1f;
		if (r.Rover)
		{
			StepRover(r, worldTransform, vector3D, vector);
			return;
		}
		switch (r.Phase)
		{
		case Phase.Unlocking:
		{
			int num11 = 0;
			IEnumerable<GearProbe> enumerable;
			if (r.Payload == null)
			{
				IEnumerable<GearProbe> gears = ship.Gears;
				enumerable = gears;
			}
			else
			{
				enumerable = Enumerable.Empty<GearProbe>();
			}
			foreach (GearProbe item7 in enumerable)
			{
				if (item7.Gear.IsLocked)
				{
					num11++;
					if (r.PhaseTicks % 15 == 0)
					{
						item7.Gear.RequestUnlock();
					}
				}
			}
			if (r.PhaseTicks >= 10 && (num11 <= 0 || r.PhaseTicks >= 90))
			{
				if (num11 > 0)
				{
					Abort($"{num11} landing gear wouldn't release");
					return;
				}
				(Vector3D Pos, Vector3 Dir, float Speed) tuple3 = r.Path.At(0.0);
				Vector3D item4 = tuple3.Pos;
				Vector3 item5 = tuple3.Dir;
				float item6 = tuple3.Speed;
				Quaternion q = M.Align(r.LocalFwd, -r.LocalDown, r.Heading, r.Landing ? r.Up : M.Norm(M.Flatten(r.Up, r.Heading)));
				TeleportShip(ship, item4, q, item5 * item6 + (r.Landing ? Vector3.Zero : r.PlayerVelocity));
				ship.Grid.Entity.TryGet<GridPhysicsComponent>()?.SetAlwaysActive(state: true);
				r.DesPrev = item5 * item6;
				r.DesLimited = item5 * item6 + (r.Landing ? Vector3.Zero : r.PlayerVelocity);
				Enter(r, Phase.Path);
				Log.Write($"'{ship.Facts.Name}' entered {M.Len(item4 - (Shared.View?.Position ?? item4)):0} m out.");
			}
			return;
		}
		case Phase.Path:
		{
			Vector3D vector3D3 = vector3D2 + M.D(r.Dodge);
			r.S = r.Path.Project(vector3D - vector3D3, r.S, 40.0);
			var (a, vector2, num4) = r.Path.At(r.S);
			a += vector3D2;
			if (!(r.Landing ? (M.Len(M.Flatten(M.Sub(vector3D, r.Land), r.Up)) < current.ApproachDistance + r.Ship.Radius + 30f) : (M.Len(M.Sub(vector3D, r.Land + vector3D2)) < r.Ship.Radius + 80f)))
			{
				Guard(r, vector3D, vector);
			}
			else if (M.Len(r.Dodge) > 0f)
			{
				r.Dodge = M.ClampLen(r.Dodge, MathF.Max(0f, M.Len(r.Dodge) - 71f / (226f * (float)Math.PI)));
			}
			a += M.D(r.Dodge);
			float num5 = M.Len(M.Sub(a, vector3D));
			Vector3 des = vector2 * num4 + M.ClampLen(M.Sub(a, vector3D) * current.PositionGain, 15f) + (r.Landing ? Vector3.Zero : r.PlayerVelocity);
			Vector3 v = (r.Landing ? M.Flatten(vector2, r.Up) : vector2);
			double num6 = r.Path.Length - r.S;
			float num7 = (float)Math.Clamp(1.0 - num6 / 35.0, 0.0, 1.0);
			num7 = num7 * num7 * (3f - 2f * num7);
			if (M.Len(v) > 0.2f)
			{
				r.Heading = M.Norm(M.Lerp(M.Norm(v), r.FinalHeading, num7));
			}
			Drive(r, ship, worldTransform, vector, des, lean: true);
			if (r.Landing && M.Len(M.Flatten(M.Sub(vector3D, r.Land), r.Up)) < r.Ship.Radius * 2f + 15f)
			{
				gearH = Vector3.Dot(M.Sub(vector3D, r.Land), r.Up) - r.GearDepth;
			}
			Publish(RecallPhase.Inbound, r, vector3D);
			if (r.Ticks % 30 == 0)
			{
				Telemetry(r, vector3D, vector, num5);
			}
			if (num6 < 0.5 && num5 < 3f && M.Len(r.Dodge) < 0.5f)
			{
				if (r.Landing)
				{
					Enter(r, Phase.Hover);
					BlastTrees(r, r.Land + M.D(r.Up * (r.Ship.Radius * 0.5f)), r.Ship.Radius * 1.15f);
				}
				else
				{
					Finish(r, ship.Facts.Name + " has arrived");
				}
			}
			break;
		}
		case Phase.Hover:
		{
			float num10 = (r.HoverOnly ? (0.3f * MathF.Sin((float)r.PhaseTicks * (1f / 60f) * (float)Math.PI * 1.2f)) : 0f);
			Vector3D a2 = r.Hover + M.D(r.Up * num10);
			r.Heading = r.FinalHeading;
			if (!r.HoverOnly && r.Payload == null && r.PhaseTicks % 3 == 0)
			{
				LevelToGround(r, vector3D);
			}
			Drive(r, ship, worldTransform, vector, M.ClampLen(M.Sub(a2, vector3D) * current.PositionGain, 3f), lean: false);
			gearH = GearHeight(ship, vector3D, -r.Up);
			if (!r.HoverOnly)
			{
				Publish(RecallPhase.Landing, r, vector3D);
				if ((float)r.PhaseTicks > current.HoverSeconds * 60f)
				{
					Enter(r, Phase.Descend);
				}
				break;
			}
			Publish(RecallPhase.Hovering, r, vector3D);
			if (r.PhaseTicks == 1)
			{
				Shared.Toast(ship.Facts.Name + " can't land here - hovering, climb aboard");
			}
			if (r.PhaseTicks % 15 == 0 && ship.Seats.Any((SeatComponent s) => s.HasPilot))
			{
				Finish(r, ship.Facts.Name + ": you have control");
				return;
			}
			if (!((float)r.PhaseTicks > current.HoverHoldSeconds * 60f))
			{
				break;
			}
			Finish(r, ship.Facts.Name + " stopped holding its hover");
			return;
		}
		case Phase.Descend:
		{
			if (r.Payload != null)
			{
				gearH = CraneDescend(r, worldTransform, vector3D, vector);
				break;
			}
			Vector3 vector3 = -r.Up;
			float num8 = GearHeight(ship, vector3D, vector3);
			gearH = num8;
			if (num8 < 0f)
			{
				num8 = Vector3.Dot(M.Sub(vector3D, r.Land), r.Up) - r.GearDepth;
			}
			if (r.PhaseTicks == 1 || r.PhaseTicks % 45 == 0)
			{
				BlastTrees(r, r.Land + M.D(r.Up * (r.Ship.Radius * 0.4f)), r.Ship.Radius * 1.1f, quiet: true);
			}
			if (r.Ticks % 30 == 0)
			{
				Telemetry(r, vector3D, vector, 0f);
			}
			if (r.PhaseTicks % 3 == 0)
			{
				LevelToGround(r, vector3D);
			}
			(int Touching, int Total, float Highest) tuple2 = GearContactState(ship, vector3D, vector3, current.GearContactDistance);
			int item = tuple2.Touching;
			int item2 = tuple2.Total;
			float item3 = tuple2.Highest;
			float num9 = (r.Creeping ? current.GearCreepSpeed : Math.Clamp(MathF.Sqrt(2f * current.DescentAccel * MathF.Max(num8 - 0.3f, 0f)), current.DescentSpeedMin, current.DescentSpeedMax));
			Vector3 vector4 = M.ClampLen(M.Flatten(M.Sub(r.Land, vector3D), r.Up) * current.PositionGain, 4f);
			Drive(r, ship, worldTransform, vector, vector4 - r.Up * num9, lean: false);
			Publish(RecallPhase.Landing, r, vector3D);
			if (!r.Creeping && (item > 0 || (num8 >= 0f && num8 < current.GearContactDistance)))
			{
				r.Creeping = true;
				r.Stalled = 0;
				Log.Write($"'{ship.Facts.Name}' first gear down ({item}/{item2} touching, highest gear {item3:0.00} m up); creeping.");
			}
			r.Stalled = ((r.Creeping && Vector3.Dot(vector, vector3) < 0.1f) ? (r.Stalled + 1) : 0);
			if ((item2 > 0 && item == item2) || (r.Creeping && (r.Stalled > 45 || r.PhaseTicks > 480)) || (r.Stalled > 30 && r.PhaseTicks > 360))
			{
				Log.Write($"'{ship.Facts.Name}' touching down: {item}/{item2} gear on the ground (highest {item3:0.00} m), tilt {TiltDeg(r):0}° off level.");
				r.Thumps++;
				Shared.Arrival = null;
				Enter(r, Phase.Settle);
			}
			break;
		}
		case Phase.CraneRelease:
			gearH = 0f;
			CraneRelease(r, worldTransform, vector3D, vector);
			break;
		case Phase.CraneDepart:
			if (CraneDepart(r, worldTransform, vector3D, vector))
			{
				return;
			}
			break;
		case Phase.Settle:
		{
			if (!r.InGravity)
			{
				Drive(r, ship, worldTransform, vector, -r.Up * 0.5f, lean: false);
			}
			Flames = Vector3.Zero;
			gearH = 0f;
			int num = 0;
			int num2 = 0;
			int num3 = 0;
			foreach (GearProbe gear in ship.Gears)
			{
				if (gear.Gear.IsLocked)
				{
					num++;
					num3++;
					continue;
				}
				num3++;
				if (gear.Gear.ReadyToLockEntity != null)
				{
					num2++;
				}
			}
			if (((num3 > 0 && num2 + num == num3) || r.PhaseTicks > 90) && r.PhaseTicks % 15 == 5)
			{
				foreach (GearProbe gear2 in ship.Gears)
				{
					if (!gear2.Gear.IsLocked && gear2.Gear.ReadyToLockEntity != null)
					{
						gear2.Gear.RequestLock();
					}
				}
			}
			if ((num > 0 && (num == num3 || r.PhaseTicks > 120)) || r.PhaseTicks > 180)
			{
				Log.Write($"'{ship.Facts.Name}' gear locked: {num}/{num3}.");
				Run r2 = r;
				string message;
				if (num == num3)
				{
					message = ship.Facts.Name + " has landed";
				}
				else
				{
					message = ((num > 0) ? $"{ship.Facts.Name} has landed ({num}/{num3} gear locked)" : (ship.Facts.Name + " has landed (gear not locked)"));
				}
				Finish(r2, message);
				return;
			}
			break;
		}
		}
		CranePayload payload = r.Payload;
		if (payload != null && !payload.Released)
		{
			CarryPayload(r);
		}
		PublishFx(r, vector3D, vector, gearH);
	}

	private static void Enter(Run r, Phase p)
	{
		r.Phase = p;
		r.PhaseTicks = 0;
		r.Stalled = 0;
	}

	private static void Drive(Run r, ShipInfo ship, WorldTransform wt, Vector3 vel, Vector3 des, bool lean)
	{
		Tuning current = Tuning.Current;
		if (r.HasCmd)
		{
			r.Disturbance = M.ClampLen(M.Lerp(r.Disturbance, vel - r.CmdPrev, 0.35f), 6f);
		}
		Vector3 desLimited = r.DesLimited;
		r.DesLimited += M.ClampLen(des - r.DesLimited, r.MaxAccel * (1f / 60f));
		des = r.DesLimited;
		Vector3 vector = des - r.Disturbance;
		Vector3 v = (des - r.DesPrev) / (1f / 60f);
		r.AccelSmooth = M.Lerp(r.AccelSmooth, M.ClampLen(v, 40f), current.LeanResponse);
		r.DesPrev = des;
		Vector3 vector2 = (lean ? M.ClampLen(M.Flatten(r.AccelSmooth, r.Up) * current.BankPerAccel, current.MaxBank) : Vector3.Zero);
		Vector3 vector3 = M.Norm(((M.Len(r.AttitudeUp) > 0.5f) ? r.AttitudeUp : r.Up) + vector2);
		Vector3 vector4 = M.Norm(M.Flatten(r.Heading, vector3));
		if (M.Len(vector4) < 0.1f)
		{
			vector4 = M.Norm(M.Flatten(M.Rotate(wt.Orientation, M.Rotate(Quaternion.Inverse(Quaternion.CreateFromForwardUp(r.LocalFwd, -r.LocalDown)), M.Forward)), vector3));
		}
		Vector3 vector5 = M.ToRotationVector(M.Mul(M.Align(r.LocalFwd, -r.LocalDown, vector4, vector3), M.Inv(wt.Orientation)));
		float num = M.Len(vector5);
		float num2 = MathF.Min(MathF.Min(current.MaxTurnRate, num * current.TurnGain), MathF.Sqrt(2f * r.MaxAngAccel * 0.8f * num));
		Vector3 vector6 = ((num > 0.0001f) ? (vector5 * (num2 / num)) : Vector3.Zero);
		r.WLimited += M.ClampLen(vector6 - r.WLimited, r.MaxAngAccel * (1f / 60f));
		Vector3 wLimited = r.WLimited;
		if (!current.RealThrust)
		{
			r.DirectDrive = true;
		}
		CranePayload payload = r.Payload;
		bool flag = payload != null && !payload.Released;
		DEntityContext data;
		if (!r.DirectDrive && !flag)
		{
			bool flag2 = r.LastDriveTick == r.Ticks - 1;
			int hookTicks = HookTicks;
			if (flag2 && r.HasCmd)
			{
				r.HookMissing = ((hookTicks == r.HookSeen) ? (r.HookMissing + 1) : 0);
				if (r.HookMissing > 10)
				{
					r.DirectDrive = true;
					Log.Write("'" + ship.Facts.Name + "': the game isn't computing its thrust - flying it directly instead.");
				}
				else if (!r.Creeping)
				{
					r.Bias = M.ClampLen(M.Lerp(r.Bias, (vel - r.VelPrev) / (1f / 60f) - ThrustAchieved, current.ThrustBiasGain), 20f);
				}
			}
			r.HookSeen = hookTicks;
			r.VelPrev = vel;
			r.LastDriveTick = r.Ticks;
			Vector3 v2 = (des - desLimited) / (1f / 60f) + (des - vel) * current.ThrustVelocityGain - r.Bias;
			if (!r.DirectDrive && M.Finite(v2) && M.Finite(wLimited))
			{
				ThrustAccel = M.ClampLen(v2, 60f);
				ThrustOn = true;
				data = ship.Root.Data;
				data.GetWritePtr<RigidBodyData>().AngularVelocity = wLimited;
				r.HasCmd = true;
				return;
			}
		}
		if (M.Finite(vector) && M.Finite(wLimited))
		{
			data = ship.Root.Data;
			ref RigidBodyData writePtr = ref data.GetWritePtr<RigidBodyData>();
			writePtr.LinearVelocity = vector;
			writePtr.AngularVelocity = wLimited;
			r.CmdPrev = vector;
			r.HasCmd = true;
			Vector3 vector7 = Vector3.Transform((r.AccelSmooth + (r.InGravity ? (r.Up * r.G) : Vector3.Zero)) * (ship.Facts.Mass + (flag ? r.Payload.Rover.Facts.Mass : 0f)), Quaternion.Inverse(wt.Orientation));
			Thrust6 thrustThere = ship.Facts.ThrustThere;
			Flames = new Vector3(Frac(vector7.X, thrustThere.PX, thrustThere.NX), Frac(vector7.Y, thrustThere.PY, thrustThere.NY), Frac(vector7.Z, thrustThere.PZ, thrustThere.NZ));
		}
		static float Frac(float num3, float pos, float neg)
		{
			if (!(num3 >= 0f))
			{
				if (!(neg > 1f))
				{
					return 0f;
				}
				return 0f - Math.Min((0f - num3) / neg, 1f);
			}
			if (!(pos > 1f))
			{
				return 0f;
			}
			return Math.Min(num3 / pos, 1f);
		}
	}

	private static void Finish(Run r, string message)
	{
		ShipInfo ship = r.Ship;
		try
		{
			ship.Grid.Entity.TryGet<GridPhysicsComponent>()?.SetAlwaysActive(state: false);
			if (!r.Landing)
			{
				DEntityContext data = ship.Root.Data;
				if (data.Has<RigidBodyData>())
				{
					data = ship.Root.Data;
					ref RigidBodyData writePtr = ref data.GetWritePtr<RigidBodyData>();
					writePtr.LinearVelocity = r.PlayerVelocity;
					writePtr.AngularVelocity = Vector3.Zero;
				}
			}
		}
		catch
		{
		}
		Log.Write($"Recall done: {message} after {(float)r.Ticks / 60f:0.0} s.");
		Shared.Toast(message);
		Publish(RecallPhase.Done, r);
		Clear();
		Shared.Fx = null;
	}

	private static void Abort(string? reason)
	{
		Run run = _run;
		if (run != null)
		{
			try
			{
				run.Ship.Grid.Entity.TryGet<GridPhysicsComponent>()?.SetAlwaysActive(state: false);
			}
			catch
			{
			}
			if (reason != null)
			{
				Log.Write($"Recall of '{run.Ship.Facts.Name}' stopped: {reason}.");
				Shared.Toast(run.Ship.Facts.Name + ": recall stopped (" + reason + ")");
			}
			Shared.Status = new RecallStatus(RecallPhase.Failed, run.Ship.Facts.Name, 0.0);
			Clear();
			Shared.Fx = null;
		}
	}

	private static void Clear()
	{
		Shared.Arrival = null;
		CranePayload cranePayload = _run?.Payload;
		if (cranePayload != null)
		{
			CleanupCrane(cranePayload);
		}
		if (_run != null)
		{
			foreach (MagneticBlockComponent item in _run.AutoLockOff)
			{
				try
				{
					item.AutoLock = true;
				}
				catch
				{
				}
			}
		}
		Run run = _run;
		if (run != null && run.Rover)
		{
			ReleaseControls(run);
		}
		_run = null;
		ActiveRoot = null;
		ThrustOn = false;
		Flames = Vector3.Zero;
	}

	private static float Sum6(Vector3 v)
	{
		return MathF.Abs(v.X) + MathF.Abs(v.Y) + MathF.Abs(v.Z);
	}

	private static void Publish(RecallPhase phase, Run r, Vector3D? com = null)
	{
		double distance = 0.0;
		PlayerView view = Shared.View;
		if (com.HasValue && view != null)
		{
			distance = M.Len(com.Value - view.Position);
		}
		Shared.Status = new RecallStatus(phase, r.Ship.Facts.Name, distance);
	}

	private static void PublishFx(Run r, Vector3D com, Vector3 vel, float gearH)
	{
		Tuning current = Tuning.Current;
		bool flag = r.InGravity && !r.OnGrid && gearH >= 0f && gearH < current.WashHeight;
		float washStrength = (flag ? Math.Clamp(1f - gearH / current.WashHeight, 0f, 1f) : 0f);
		Vector3D washPoint = (r.Landing ? (com - M.D(r.Up * Vector3.Dot(M.Sub(com, r.Land), r.Up))) : com);
		Shared.Fx = new ShipFx(com, vel, r.Ship.Radius, flag, washPoint, washStrength, r.Thumps, r.Bursts);
	}

	private static void BlastTrees(Run r, Vector3D center, float radius, bool quiet = false)
	{
		Tuning current = Tuning.Current;
		if (r.Foliage && current.BreakTrees && _server != null)
		{
			int value = BreakFlora(center, radius);
			if (!quiet)
			{
				r.Bursts++;
				Log.Write($"Wash blast: {radius:0} m round the spot, {value} flora sector(s) hit.");
			}
		}
	}

	private static int BreakFlora(Vector3D center, float radius)
	{
		Tuning current = Tuning.Current;
		if (_server == null)
		{
			return 0;
		}
		int num = 0;
		BoundingSphereD area = new BoundingSphereD(in center, radius);
		foreach (Entity item in _server.GetEntitiesOfType<PlanetFloraSectorDamageReceiverComponent>())
		{
			PlanetFloraSectorDamageReceiverComponent planetFloraSectorDamageReceiverComponent = item.TryGet<PlanetFloraSectorDamageReceiverComponent>();
			if (planetFloraSectorDamageReceiverComponent != null)
			{
				planetFloraSectorDamageReceiverComponent.DamageInArea(area, current.TreeDamage, current.TreeImpulse);
				num++;
			}
		}
		return num;
	}

	private static void Guard(Run r, Vector3D com, Vector3 vel)
	{
		if (r.Ticks % 3 != 0)
		{
			return;
		}
		Tuning current = Tuning.Current;
		float radius = r.Ship.Radius;
		float num = M.Len(vel);
		string text = null;
		Vector3 vector = r.Up;
		if (num > 1f)
		{
			Vector3 vector2 = vel * (1f / num);
			float num2 = radius + num * (r.Landing ? current.GuardLookAhead : current.GuardLookAheadSpace) + current.GuardMargin;
			Vector3 vector3 = M.Norm(Vector3.Cross(vector2, (MathF.Abs(Vector3.Dot(vector2, r.Up)) < 0.9f) ? r.Up : M.Right));
			Vector3 vector4 = Vector3.Cross(vector2, vector3);
			float num3 = float.MaxValue;
			Vector3[] array = new Vector3[5]
			{
				Vector3.Zero,
				vector3 * radius * 0.8f,
				-vector3 * radius * 0.8f,
				vector4 * radius * 0.8f,
				-vector4 * radius * 0.8f
			};
			foreach (Vector3 v in array)
			{
				using List<(SweepQueryHit, HitKind)>.Enumerator enumerator = CastAll(com + M.D(v), vector2, num2, r.Ship).GetEnumerator();
				if (!enumerator.MoveNext())
				{
					continue;
				}
				var (sweepQueryHit, hitKind) = enumerator.Current;
				if (hitKind != HitKind.Other)
				{
					float num4 = (float)(sweepQueryHit.Fraction * (double)num2);
					if (num4 < num3)
					{
						num3 = num4;
						text = $"{hitKind} {num4:0} m ahead";
						Vector3 v2 = M.Flatten(M.Sub(com, sweepQueryHit.Position), vector2);
						if (M.Len(v2) > 0.5f)
						{
							vector = M.Norm(v2);
						}
						else
						{
							vector = ((M.Len(v) > 0.1f) ? (-M.Norm(v)) : vector3);
						}
					}
				}
			}
			if (r.Landing && text == null)
			{
				for (float num5 = 0.5f; num5 <= current.GuardLookAhead + 0.01f; num5 += 0.5f)
				{
					float? num6 = Terrain.HeightAbove(com + M.D(vel * num5));
					if (num6.HasValue)
					{
						float valueOrDefault = num6.GetValueOrDefault();
						if (valueOrDefault < radius + current.GuardMargin)
						{
							text = $"height-map terrain {valueOrDefault:0} m under the path {num5:0.0} s ahead";
							break;
						}
					}
				}
			}
		}
		if (r.Landing && text == null)
		{
			using List<(SweepQueryHit, HitKind)>.Enumerator enumerator = CastAll(com, -r.Up, radius + 6f, r.Ship).GetEnumerator();
			if (enumerator.MoveNext())
			{
				(SweepQueryHit, HitKind) current2 = enumerator.Current;
				SweepQueryHit item = current2.Item1;
				HitKind item2 = current2.Item2;
				text = $"{item2} {item.Fraction * (double)(radius + 6f):0.0} m below";
			}
		}
		if (text != null)
		{
			Vector3 vector5 = (r.Landing ? r.Up : vector);
			if (M.Len(r.Dodge) < 0.5f || r.Ticks % 30 == 0)
			{
				Log.Write($"Guard: {text} at {num:0} m/s, {(r.Landing ? "climbing" : "dodging")} (offset {M.Len(r.Dodge):0} m).");
			}
			r.Dodge = M.ClampLen(r.Dodge + vector5 * (current.GuardClimbRate * (1f / 60f) * 3f), 300f);
		}
	}

	private static void Telemetry(Run r, Vector3D com, Vector3 vel, float lag)
	{
		float num = -1f;
		using (List<(SweepQueryHit, HitKind)>.Enumerator enumerator = CastAll(com, -r.Up, 500f, r.Ship).GetEnumerator())
		{
			if (enumerator.MoveNext())
			{
				num = (float)(enumerator.Current.Item1.Fraction * 500.0);
			}
		}
		string value = ((num >= 0f) ? $"{num:0} m over ground" : "no ground below");
		Log.Write($"  {r.Phase} t={(float)r.Ticks / 60f:0.0}s s={r.S:0}/{r.Path.Length:0} m, {M.Len(vel):0} m/s, {value}, lag {lag:0.0} m, dodge {M.Len(r.Dodge):0} m.");
	}

	private static void TeleportShip(ShipInfo ship, Vector3D com, Quaternion q, Vector3 velocity)
	{
		WorldTransform worldTransform = ship.Root.Data.GetWorldTransform();
		Vector3 centerOfMass = ship.Root.Data.Get<RigidBodyMassProperties>().CenterOfMass;
		Vector3D vector3D = com - M.D(M.Rotate(q, centerOfMass));
		Quaternion quaternion = M.Mul(q, M.Inv(worldTransform.Orientation));
		_lastTeleport = DateTime.UtcNow;
		List<Entity> bodies = new List<Entity>(ship.Grids);
		CranePayload cranePayload = _run?.Payload;
		if (cranePayload != null && !cranePayload.Released && ship == _run.Ship)
		{
			bodies.AddRange(cranePayload.Rover.Grids);
		}
		Entity[] array = bodies.ToArray();
		for (int i = 0; i < array.Length; i++)
		{
			array[i].TryGet<CubeGridComponent>()?.VisitAllBlocksWithComponent((WheelCornerModuleComponent w) =>
			{
				Entity wheelEntity = w.WheelEntity;
				if (wheelEntity != null && !bodies.Contains(wheelEntity) && wheelEntity.Data.HasTransform())
				{
					bodies.Add(wheelEntity);
				}
			}, includeSubgrids: false);
		}
		foreach (Entity item in bodies)
		{
			WorldTransform worldTransform2 = item.Data.GetWorldTransform();
			Vector3D position = vector3D + M.D(M.Rotate(quaternion, M.Sub(worldTransform2.Position, worldTransform.Position)));
			Quaternion orientation = Quaternion.Normalize(M.Mul(quaternion, worldTransform2.Orientation));
			item.Data.Teleport(new WorldTransform
			{
				Position = position,
				Orientation = orientation
			});
			if (item.Data.Has<RigidBodyData>())
			{
				item.Data.Set(new RigidBodyData(velocity, Vector3.Zero));
			}
		}
	}

	private static bool FindLandingSpot(PlayerView view, ShipInfo ship, Vector3 up, Vector3 fwdH, out Vector3D spot, out bool foliage, out string why)
	{
		Tuning current = Tuning.Current;
		spot = default;
		foliage = false;
		float num = ship.Radius + current.LandingGap;
		why = $"no flat, open ground within {num * 1.8f:0} m of you";
		float num2 = MathF.Cos(current.MaxSlopeDeg * (float)Math.PI / 180f);
		float[] array = new float[10] { 0f, 0f, 0f, 70f, -70f, 105f, -105f, 140f, -140f, 180f };
		array[0] = current.PreferredAngle;
		array[1] = 0f - current.PreferredAngle;
		float[] array2 = array;
		int num3 = 0;
		for (int i = 0; i < ((!current.BreakTrees) ? 1 : 2); i++)
		{
			float[] array3 = new float[3]
			{
				num,
				num * 1.35f,
				num * 1.8f
			};
			foreach (float num4 in array3)
			{
				float[] array4 = array2;
				foreach (float num5 in array4)
				{
					num3++;
					Vector3 vector = M.Rotate(Quaternion.CreateFromAxisAngle(up, num5 * (float)Math.PI / 180f), fwdH);
					Vector3D vector3D = view.Position + M.D(vector * num4);
					if (!Probe(vector3D, up, ship, out var ground, out var normal, out var foliage2, out var top) || Vector3.Dot(normal, up) < num2)
					{
						continue;
					}
					Vector3 vector2 = M.Norm(Vector3.Cross(vector, up));
					bool flag = true;
					bool flag2 = foliage2;
					float[] array5 = new float[2]
					{
						ship.Radius * 0.5f,
						ship.Radius * 0.95f
					};
					foreach (float num6 in array5)
					{
						Vector3[] array6 = new Vector3[4]
						{
							vector,
							-vector,
							vector2,
							-vector2
						};
						foreach (Vector3 vector3 in array6)
						{
							if (!Probe(vector3D + M.D(vector3 * num6), up, ship, out var ground2, out var _, out var foliage3, out top) || MathF.Abs(Vector3.Dot(M.Sub(ground2, ground), up)) > current.MaxStep + ship.Radius * 0.05f)
							{
								flag = false;
								break;
							}
							flag2 |= foliage3;
						}
					}
					if (flag && (!flag2 || i != 0))
					{
						spot = ground;
						foliage = flag2;
						Log.Write($"Landing spot: {num5:0}° off the view, {num4:0} m out, slope {MathF.Acos(Math.Clamp(Vector3.Dot(normal, up), -1f, 1f)) * 180f / (float)Math.PI:0}°, {(flag2 ? "trees to blow down" : "bare")} ({num3} tried).");
						return true;
					}
				}
			}
		}
		return false;
	}

	private static bool FindHoverSpot(PlayerView view, ShipInfo ship, Run r, Vector3 fwdH, out Vector3D ground, out float hoverH)
	{
		Tuning current = Tuning.Current;
		Vector3 up = r.Up;
		ground = default;
		hoverH = 0f;
		float num = ship.Radius + current.LandingGap;
		float[] array = new float[10] { 0f, 0f, 0f, 70f, -70f, 105f, -105f, 140f, -140f, 180f };
		array[0] = current.PreferredAngle;
		array[1] = 0f - current.PreferredAngle;
		float[] array2 = array;
		float[] array3 = new float[2]
		{
			num,
			num * 1.35f
		};
		foreach (float num2 in array3)
		{
			float[] array4 = array2;
			foreach (float num3 in array4)
			{
				Vector3 vector = M.Rotate(Quaternion.CreateFromAxisAngle(up, num3 * (float)Math.PI / 180f), fwdH);
				Vector3D vector3D = view.Position + M.D(vector * num2);
				Vector3 vector2 = M.Norm(Vector3.Cross(vector, up));
				Vector3D? vector3D2 = null;
				float num4 = float.NegativeInfinity;
				bool flag = true;
				Vector3[] array5 = new Vector3[5]
				{
					Vector3.Zero,
					vector * ship.Radius,
					-vector * ship.Radius,
					vector2 * ship.Radius,
					-vector2 * ship.Radius
				};
				foreach (Vector3 vector3 in array5)
				{
					Vector3D vector3D3 = vector3D + M.D(vector3);
					bool flag2 = false;
					foreach (var (sweepQueryHit, hitKind) in CastAll(vector3D3 + M.D(up * 200f), -up, 400f, ship))
					{
						if (hitKind == HitKind.Grid || hitKind == HitKind.Other)
						{
							flag = false;
							break;
						}
						num4 = MathF.Max(num4, Vector3.Dot(M.Sub(sweepQueryHit.Position, vector3D), up));
						if (hitKind == HitKind.Ground)
						{
							flag2 = true;
							if (vector3 == Vector3.Zero)
							{
								vector3D2 = sweepQueryHit.Position;
							}
							break;
						}
					}
					if (!flag || !flag2)
					{
						flag = false;
						break;
					}
				}
				if (flag && vector3D2.HasValue)
				{
					ground = vector3D2.Value;
					float num5 = num4 - Vector3.Dot(M.Sub(ground, vector3D), up);
					hoverH = num5 + r.GearDepth + current.HoverOnlyClearance;
					Log.Write($"Hover spot: {num3:0}° off the view, {num2:0} m out, tallest thing under it {num5:0.0} m, hover {hoverH:0.0} m.");
					return true;
				}
			}
		}
		return false;
	}

	private static string? SupportGrid(PlayerView view, ShipInfo ship)
	{
		Vector3 vector = M.Norm(view.CharacterUp);
		foreach (var (hit, hitKind) in CastAll(view.Position + M.D(vector * 0.5f), -vector, 4f, ship))
		{
			if (hitKind == HitKind.Other)
			{
				continue;
			}
			if (hitKind == HitKind.Grid)
			{
				Entity entity = HitEntity(hit);
				if (entity != null && Landable(entity))
				{
					CubeGridComponent cubeGridComponent = (entity.GetTopLevelParent() ?? entity).TryGet<CubeGridComponent>() ?? entity.TryGet<CubeBlockComponent>()?.Grid;
					return (cubeGridComponent != null) ? $"'{cubeGridComponent.DisplayName}'" : "a grid";
				}
			}
			return null;
		}
		return null;
	}

	private static bool IsGridUnder(Vector3D p, Vector3 up, ShipInfo ship)
	{
		using (List<(SweepQueryHit, HitKind)>.Enumerator enumerator = CastAll(p + M.D(up * 2f), -up, 4f, ship).GetEnumerator())
		{
			if (enumerator.MoveNext())
			{
				return enumerator.Current.Item2 == HitKind.Grid;
			}
		}
		return false;
	}

	private static bool Landable(Entity e)
	{
		DEntityContext data = (e.TryGet<CubeBlockComponent>()?.Grid?.Entity ?? e.GetTopLevelParent() ?? e).Data;
		if (data.TryGet<RigidBodyMassProperties>(out var data2) && data2.InvMass == 0f)
		{
			return true;
		}
		if (data.TryGet<RigidBodyData>(out var data3))
		{
			return M.Len(data3.LinearVelocity) < 0.5f;
		}
		return true;
	}

	private static Entity? HitEntity(SweepQueryHit hit)
	{
		Scene scene = _server?.Scene;
		if (scene == null)
		{
			return null;
		}
		return Entity.TryGetFromDataEntity((Scene: scene, Entity: hit.Body));
	}

	private static bool Probe(Vector3D p, Vector3 up, ShipInfo ship, out Vector3D ground, out Vector3 normal, out bool foliage, out float top)
	{
		ground = default;
		normal = up;
		foliage = false;
		top = float.NegativeInfinity;
		Vector3D vector3D = p + M.D(up * 200f);
		bool flag = false;
		bool flag2 = false;
		foreach (var (hit, hitKind) in CastAll(vector3D, -up, 400f, ship))
		{
			if (top == float.NegativeInfinity)
			{
				top = Vector3.Dot(M.Sub(hit.Position, p), up);
			}
			if (hitKind != HitKind.Ground)
			{
				if (hitKind == HitKind.Grid)
				{
					Entity entity = HitEntity(hit);
					if (entity != null && Landable(entity))
					{
						goto IL_00a3;
					}
				}
				if (hitKind == HitKind.Foliage)
				{
					foliage = true;
				}
				else
				{
					flag = true;
				}
				continue;
			}
			goto IL_00a3;
			IL_00a3:
			ground = hit.Position;
			normal = M.Norm((Vector3.Dot(hit.Normal, up) < 0f) ? (-hit.Normal) : hit.Normal);
			flag2 = true;
			break;
		}
		if (flag2 && !flag)
		{
			if (foliage)
			{
				return Tuning.Current.BreakTrees;
			}
			return true;
		}
		return false;
	}

	private static float Canopy(Vector3D center, Vector3 up, ShipInfo ship, float r0, float r1)
	{
		float num = 0f;
		Vector3 v = M.Norm(Vector3.Cross(up, (MathF.Abs(up.X) < 0.9f) ? M.Right : M.Up));
		float[] array = new float[3]
		{
			r0,
			(r0 + r1) * 0.5f,
			r1
		};
		foreach (float num2 in array)
		{
			for (int j = 0; j < 12; j++)
			{
				Vector3 vector = M.Rotate(Quaternion.CreateFromAxisAngle(up, (float)j * (float)Math.PI / 6f), v);
				using List<(SweepQueryHit, HitKind)>.Enumerator enumerator = CastAll(center + M.D(vector * num2) + M.D(up * 150f), -up, 300f, ship).GetEnumerator();
				if (enumerator.MoveNext())
				{
					SweepQueryHit item = enumerator.Current.Item1;
					num = MathF.Max(num, Vector3.Dot(M.Sub(item.Position, center), up));
				}
			}
		}
		return num;
	}

	private static void LiftOverObstacles(List<Vector3D> wps, Vector3 up, ShipInfo ship, Run r)
	{
		Tuning current = Tuning.Current;
		float radius = ship.Radius;
		int num = 0;
		for (int i = 0; i < 4; i++)
		{
			FlightPath flightPath = new FlightPath(wps, current.CruiseSpeed, current.CruiseSpeed, current.PathAccel, 5f, current.MaxLateralAccel);
			float[] array = new float[wps.Count];
			double num2 = flightPath.Length - 25.0;
			for (int j = 0; j < flightPath.Count && !(flightPath.Distance(j) > num2); j += 4)
			{
				Vector3D vector3D = flightPath.Point(j);
				Vector3 vector = M.Norm(Vector3.Cross(flightPath.At(flightPath.Distance(j)).Dir, up));
				float num3 = 0f;
				Vector3[] array2 = new Vector3[3]
				{
					Vector3.Zero,
					vector * radius,
					-vector * radius
				};
				foreach (Vector3 v in array2)
				{
					Vector3D vector3D2 = vector3D + M.D(v);
					float? num4 = null;
					using (List<(SweepQueryHit, HitKind)>.Enumerator enumerator = CastAll(vector3D2 + M.D(up * 400f), -up, 800f, ship).GetEnumerator())
					{
						if (enumerator.MoveNext())
						{
							SweepQueryHit item = enumerator.Current.Item1;
							num4 = Vector3.Dot(M.Sub(vector3D2, item.Position), up);
						}
					}
					float? num5 = Terrain.HeightAbove(vector3D2);
					if (num5.HasValue)
					{
						float num6 = (num4.HasValue ? num5.Value : (num5.Value - current.TreeAllowance));
						num4 = (num4.HasValue ? MathF.Min(num4.Value, num6) : num6);
					}
					if (num4.HasValue)
					{
						num3 = MathF.Max(num3, radius + current.PathClearance - num4.Value);
					}
				}
				if (num3 <= 0f)
				{
					continue;
				}
				int num7 = 0;
				double num8 = double.MaxValue;
				for (int l = 0; l < wps.Count - 1; l++)
				{
					double num9 = M.Len(wps[l] - vector3D);
					if (num9 < num8)
					{
						num8 = num9;
						num7 = l;
					}
				}
				array[num7] = MathF.Max(array[num7], num3);
			}
			bool flag = false;
			for (int m = 0; m < wps.Count - 1; m++)
			{
				if (array[m] > 0f)
				{
					wps[m] += M.D(up * (array[m] * 1.15f + 2f));
					flag = true;
					num++;
				}
			}
			if (!flag)
			{
				break;
			}
		}
		if (num > 0)
		{
			Log.Write($"Path lifted over terrain/trees ({num} waypoint raises).");
		}
	}

	private static void LevelToGround(Run r, Vector3D com)
	{
		Tuning current = Tuning.Current;
		Vector3 vector = -r.Up;
		List<Vector3D> list = new List<Vector3D>();
		Vector3 zero = Vector3.Zero;
		foreach (GearProbe gear in r.Ship.Gears)
		{
			(Vector3D Origin, Vector3 Dir) tuple = ShipScan.GearRay(gear.Gear, com);
			var (vector3D, _) = tuple;
			if (Vector3.Dot(tuple.Dir, vector) < 0.5f)
			{
				continue;
			}
			foreach (var (sweepQueryHit, hitKind) in CastAll(vector3D, vector, 40f, r.Ship))
			{
				if (hitKind != HitKind.Foliage && hitKind != HitKind.Other)
				{
					list.Add(sweepQueryHit.Position);
					zero += ((Vector3.Dot(sweepQueryHit.Normal, r.Up) < 0f) ? (-sweepQueryHit.Normal) : sweepQueryHit.Normal);
					break;
				}
			}
		}
		if (list.Count != 0)
		{
			Vector3 vector2 = M.Norm(zero);
			if (list.Count >= 3 && FitPlane(list, r.Up, out var normal))
			{
				vector2 = normal;
			}
			float num = current.MaxGroundTilt * (float)Math.PI / 180f;
			if (MathF.Acos(Math.Clamp(Vector3.Dot(vector2, r.Up), -1f, 1f)) > num)
			{
				vector2 = M.Norm(M.Rotate(Quaternion.CreateFromAxisAngle(M.Norm(Vector3.Cross(r.Up, vector2)), num), r.Up));
			}
			r.AttitudeUp = ((M.Len(r.AttitudeUp) > 0.5f) ? M.Norm(M.Lerp(r.AttitudeUp, vector2, 0.25f)) : vector2);
		}
	}

	private static bool FitPlane(List<Vector3D> pts, Vector3 up, out Vector3 normal)
	{
		normal = up;
		Vector3 vector = M.Norm(Vector3.Cross(up, (MathF.Abs(up.X) < 0.9f) ? M.Right : M.Up));
		Vector3 vector2 = Vector3.Cross(up, vector);
		Vector3D b = pts[0];
		double num = 0.0;
		double num2 = 0.0;
		double num3 = 0.0;
		double num4 = 0.0;
		double num5 = 0.0;
		double num6 = 0.0;
		double num7 = 0.0;
		double num8 = 0.0;
		int count = pts.Count;
		foreach (Vector3D pt in pts)
		{
			Vector3 vector3 = M.Sub(pt, b);
			double num9 = Vector3.Dot(vector3, vector);
			double num10 = Vector3.Dot(vector3, vector2);
			double num11 = Vector3.Dot(vector3, up);
			num += num9 * num9;
			num2 += num9 * num10;
			num3 += num10 * num10;
			num4 += num9;
			num5 += num10;
			num6 += num11;
			num7 += num9 * num11;
			num8 += num10 * num11;
		}
		double num12 = num * (num3 * (double)count - num5 * num5) - num2 * (num2 * (double)count - num5 * num4) + num4 * (num2 * num5 - num3 * num4);
		if (Math.Abs(num12) < 1E-06)
		{
			return false;
		}
		double num13 = num7 * (num3 * (double)count - num5 * num5) - num2 * (num8 * (double)count - num5 * num6) + num4 * (num8 * num5 - num3 * num6);
		double num14 = num * (num8 * (double)count - num6 * num5) - num7 * (num2 * (double)count - num5 * num4) + num4 * (num2 * num6 - num8 * num4);
		double num15 = num13 / num12;
		double num16 = num14 / num12;
		normal = M.Norm(up - vector * (float)num15 - vector2 * (float)num16);
		return true;
	}

	private static (int Touching, int Total, float Highest) GearContactState(ShipInfo ship, Vector3D com, Vector3 down, float contact)
	{
		int num = 0;
		int num2 = 0;
		float num3 = 0f;
		foreach (GearProbe gear in ship.Gears)
		{
			var (vector3D, vector) = ShipScan.GearRay(gear.Gear, com);
			if (Vector3.Dot(vector, down) < 0.5f)
			{
				continue;
			}
			num2++;
			float num4 = 60f;
			foreach (var item in CastAll(vector3D, vector, 60f, ship))
			{
				var (sweepQueryHit, _) = item;
				if (item.Kind != HitKind.Foliage)
				{
					num4 = (float)(sweepQueryHit.Fraction * 60.0);
					break;
				}
			}
			num3 = MathF.Max(num3, num4);
			if (gear.Gear.ReadyToLockEntity != null || num4 < contact)
			{
				num++;
			}
		}
		return (Touching: num, Total: num2, Highest: num3);
	}

	private static float TiltDeg(Run r)
	{
		if (!(M.Len(r.AttitudeUp) > 0.5f))
		{
			return 0f;
		}
		return MathF.Acos(Math.Clamp(Vector3.Dot(r.AttitudeUp, r.Up), -1f, 1f)) * 180f / (float)Math.PI;
	}

	private static float GearHeight(ShipInfo ship, Vector3D com, Vector3 down)
	{
		float num = -1f;
		foreach (GearProbe gear in ship.Gears)
		{
			(Vector3D Origin, Vector3 Dir) tuple = ShipScan.GearRay(gear.Gear, com);
			var (vector3D, _) = tuple;
			if (Vector3.Dot(tuple.Dir, down) < 0.7f)
			{
				continue;
			}
			foreach (var item in CastAll(vector3D, down, 60f, ship))
			{
				var (sweepQueryHit, _) = item;
				if (item.Kind != HitKind.Foliage)
				{
					float num2 = (float)(sweepQueryHit.Fraction * 60.0);
					if (num < 0f || num2 < num)
					{
						num = num2;
					}
					break;
				}
			}
		}
		return num;
	}

	private static List<(SweepQueryHit Hit, HitKind Kind)> CastAll(Vector3D from, Vector3 dir, float length, ShipInfo ship)
	{
		List<(SweepQueryHit, HitKind)> list = new List<(SweepQueryHit, HitKind)>();
		if (_physics == null)
		{
			return list;
		}
		Buffer<DEntity> ignoredEntities = default;
		Entity[] grids = ship.Grids;
		foreach (Entity entity in grids)
		{
			ignoredEntities.Add(entity.DEntity);
		}
		CranePayload cranePayload = _run?.Payload;
		if (cranePayload != null && !cranePayload.Released && ship == _run.Ship)
		{
			foreach (DEntity item in cranePayload.Ignore)
			{
				ignoredEntities.Add(item);
			}
		}
		using RayCastArgs args = new RayCastArgs
		{
			Position = from,
			Direction = dir * length,
			IgnoredEntities = ignoredEntities
		};
		using Buffer<SweepQueryHit> buffer = default;
		_physics.CastRay(buffer, in args, CollisionPreset.Default);
		for (int j = 0; j < buffer.Count; j++)
		{
			list.Add((buffer[j], Classify(buffer[j])));
		}
		list.Sort(((SweepQueryHit, HitKind) a, (SweepQueryHit, HitKind) b) => a.Item1.Fraction.CompareTo(b.Item1.Fraction));
		return list;
	}

	private static HitKind Classify(SweepQueryHit hit)
	{
		Scene scene = _server?.Scene;
		Entity entity = ((scene != null) ? Entity.TryGetFromDataEntity((Scene: scene, Entity: hit.Body)) : null);
		if (entity == null)
		{
			return HitKind.Ground;
		}
		Entity entity2 = entity.GetTopLevelParent() ?? entity;
		if (entity.TryGet<CubeGridComponent>() != null || entity.TryGet<CubeBlockComponent>() != null || entity2.TryGet<CubeGridComponent>() != null)
		{
			return HitKind.Grid;
		}
		if (entity.TryGet<VoxelPlanetComponent>() != null || entity2.TryGet<VoxelPlanetComponent>() != null || entity.TryGet<VoxelPhysicsComponent>() != null || entity2.TryGet<VoxelPhysicsComponent>() != null)
		{
			return HitKind.Ground;
		}
		if (entity.TryGet<PlanetFloraSectorDamageReceiverComponent>() != null || entity.TryGet<PlanetEntityComponent>() != null || entity2.TryGet<PlanetEntityComponent>() != null)
		{
			return HitKind.Foliage;
		}
		if (entity.TryGet<CharacterComponent>() != null)
		{
			return HitKind.Other;
		}
		if (entity.Components.Any((Component c) => c.GetType().Name.Contains("Voxel", StringComparison.Ordinal)))
		{
			return HitKind.Ground;
		}
		if (_unknownHitsLogged++ < 6)
		{
			Log.Write("Unclassified hit (treated as solid): " + string.Join(", ", entity.Components.Select((Component c) => c.GetType().Name).Take(8)));
		}
		return HitKind.Other;
	}

	private static Vector3D Project(Vector3D p, Vector3D onPlane, Vector3 up)
	{
		return p - M.D(up * Vector3.Dot(M.Sub(p, onPlane), up));
	}

	private static void StartRover(ShipInfo ship, PlayerView view)
	{
		Tuning current = Tuning.Current;
		Vector3 vector = NaturalGravity.At(_server, view.Position, view.Gravity);
		Vector3 vector2 = ((M.Len(vector) > 0.01f) ? M.Norm(-vector) : M.Norm(view.CharacterUp));
		Run run = new Run
		{
			Ship = ship,
			Rover = true,
			InGravity = true,
			Landing = true,
			G = M.Len(vector),
			Up = vector2,
			Target = view.Position,
			PlayerVelocity = view.Velocity
		};
		Terrain.Bind(_server, view.Position);
		WorldTransform worldTransform = ship.Root.Data.GetWorldTransform();
		Vector3D a = WorldTransform.Transform(M.D(ship.Root.Data.Get<RigidBodyMassProperties>().CenterOfMass), in worldTransform);
		Vector3 vector3 = M.Rotate(M.Mul(worldTransform.Orientation, ship.SeatLocal), M.Up);
		float x = 0f;
		foreach (WheelCornerModuleComponent wheel in ship.Wheels)
		{
			Entity wheelEntity = wheel.WheelEntity;
			if (wheelEntity != null)
			{
				x = MathF.Max(x, Vector3.Dot(M.Sub(a, wheelEntity.Data.GetWorldTransform().Position), vector3) + wheel.WheelRadius);
			}
		}
		run.RideHeight = MathF.Max(x, 0.5f);
		Vector3 vector4 = M.Norm(M.Flatten(view.CameraForward, vector2));
		if (M.Len(vector4) < 0.1f)
		{
			vector4 = M.Norm(M.Flatten(view.CameraUp, vector2));
		}
		Vector3D? vector3D = null;
		Vector3 vector5 = vector2;
		float num = MathF.Cos(0.43633232f);
		float[] array = new float[3]
		{
			current.RoverSpawnDistance,
			current.RoverSpawnDistance * 0.8f,
			current.RoverSpawnDistance * 0.6f
		};
		foreach (float num2 in array)
		{
			float[] array2 = new float[5] { 180f, 150f, -150f, 120f, -120f };
			foreach (float num3 in array2)
			{
				Vector3 vector6 = M.Rotate(Quaternion.CreateFromAxisAngle(vector2, num3 * (float)Math.PI / 180f), vector4);
				if (Probe(view.Position + M.D(vector6 * num2), vector2, ship, out var ground, out var normal, out var foliage, out var _) && (!foliage || current.BreakTrees) && !(Vector3.Dot(normal, vector2) < num))
				{
					vector3D = ground;
					vector5 = normal;
					break;
				}
			}
		}
		if (!vector3D.HasValue)
		{
			Vector3D vector3D2 = view.Position - M.D(vector4 * current.RoverSpawnDistance);
			float? num4 = Terrain.HeightAbove(vector3D2);
			if (num4.HasValue)
			{
				float valueOrDefault = num4.GetValueOrDefault();
				vector3D = vector3D2 - M.D(vector2 * valueOrDefault);
			}
		}
		if (!vector3D.HasValue)
		{
			Shared.Toast(ship.Facts.Name + ": no open ground nearby for it to drive from");
			Log.Write("Rover recall of '" + ship.Facts.Name + "' refused: no spawn ground.");
			return;
		}
		Vector3 vector7 = M.Norm(M.Flatten(M.Sub(view.Position, vector3D.Value), vector5));
		Quaternion roverPlace = M.Align(M.Rotate(ship.SeatLocal, M.Forward), M.Rotate(ship.SeatLocal, M.Up), vector7, vector5);
		run.Land = vector3D.Value + M.D(vector5 * (run.RideHeight + 0.4f));
		run.Heading = vector7;
		foreach (GearProbe gear in ship.Gears)
		{
			if (gear.Gear.IsLocked)
			{
				gear.Gear.RequestUnlock();
			}
		}
		_run = run;
		run.Phase = Phase.RoverPlace;
		_roverPlace = roverPlace;
		ActiveRoot = ship.Root;
		Publish(RecallPhase.Inbound, run);
		Log.Write($"Recall '{ship.Facts.Name}': rover, {ship.Wheels.Count} wheels, mass {ship.Facts.Mass:0} kg, ride height {run.RideHeight:0.0} m, appears {M.Len(vector3D.Value - view.Position):0} m out (slope {MathF.Acos(Math.Clamp(Vector3.Dot(vector5, vector2), -1f, 1f)) * 180f / (float)Math.PI:0}°).");
		Shared.Toast(ship.Facts.Name + " is on its way");
	}

	private static void StepRover(Run r, WorldTransform wt, Vector3D com, Vector3 vel)
	{
		Tuning current = Tuning.Current;
		ShipInfo ship = r.Ship;
		PlayerView view = Shared.View;
		if (view != null)
		{
			r.Target = view.Position;
		}
		switch (r.Phase)
		{
		case Phase.RoverPlace:
		{
			if (r.PhaseTicks < 10)
			{
				break;
			}
			TeleportShip(ship, r.Land, _roverPlace, Vector3.Zero);
			ship.Grid.Entity.TryGet<GridPhysicsComponent>()?.SetAlwaysActive(state: true);
			int num12 = 0;
			foreach (WheelCornerModuleComponent wheel in ship.Wheels)
			{
				if (wheel != null && ((IParkingBrake)wheel).IsParked)
				{
					((IParkingBrake)wheel).RequestToggle();
					num12++;
				}
			}
			Enter(r, Phase.RoverDrive);
			Log.Write($"'{ship.Facts.Name}' placed; {num12} wheel brake(s) released.");
			break;
		}
		case Phase.RoverDrive:
		{
			Quaternion q = M.Mul(wt.Orientation, ship.SeatLocal);
			Vector3 vector2 = M.Rotate(q, M.Forward);
			if (Vector3.Dot(M.Rotate(q, M.Up), r.Up) < 0.3f && r.PhaseTicks > 60)
			{
				Abort("it rolled over");
				break;
			}
			Vector3 vector3 = M.Flatten(M.Sub(r.Target, com), r.Up);
			float num4 = M.Len(vector3);
			float num5 = ship.Radius + current.RoverStopGap;
			float num6 = Vector3.Dot(vel, vector2);
			if (num4 <= num5 && MathF.Abs(num6) < 1.5f)
			{
				Enter(r, Phase.RoverPark);
				break;
			}
			Vector3 vector4 = M.Norm(M.Flatten(vector2, r.Up));
			Vector3 b = ((num4 > 0.1f) ? (vector3 * (1f / num4)) : vector4);
			float num7 = SignedAngle(vector4, b, r.Up);
			if (current.BreakTrees && r.PhaseTicks % 10 == 0 && num6 > 0.5f)
			{
				BreakFlora(com + M.D(vector4 * (ship.Radius * 0.6f + num6 * 0.6f)), ship.Radius * 0.9f + 1.5f);
			}
			float num8 = (r.SteerHold = ((r.PhaseTicks % 6 == 0) ? Avoid(r, com, vector4, MathF.Max(num6, 0f)) : r.SteerHold));
			float num9 = Math.Clamp(num7 * current.RoverSteerGain + num8, -1f, 1f);
			float num10 = MathF.Min(current.RoverSpeed, MathF.Sqrt(2f * current.RoverBrake * MathF.Max(num4 - num5, 0f)));
			if (MathF.Abs(num7) > 1f)
			{
				num10 = MathF.Min(num10, 4f);
			}
			float num11 = Math.Clamp((num10 - num6) * 0.4f, -1f, 1f);
			if (r.ReverseTicks > 0)
			{
				r.ReverseTicks--;
				num11 = -0.8f;
				num9 = -MathF.Sign((num9 == 0f) ? 1f : num9);
			}
			else if (num11 > 0.3f && MathF.Abs(num6) < 0.4f && r.PhaseTicks > 120)
			{
				if (++r.StuckTicks > 150)
				{
					r.StuckTicks = 0;
					r.ReverseTicks = 90;
					Log.Write($"'{ship.Facts.Name}' stuck {num4:0} m out; backing up (try {++r.Stucks}).");
				}
			}
			else
			{
				r.StuckTicks = 0;
			}
			if ((float)r.Ticks > current.RoverTimeoutSeconds * 60f || r.Stucks > 4)
			{
				Finish(r, $"{ship.Facts.Name} couldn't reach you - it's {num4:0} m away");
				break;
			}
			Controls(r, num11, num9);
			Publish(RecallPhase.Inbound, r, com);
			if (r.Ticks % 30 == 0)
			{
				Log.Write($"  Rover t={(float)r.Ticks / 60f:0.0}s {num4:0} m to go, {num6:0.0} m/s, steer {num9:+0.00;-0.00}, throttle {num11:+0.00;-0.00}{((MathF.Abs(num8) > 0.01f) ? $", avoiding {num8:+0.0;-0.0}" : "")}.");
			}
			break;
		}
		case Phase.RoverPark:
		{
			Vector3 vector = M.Rotate(M.Mul(wt.Orientation, ship.SeatLocal), M.Forward);
			float num = Vector3.Dot(vel, vector);
			Controls(r, (MathF.Abs(num) > 0.15f) ? (0f - Math.Clamp(num * 0.6f, -1f, 1f)) : 0f, 0f);
			int num2 = 0;
			int num3 = 0;
			foreach (WheelCornerModuleComponent wheel2 in ship.Wheels)
			{
				if (wheel2 != null)
				{
					num3++;
					if (((IParkingBrake)wheel2).IsParked)
					{
						num2++;
					}
					else if (MathF.Abs(num) < 0.3f && r.PhaseTicks % 15 == 0)
					{
						((IParkingBrake)wheel2).RequestToggle();
					}
				}
			}
			bool flag = num3 > 0 && num2 == num3;
			if (flag || r.PhaseTicks > 180)
			{
				Controls(r, 0f, 0f);
				Shared.Beeps.Enqueue(com);
				Log.Write($"'{ship.Facts.Name}' handbrake: {num2}/{num3} wheels parked.");
				Finish(r, flag ? (ship.Facts.Name + " has arrived") : (ship.Facts.Name + " has arrived (handbrake didn't fully engage)"));
			}
			break;
		}
		}
	}

	private static void Controls(Run r, float throttle, float steer)
	{
		float num = MathF.Sqrt(throttle * throttle + steer * steer);
		if (num > 0.98f)
		{
			throttle *= 0.98f / num;
			steer *= 0.98f / num;
		}
		if (!float.IsFinite(throttle) || !float.IsFinite(steer))
		{
			throttle = (steer = 0f);
		}
		MovementInputs inputs = new MovementInputs
		{
			Forward = MathF.Max(throttle, 0f),
			Backward = MathF.Max(0f - throttle, 0f),
			Left = MathF.Max(steer, 0f),
			Right = MathF.Max(0f - steer, 0f)
		};
		Quaternion? rotation = Quaternion.Normalize(r.Ship.SeatLocal);
		r.Ship.Root.Data.UpdateControlData(in inputs, in rotation, isAngular: false);
	}

	private static void ReleaseControls(Run r)
	{
		try
		{
			r.Ship.Root.Data.UpdateControlData(default(MovementInputs), (Quaternion?)null, isAngular: false);
		}
		catch
		{
		}
	}

	private static float Avoid(Run r, Vector3D com, Vector3 fwd, float speed)
	{
		float num = r.Ship.Radius + 6f + speed * 1.5f;
		Vector3D vector3D = com - M.D(r.Up * (r.RideHeight * 0.4f));
		float num2 = MathF.Cos((float)Math.PI * 7f / 36f);
		float num3 = num;
		float num4 = num;
		float num5 = num;
		(float, int)[] array = new (float, int)[5]
		{
			(0f, 0),
			(25f, 1),
			(-25f, 2),
			(50f, 1),
			(-50f, 2)
		};
		for (int i = 0; i < array.Length; i++)
		{
			(float, int) tuple = array[i];
			float item = tuple.Item1;
			int item2 = tuple.Item2;
			Vector3 dir = M.Rotate(Quaternion.CreateFromAxisAngle(r.Up, item * (float)Math.PI / 180f), fwd);
			foreach (var (sweepQueryHit, hitKind) in CastAll(vector3D, dir, num, r.Ship))
			{
				switch (hitKind)
				{
				case HitKind.Other:
					goto end_IL_01c8;
				case HitKind.Foliage:
					goto IL_0133;
				}
				goto IL_0142;
				IL_0142:
				Vector3 v = ((Vector3.Dot(sweepQueryHit.Normal, r.Up) < 0f) ? (-sweepQueryHit.Normal) : sweepQueryHit.Normal);
				if (hitKind != HitKind.Ground || !(Vector3.Dot(M.Norm(v), r.Up) > num2))
				{
					float y = (float)(sweepQueryHit.Fraction * (double)num);
					switch (item2)
					{
					case 0:
						num5 = MathF.Min(num5, y);
						break;
					case 1:
						num3 = MathF.Min(num3, y);
						break;
					default:
						num4 = MathF.Min(num4, y);
						break;
					}
				}
				break;
				IL_0133:
				if (Tuning.Current.BreakTrees)
				{
					continue;
				}
				goto IL_0142;
				continue;
				end_IL_01c8:
				break;
			}
		}
		if (num5 >= num && num3 >= num && num4 >= num)
		{
			return 0f;
		}
		float num6 = 1f - MathF.Min(num5, MathF.Min(num3, num4)) / num;
		return ((num3 >= num4) ? 1f : (-1f)) * MathF.Min(1f, 0.4f + num6);
	}

	private static float SignedAngle(Vector3 a, Vector3 b, Vector3 axis)
	{
		float y = Vector3.Dot(Vector3.Cross(a, b), axis);
		float x = Vector3.Dot(a, b);
		return MathF.Atan2(y, x);
	}

	private static bool TryStartCrane(ShipInfo rover, PlayerView view)
	{
		Tuning current = Tuning.Current;
		if (!current.SkyCrane || _server == null)
		{
			return false;
		}
		if (!(CraneBlueprint.Take() is EntityBundle source))
		{
			Log.Write("Sky crane: blueprint not loaded (yet); the rover drives in instead.");
			return false;
		}
		Vector3 vector = NaturalGravity.At(_server, view.Position, view.Gravity);
		if (M.Len(vector) < current.GravityThreshold)
		{
			return false;
		}
		Vector3 vector2 = M.Norm(-vector);
		Vector3 vector3 = M.Norm(M.Flatten(view.CameraForward, vector2));
		if (M.Len(vector3) < 0.1f)
		{
			vector3 = M.Norm(M.Flatten(view.CameraUp, vector2));
		}
		Vector3D vector3D = view.Position + M.D(vector2 * 1500f - vector3 * 900f);
		List<Entity> list;
		try
		{
			list = DropShip.SpawnAt(_server, source, vector3D + M.D(vector2 * 60f), Quaternion.CreateFromForwardUp(vector3, vector2), NpcIdentity());
			foreach (Entity item in list)
			{
				ShipScan.Exclude.Add(item);
			}
		}
		catch (Exception ex)
		{
			Log.Write("Sky crane: spawn failed (" + ex.Message + "); the rover drives in instead.");
			return false;
		}
		if (!list.Any((Entity e) => e.TryGet<CubeGridComponent>() != null))
		{
			Log.Write("Sky crane: the blueprint spawned no grid; the rover drives in instead.");
			CloseAll(list);
			return false;
		}
		foreach (GearProbe gear in rover.Gears)
		{
			if (gear.Gear.IsLocked)
			{
				gear.Gear.RequestUnlock();
			}
		}
		WorldTransform worldTransform = rover.Root.Data.GetWorldTransform();
		Quaternion q = M.Align(M.Rotate(rover.SeatLocal, M.Forward), M.Rotate(rover.SeatLocal, M.Up), vector3, vector2);
		float num = RideHeight(rover, worldTransform, M.Rotate(M.Mul(worldTransform.Orientation, rover.SeatLocal), M.Up));
		TeleportShip(rover, vector3D, q, Vector3.Zero);
		rover.Grid.Entity.TryGet<GridPhysicsComponent>()?.SetAlwaysActive(state: true);
		_crane = new CraneAssembly
		{
			Rover = rover,
			View = view,
			Spawned = list,
			Up = vector2,
			Fwd = vector3,
			RideHeight = num
		};
		Shared.Status = new RecallStatus(RecallPhase.Inbound, rover.Facts.Name, 0.0);
		Shared.Toast(rover.Facts.Name + " is on its way by sky crane");
		Log.Write($"Sky crane: spawned ({list.Count} entities) for '{rover.Facts.Name}' ({rover.Facts.Mass:0} kg, ride height {num:0.0} m); assembling out of sight.");
		return true;
	}

	private static void StepCraneAssembly()
	{
		CraneAssembly crane = _crane;
		crane.Ticks++;
		HoldStill(crane.Spawned);
		HoldStill(crane.Rover.Grids);
		try
		{
			if (crane.Ticks == 20)
			{
				Entity[] array = crane.Spawned.Where((Entity e) =>
				{
					CubeGridComponent cubeGridComponent = e.TryGet<CubeGridComponent>();
					return cubeGridComponent != null && !cubeGridComponent.GridClosing;
				}).ToArray();
				Entity root = array[0];
				int num = -1;
				Entity[] array2 = array;
				foreach (Entity entity in array2)
				{
					int n = 0;
					entity.TryGet<CubeGridComponent>().VisitAllBlocksWithComponent((CubeBlockComponent _) =>
					{
						n++;
					}, includeSubgrids: false);
					if (n > num)
					{
						num = n;
						root = entity;
					}
				}
				ShipInfo shipInfo = ShipScan.MeasureGroup(root, array, crane.View);
				int num3 = shipInfo.MostGearDir();
				if (num3 < 0)
				{
					CraneFallback(crane, "the crane blueprint has no landing gear");
					return;
				}
				Vector3 vector = M.AxisVector(num3);
				Vector3 localFwd;
				if (shipInfo.SeatForwardDir >= 0 && shipInfo.SeatForwardDir / 2 != num3 / 2)
				{
					localFwd = M.AxisVector(shipInfo.SeatForwardDir);
				}
				else
				{
					localFwd = ((num3 / 2 != 2) ? M.Forward : M.Up);
				}
				crane.CraneQ = M.Align(localFwd, -vector, crane.Fwd, crane.Up);
				crane.Crane = shipInfo;
				shipInfo.Verdict = new Verdict(Ok: true, "Sky crane", num3, 0f);
				Vector3D vector3D = Com(crane.Rover.Root);
				TeleportShip(shipInfo, vector3D + M.D(crane.Up * (crane.Rover.Radius + shipInfo.Radius + 2f)), crane.CraneQ, Vector3.Zero);
				Log.Write($"Sky crane: {shipInfo.Gears.Count} gear (down axis {num3}), radius {shipInfo.Radius:0.0} m, mass {shipInfo.Facts.Mass:0} kg.");
			}
			else if (crane.Ticks == 26 && crane.Crane != null)
			{
				ShipInfo crane2 = crane.Crane;
				HashSet<Entity> hashSet = RoverBodies(crane.Rover);
				Vector3D vector3D2 = Com(crane2.Root);
				float num4 = float.MaxValue;
				int num5 = 0;
				int num6 = 0;
				foreach (GearProbe gear in crane2.Gears)
				{
					(Vector3D Origin, Vector3 Dir) tuple = ShipScan.GearRay(gear.Gear, vector3D2);
					var (vector3D3, _) = tuple;
					if (Vector3.Dot(tuple.Dir, -crane.Up) < 0.7f)
					{
						continue;
					}
					num6++;
					foreach (var item2 in CastAll(vector3D3, -crane.Up, 300f, crane2))
					{
						SweepQueryHit item = item2.Hit;
						Entity entity2 = HitEntity(item);
						if (entity2 != null && (hashSet.Contains(entity2.GetTopLevelParent() ?? entity2) || hashSet.Contains(entity2)))
						{
							num4 = MathF.Min(num4, (float)(item.Fraction * 300.0));
							num5++;
							break;
						}
					}
				}
				if (num5 == 0)
				{
					num4 = Vector3.Dot(M.Sub(Com(crane2.Root), Com(crane.Rover.Root)), crane.Up) - crane.Rover.Radius * 0.6f - crane2.GearDepthByDir[crane2.Verdict.DownDir];
					Log.Write("Sky crane: no gear is over the rover's roof; it will carry it without contact.");
				}
				TeleportShip(crane2, vector3D2 - M.D(crane.Up * MathF.Max(num4 - 0.05f, 0f)), crane.CraneQ, Vector3.Zero);
				Log.Write($"Sky crane: lowered {num4:0.00} m onto the rover ({num5}/{num6} gear over its roof).");
			}
			else if (crane.Ticks == 34 && crane.Crane != null)
			{
				int num7 = 0;
				foreach (GearProbe gear2 in crane.Crane.Gears)
				{
					if (gear2.Gear.ReadyToLockEntity != null)
					{
						gear2.Gear.RequestLock();
						num7++;
					}
				}
				Log.Write($"Sky crane: locking {num7}/{crane.Crane.Gears.Count} gear onto the rover.");
			}
			else
			{
				if (crane.Ticks < 42 || crane.Crane == null)
				{
					return;
				}
				ShipInfo crane3 = crane.Crane;
				WorldTransform worldTransform = crane3.Root.Data.GetWorldTransform();
				WorldTransform worldTransform2 = crane.Rover.Root.Data.GetWorldTransform();
				Vector3D vector3D4 = Com(crane3.Root);
				Vector3D vector3D5 = Com(crane.Rover.Root);
				CranePayload cranePayload = new CranePayload
				{
					Rover = crane.Rover,
					Crane = crane.Spawned,
					OffsetPos = M.Rotate(M.Inv(worldTransform.Orientation), M.Sub(worldTransform2.Position, worldTransform.Position)),
					OffsetRot = Quaternion.Normalize(M.Mul(M.Inv(worldTransform.Orientation), worldTransform2.Orientation)),
					RideHeight = crane.RideHeight,
					GearDepth = Vector3.Dot(M.Sub(vector3D4, vector3D5), crane.Up) + crane.RideHeight
				};
				foreach (Entity item3 in RoverBodies(crane.Rover))
				{
					cranePayload.Ignore.Add(item3.DEntity);
				}
				int value = crane3.Gears.Count((GearProbe g) => g.Gear.IsLocked);
				crane3.Radius = MathF.Max(crane3.Radius, crane.Rover.Radius + (float)M.Len(vector3D4 - vector3D5));
				crane3.Facts.Name = crane.Rover.Facts.Name;
				_crane = null;
				Log.Write($"Sky crane: fitted ({value} gear locked), rover hangs {cranePayload.GearDepth:0.0} m below the crane's centre to its wheels.");
				if (!Launch(crane3, crane.View, cranePayload))
				{
					CloseAll(crane.Spawned);
					crane.Rover.Grid.Entity.TryGet<GridPhysicsComponent>()?.SetAlwaysActive(state: false);
				}
			}
		}
		catch (Exception value2)
		{
			Log.Write($"Sky crane assembly failed: {value2}");
			CraneFallback(crane, "assembly failed");
		}
	}

	private static void CraneFallback(CraneAssembly a, string why)
	{
		Log.Write("Sky crane: " + why + "; the rover drives in instead.");
		CloseAll(a.Spawned);
		_crane = null;
		a.Rover.Grid.Entity.TryGet<GridPhysicsComponent>()?.SetAlwaysActive(state: false);
		StartRover(a.Rover, Shared.View ?? a.View);
	}

	private static void CarryPayload(Run r)
	{
		CranePayload payload = r.Payload;
		DEntityContext data = r.Ship.Root.Data;
		if (!data.TryGet<RigidBodyData>(out var data2))
		{
			return;
		}
		WorldTransform worldTransform = data.GetWorldTransform();
		Vector3D b = Com(r.Ship.Root);
		Vector3D vector3D = worldTransform.Position + M.D(M.Rotate(worldTransform.Orientation, payload.OffsetPos));
		Quaternion quaternion = M.Mul(worldTransform.Orientation, payload.OffsetRot);
		DEntityContext data3 = payload.Rover.Root.Data;
		WorldTransform worldTransform2 = data3.GetWorldTransform();
		Vector3D vector3D2 = Com(payload.Rover.Root);
		Vector3 centerOfMass = data3.Get<RigidBodyMassProperties>().CenterOfMass;
		Vector3D a = vector3D + M.D(M.Rotate(quaternion, centerOfMass));
		Vector3 vector = data2.LinearVelocity + Vector3.Cross(data2.AngularVelocity, M.Sub(vector3D2, b)) + M.ClampLen(M.Sub(a, vector3D2) * 8f, 10f);
		Vector3 vector2 = data2.AngularVelocity + M.ClampLen(M.ToRotationVector(M.Mul(quaternion, M.Inv(worldTransform2.Orientation))) * 8f, 3f);
		if (!M.Finite(vector) || !M.Finite(vector2))
		{
			return;
		}
		Entity[] grids = payload.Rover.Grids;
		foreach (Entity entity in grids)
		{
			DEntityContext data4 = entity.Data;
			if (data4.Has<RigidBodyData>())
			{
				data4 = entity.Data;
				ref RigidBodyData writePtr = ref data4.GetWritePtr<RigidBodyData>();
				writePtr.LinearVelocity = vector;
				writePtr.AngularVelocity = vector2;
			}
		}
	}

	private static float CraneDescend(Run r, WorldTransform wt, Vector3D com, Vector3 vel)
	{
		Tuning current = Tuning.Current;
		CranePayload payload = r.Payload;
		Vector3D vector3D = Com(payload.Rover.Root);
		float num = -1f;
		foreach (var item in CastAll(vector3D, -r.Up, 120f, r.Ship))
		{
			var (sweepQueryHit, _) = item;
			if (item.Kind != HitKind.Foliage)
			{
				num = (float)(sweepQueryHit.Fraction * 120.0) - payload.RideHeight;
				break;
			}
		}
		if (num < 0f && num > -1f)
		{
			num = 0f;
		}
		if (num < -1f)
		{
			num = Vector3.Dot(M.Sub(vector3D, r.Land), r.Up) - payload.RideHeight;
		}
		if (r.PhaseTicks == 1 || r.PhaseTicks % 45 == 0)
		{
			BlastTrees(r, r.Land + M.D(r.Up * (payload.Rover.Radius * 0.4f)), payload.Rover.Radius * 1.1f, quiet: true);
		}
		if (r.Ticks % 30 == 0)
		{
			Telemetry(r, com, vel, 0f);
		}
		float num2 = Math.Clamp(MathF.Sqrt(2f * current.DescentAccel * MathF.Max(num - 0.3f, 0f)), current.DescentSpeedMin, current.DescentSpeedMax);
		Vector3 vector = M.ClampLen(M.Flatten(M.Sub(r.Land, vector3D), r.Up) * current.PositionGain, 4f);
		Drive(r, r.Ship, wt, vel, vector - r.Up * num2, lean: false);
		Publish(RecallPhase.Landing, r, vector3D);
		r.Stalled = ((Vector3.Dot(vel, -r.Up) < 0.25f * num2) ? (r.Stalled + 1) : 0);
		if (num < 0.3f || (r.Stalled > 30 && r.PhaseTicks > 60))
		{
			Log.Write($"Sky crane: '{payload.Rover.Facts.Name}' wheels down (gap {num:0.00} m, stalled {r.Stalled}); releasing.");
			r.Thumps++;
			Shared.Arrival = null;
			payload.Released = true;
			Enter(r, Phase.CraneRelease);
		}
		return num;
	}

	private static void CraneRelease(Run r, WorldTransform wt, Vector3D com, Vector3 vel)
	{
		CranePayload payload = r.Payload;
		Drive(r, r.Ship, wt, vel, Vector3.Zero, lean: false);
		int num = 0;
		foreach (GearProbe gear in r.Ship.Gears)
		{
			if (gear.Gear.IsLocked)
			{
				num++;
				if (r.PhaseTicks % 15 == 1)
				{
					gear.Gear.RequestUnlock();
				}
			}
		}
		ParkRover(payload);
		Publish(RecallPhase.Landing, r, Com(payload.Rover.Root));
		if (num == 0 || r.PhaseTicks > 90)
		{
			payload.Rover.Grid.Entity.TryGet<GridPhysicsComponent>()?.SetAlwaysActive(state: false);
			Shared.Beeps.Enqueue(Com(payload.Rover.Root));
			Shared.Toast(payload.Rover.Facts.Name + " has been delivered");
			PlanDeparture(r, com);
			Log.Write($"Sky crane: released ({((num == 0) ? "all gear open" : $"{num} gear still locked")}); climbing {payload.DepartClimb:0} m, then away.");
			Enter(r, Phase.CraneDepart);
		}
	}

	private static bool CraneDepart(Run r, WorldTransform wt, Vector3D com, Vector3 vel)
	{
		Tuning current = Tuning.Current;
		CranePayload payload = r.Payload;
		ParkRover(payload);
		PlayerView view = Shared.View;
		Vector3D vector3D = view?.Position ?? r.Land;
		if (M.Len(M.Norm(M.Flatten(M.Sub(com, vector3D), r.Up))) < 0.1f)
		{
			_ = r.Heading;
		}
		float num = (float)r.PhaseTicks * (1f / 60f);
		bool flag = Vector3.Dot(M.Sub(com, r.Land), r.Up) - (float)payload.DepartStartAlt >= payload.DepartClimb;
		bool flag2 = (byte)(r.Stalled = (((r.PhaseTicks % 3 == 0) ? DepartBlocked(r, com, vel) : (r.Stalled > 0)) ? 1 : 0)) != 0;
		Vector3 des;
		if ((num < 1.5f || !flag) | flag2)
		{
			des = r.Up * (flag2 ? 18f : 12f) + ((flag && !flag2) ? (payload.DepartDir * 5f) : Vector3.Zero);
		}
		else
		{
			r.Heading = M.Norm(M.Lerp(r.Heading, payload.DepartDir, 0.04f));
			des = r.Up * 8f + r.Heading * MathF.Min(current.CruiseSpeed, (num - 1.5f) * 8f);
		}
		Drive(r, r.Ship, wt, vel, des, lean: true);
		double num2 = M.Len(com - vector3D);
		bool flag3 = view == null || Vector3.Dot(M.Norm(M.Sub(com, view.Position)), view.CameraForward) < 0.35f;
		if (((num2 > (double)current.CraneDespawnDistance) & flag3) || num2 > (double)(current.CraneDespawnDistance * 2f) || num > 40f)
		{
			Log.Write($"Sky crane: gone ({num2:0} m out, {(flag3 ? "out of view" : "in view")}).");
			CloseAll(payload.Crane);
			Finish(r, payload.Rover.Facts.Name + " delivered");
			return true;
		}
		return false;
	}

	private static void PlanDeparture(Run r, Vector3D com)
	{
		CranePayload payload = r.Payload;
		PlayerView view = Shared.View;
		Vector3 vector = M.Norm(Vector3.Cross(r.Up, (MathF.Abs(r.Up.X) < 0.9f) ? M.Right : M.Up));
		Vector3 vector2 = ((view != null) ? M.Norm(M.Flatten(M.Sub(com, view.Position), r.Up)) : vector);
		Vector3 vector3 = ((view != null) ? M.Norm(M.Flatten(view.CameraForward, r.Up)) : Vector3.Zero);
		float num = float.MaxValue;
		float num2 = 0f;
		Vector3 departDir = vector2;
		for (int i = 0; i < 16; i++)
		{
			Vector3 vector4 = M.Rotate(Quaternion.CreateFromAxisAngle(r.Up, (float)i * (float)Math.PI / 8f), vector);
			float num3 = 0f;
			for (float num4 = 100f; num4 <= 1000f; num4 += 100f)
			{
				float? num5 = Terrain.HeightAbove(com + M.D(vector4 * num4));
				if (num5.HasValue)
				{
					float valueOrDefault = num5.GetValueOrDefault();
					num3 = MathF.Max(num3, 0f - valueOrDefault);
				}
			}
			float num6 = num3 - 40f * Vector3.Dot(vector4, vector2) + 30f * MathF.Max(0f, Vector3.Dot(vector4, vector3));
			if (num6 < num)
			{
				num = num6;
				departDir = vector4;
				num2 = num3;
			}
		}
		payload.DepartDir = departDir;
		payload.DepartClimb = MathF.Max(25f, num2 + r.Ship.Radius + Tuning.Current.PathClearance + 20f);
		payload.DepartStartAlt = Vector3.Dot(M.Sub(com, r.Land), r.Up);
		r.Heading = M.Norm(M.Flatten(r.Heading, r.Up));
		Log.Write($"Sky crane: way out picked (ground rises {num2:0} m along it within 1 km).");
	}

	private static bool DepartBlocked(Run r, Vector3D com, Vector3 vel)
	{
		Tuning current = Tuning.Current;
		float radius = r.Ship.Radius;
		float num = M.Len(M.Flatten(vel, r.Up));
		if (num < 2f)
		{
			return false;
		}
		Vector3 dir = M.Norm(M.Flatten(vel, r.Up));
		for (float num2 = 0.5f; num2 <= 3f; num2 += 0.5f)
		{
			float? num3 = Terrain.HeightAbove(com + M.D(vel * num2));
			if (num3.HasValue)
			{
				float valueOrDefault = num3.GetValueOrDefault();
				if (valueOrDefault < radius + current.GuardMargin)
				{
					return true;
				}
			}
		}
		float length = radius + num * 3f + current.GuardMargin;
		foreach (var item in CastAll(com, dir, length, r.Ship))
		{
			if (item.Kind != HitKind.Other)
			{
				return true;
			}
		}
		foreach (var item2 in CastAll(com, -r.Up, radius + 8f, r.Ship))
		{
			if (item2.Kind != HitKind.Other)
			{
				return true;
			}
		}
		return false;
	}

	private static void ParkRover(CranePayload pl)
	{
		if (pl.ParkTicks++ > 240 || pl.ParkTicks % 15 != 1)
		{
			return;
		}
		foreach (WheelCornerModuleComponent wheel in pl.Rover.Wheels)
		{
			if (wheel != null && !((IParkingBrake)wheel).IsParked && ((IParkingBrake)wheel).CanPark)
			{
				((IParkingBrake)wheel).RequestToggle();
			}
		}
	}

	private static void CleanupCrane(CranePayload pl)
	{
		try
		{
			foreach (Entity item in pl.Crane)
			{
				MagneticBlockComponent magneticBlockComponent = item.TryGet<MagneticBlockComponent>();
				if (magneticBlockComponent != null && magneticBlockComponent.IsLocked)
				{
					magneticBlockComponent.RequestUnlock();
				}
			}
			pl.Rover.Grid.Entity.TryGet<GridPhysicsComponent>()?.SetAlwaysActive(state: false);
		}
		catch
		{
		}
		CloseAll(pl.Crane);
	}

	private static IdentityId NpcIdentity()
	{
		IdentityId? npc = _npc;
		if (npc.HasValue)
		{
			return npc.GetValueOrDefault();
		}
		IdentityId identityId = default;
		string value = "none";
		try
		{
			if (typeof(IdentitiesSessionComponent).GetProperty("NPCIdentity", BindingFlags.Static | BindingFlags.Public | BindingFlags.NonPublic)?.GetValue(null) is IdentityId identityId2)
			{
				identityId = identityId2;
				value = "IdentitiesSessionComponent.NPCIdentity";
			}
		}
		catch
		{
		}
		if (!identityId.IsValid())
		{
			try
			{
				if (typeof(IdentityId).GetConstructor(BindingFlags.Instance | BindingFlags.NonPublic, null, new Type[1] { typeof(long) }, null)?.Invoke(new object[1] { 1L }) is IdentityId identityId3)
				{
					identityId = identityId3;
					value = "IdentityId(1)";
				}
			}
			catch
			{
			}
		}
		Log.Write($"Sky crane owner: NPC identity {identityId} (via {value}).");
		_npc = identityId;
		return identityId;
	}

	private static Vector3D Com(Entity root)
	{
		WorldTransform worldTransform = root.Data.GetWorldTransform();
		return WorldTransform.Transform(M.D(root.Data.Get<RigidBodyMassProperties>().CenterOfMass), in worldTransform);
	}

	private static HashSet<Entity> RoverBodies(ShipInfo rover)
	{
		HashSet<Entity> hashSet = new HashSet<Entity>(rover.Grids);
		foreach (WheelCornerModuleComponent wheel in rover.Wheels)
		{
			Entity wheelEntity = wheel.WheelEntity;
			if (wheelEntity != null)
			{
				hashSet.Add(wheelEntity);
			}
		}
		return hashSet;
	}

	private static float RideHeight(ShipInfo ship, WorldTransform rootWt, Vector3 seatUp)
	{
		Vector3D a = WorldTransform.Transform(M.D(ship.Root.Data.Get<RigidBodyMassProperties>().CenterOfMass), in rootWt);
		float x = 0f;
		foreach (WheelCornerModuleComponent wheel in ship.Wheels)
		{
			Entity wheelEntity = wheel.WheelEntity;
			if (wheelEntity != null)
			{
				x = MathF.Max(x, Vector3.Dot(M.Sub(a, wheelEntity.Data.GetWorldTransform().Position), seatUp) + wheel.WheelRadius);
			}
		}
		return MathF.Max(x, 0.5f);
	}

	private static void HoldStill(IEnumerable<Entity> bodies)
	{
		foreach (Entity body in bodies)
		{
			CubeGridComponent cubeGridComponent = body.TryGet<CubeGridComponent>();
			if (cubeGridComponent != null && !cubeGridComponent.GridClosing)
			{
				DEntityContext data = body.Data;
				if (data.Has<RigidBodyData>())
				{
					data = body.Data;
					ref RigidBodyData writePtr = ref data.GetWritePtr<RigidBodyData>();
					writePtr.LinearVelocity = Vector3.Zero;
					writePtr.AngularVelocity = Vector3.Zero;
				}
			}
		}
	}

	private static void CloseAll(IEnumerable<Entity> entities)
	{
		if (_server == null)
		{
			return;
		}
		foreach (Entity entity in entities)
		{
			ShipScan.Exclude.Remove(entity);
			try
			{
				CubeGridComponent cubeGridComponent = entity.TryGet<CubeGridComponent>();
				if (cubeGridComponent == null || !cubeGridComponent.GridClosing)
				{
					Entity topLevelParent = entity.GetTopLevelParent();
					if (topLevelParent == null || topLevelParent == entity)
					{
						_server.MarkEntityForClose(entity);
					}
				}
			}
			catch
			{
			}
		}
	}
}
