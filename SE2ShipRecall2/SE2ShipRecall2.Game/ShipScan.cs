using System;
using System.Collections.Generic;
using System.Linq;
using Keen.Game2.Simulation.GameSystems.EntityDetection;
using Keen.Game2.Simulation.GameSystems.Movement;
using Keen.Game2.Simulation.GameSystems.Ownership;
using Keen.Game2.Simulation.GameSystems.RangedAffectGenerators.Atmosphere;
using Keen.Game2.Simulation.WorldObjects.Characters;
using Keen.Game2.Simulation.WorldObjects.CubeBlocks;
using Keen.Game2.Simulation.WorldObjects.CubeBlocks.MechanicalBlocks;
using Keen.Game2.Simulation.WorldObjects.CubeBlocks.MechanicalBlocks.Wheels;
using Keen.Game2.Simulation.WorldObjects.CubeBlocks.Movement;
using Keen.Game2.Simulation.WorldObjects.CubeBlocks.Pilotable;
using Keen.Game2.Simulation.WorldObjects.CubeGrids;
using Keen.Game2.Simulation.WorldObjects.CubeGrids.Movement;
using Keen.Game2.Simulation.WorldObjects.CubeGrids.Physicss;
using Keen.Game2.Simulation.WorldObjects.Movement;
using Keen.Game2.Simulation.WorldObjects.Shared.Movement;
using Keen.VRage.Core;
using Keen.VRage.Core.Game.Data;
using Keen.VRage.Core.Game.Systems;
using Keen.VRage.DCS.Accessors;
using Keen.VRage.DCS.Components;
using Keen.VRage.Library.Collections.Readers;
using Keen.VRage.Library.Definitions;
using Keen.VRage.Library.Mathematics;
using Keen.VRage.Library.Utils;
using Keen.VRage.Physics.Data;
using SE2Core;

namespace SE2ShipRecall2.Game;

internal static class ShipScan
{
	public static readonly Dictionary<Entity, ShipInfo> Known = new Dictionary<Entity, ShipInfo>();

	public static readonly HashSet<Entity> Exclude = new HashSet<Entity>();

	private static bool _loggedAirSource;

	public static float AirDensityCache;

	public static void Scan(Session server, PlayerView view, Entity? busy)
	{
		object identity = Shared.Identity;
		float gravity = M.Len(NaturalGravity.At(server, view.Position, view.Gravity));
		Destination at = new Destination(gravity, AirDensityAt(server, view));
		List<(ShipRow, bool)> list = new List<(ShipRow, bool)>();
		HashSet<Entity> hashSet = new HashSet<Entity>();
		Known.Clear();
		foreach (Entity item2 in server.GetEntitiesOfType<CubeGridComponent>())
		{
			if (hashSet.Contains(item2))
			{
				continue;
			}
			CubeGridComponent cubeGridComponent = item2.TryGet<CubeGridComponent>();
			if (cubeGridComponent == null || cubeGridComponent.GridClosing)
			{
				continue;
			}
			Entity[] array;
			try
			{
				array = cubeGridComponent.GetAllGridsInShip().ToArray();
			}
			catch
			{
				array = new Entity[1] { item2 };
			}
			if (!array.Contains(item2))
			{
				array = array.Append(item2).ToArray();
			}
			Entity[] array2 = array;
			foreach (Entity item in array2)
			{
				hashSet.Add(item);
			}
			if (array.Any(Exclude.Contains))
			{
				continue;
			}
			foreach (Entity[] item3 in SplitIntoShips(array))
			{
				if (identity == null || !item3.Any((Entity m) => object.Equals(m.TryGet<OwnershipComponent>()?.Owner, identity)))
				{
					continue;
				}
				Entity entity = item3[0];
				int num = -1;
				array2 = item3;
				foreach (Entity entity2 in array2)
				{
					int n = 0;
					entity2.TryGet<CubeGridComponent>()?.VisitAllBlocksWithComponent((CubeBlockComponent _) =>
					{
						n++;
					}, includeSubgrids: false);
					if (n > num)
					{
						num = n;
						entity = entity2;
					}
				}
				ShipInfo shipInfo = Measure(entity, item3, view, busy);
				shipInfo.Verdict = Eligibility.Judge(shipInfo.Facts, at);
				Known[entity] = shipInfo;
				string status = ((shipInfo.Verdict.Ok && shipInfo.Facts.ParkedOnGrid) ? (shipInfo.Verdict.Reason + "  - unlocks from its pad") : shipInfo.Verdict.Reason);
				list.Add((new ShipRow(entity, shipInfo.Facts.Name, shipInfo.Facts.Distance, shipInfo.Verdict.Ok, status), shipInfo.Verdict.Ok));
			}
		}
		Shared.Ships = list.OrderByDescending(((ShipRow Row, bool Ok) r) => r.Ok).ThenBy(((ShipRow Row, bool Ok) r) => r.Row.Distance).Select(((ShipRow Row, bool Ok) r) => r.Row)
			.ToList();
		Shared.ShipsScanned = true;
	}

	private static List<Entity[]> SplitIntoShips(Entity[] group)
	{
		Dictionary<Entity, int> index = new Dictionary<Entity, int>();
		for (int i = 0; i < group.Length; i++)
		{
			index[group[i]] = i;
		}
		int[] parent = Enumerable.Range(0, group.Length).ToArray();
		for (int j = 0; j < group.Length; j++)
		{
			CubeGridComponent cubeGridComponent = group[j].TryGet<CubeGridComponent>();
			if (cubeGridComponent == null)
			{
				continue;
			}
			int self = j;
			cubeGridComponent.VisitAllBlocksWithComponent((MechanicalBlockComponent mb) =>
			{
				try
				{
					if (mb.IsConnected && index.TryGetValue(mb.GetConnectedRoot(), out var value))
					{
						parent[Find(self)] = Find(value);
					}
				}
				catch
				{
				}
			}, includeSubgrids: false);
		}
		return (from g in Enumerable.Range(0, @group.Length).GroupBy(Find)
			select g.Select((int num) => @group[num]).ToArray()).ToList();
		int Find(int num)
		{
			while (parent[num] != num)
			{
				num = (parent[num] = parent[parent[num]]);
			}
			return num;
		}
	}

	internal static ShipInfo MeasureGroup(Entity root, Entity[] members, PlayerView view)
	{
		return Measure(root, members, view, null);
	}

	private static ShipInfo Measure(Entity root, Entity[] members, PlayerView view, Entity? busy)
	{
		CubeGridComponent grid = root.TryGet<CubeGridComponent>();
		ShipFacts f = new ShipFacts
		{
			Name = GridName(grid)
		};
		ShipInfo info = new ShipInfo
		{
			Root = root,
			Grid = grid,
			Grids = members,
			Facts = f
		};
		DEntityContext data = root.Data;
		WorldTransform wt = data.GetWorldTransform();
		Vector3D com = WorldTransform.Transform(M.D((data.TryGet<RigidBodyMassProperties>(out var data2) ? data2 : default(RigidBodyMassProperties)).CenterOfMass), in wt);
		f.Distance = M.Len(com - view.Position);
		f.Busy = busy != null && busy == root;
		Entity[] array = members;
		foreach (Entity obj in array)
		{
			if (obj.Data.TryGet<RigidBodyMassProperties>(out var data3))
			{
				f.Mass += data3.Mass;
			}
			GridPhysicsComponent gridPhysicsComponent = obj.TryGet<GridPhysicsComponent>();
			if (gridPhysicsComponent != null && gridPhysicsComponent.GridMotionType == BodyArgs.Motion.Static)
			{
				f.IsStatic = true;
			}
		}
		if (f.IsStatic)
		{
			return info;
		}
		DictionaryReader<StringId, ThrustClassData> classes = Singleton<DefinitionManager>.Instance.GetConfiguration<ThrustClassesConfiguration>().ThrustClasses;
		Thrust6Directions there = Thrust6Directions.Zero;
		Thrust6Directions ifPowered = Thrust6Directions.Zero;
		Thrust6Directions rated = Thrust6Directions.Zero;
		float density = AirDensityCache;
		float radius = 0f;
		array = members;
		foreach (Entity entity in array)
		{
			CubeGridComponent cubeGridComponent = entity.TryGet<CubeGridComponent>();
			if (cubeGridComponent == null)
			{
				continue;
			}
			bool isRoot = entity == root;
			cubeGridComponent.VisitAllBlocksWithComponent((CubeBlockComponent b) =>
			{
				Entity entity2 = b.Entity;
				float num = (float)M.Len(entity2.Data.GetWorldTransform().Position - com) + 1.5f;
				if (num > radius)
				{
					radius = num;
				}
				bool flag = entity2.TryGet<FunctionalBlockComponent>()?.Working ?? true;
				SeatComponent seatComponent = entity2.TryGet<SeatComponent>();
				if (seatComponent != null && seatComponent.HasPilot)
				{
					f.Piloted = true;
				}
				if (seatComponent != null)
				{
					info.Seats.Add(seatComponent);
				}
				bool flag2 = entity2.TryGet<CockpitComponent>() != null;
				if (isRoot && (flag2 || seatComponent != null) && (flag2 || info.SeatSource != "cockpit"))
				{
					Vector3 value = M.Rotate(entity2.Data.GetWorldTransform().Orientation, M.Forward);
					info.SeatForwardDir = M.NearestDir(Vector3.Transform(value, Quaternion.Inverse(wt.Orientation)));
					info.SeatSource = (flag2 ? "cockpit" : "seat");
					info.SeatLocal = Quaternion.Normalize(M.Mul(Quaternion.Inverse(wt.Orientation), entity2.Data.GetWorldTransform().Orientation));
					f.HasSeat = true;
				}
				if (isRoot & flag)
				{
					WheelCornerModuleComponent wheelCornerModuleComponent = entity2.TryGet<WheelCornerModuleComponent>();
					if (wheelCornerModuleComponent != null && wheelCornerModuleComponent.WheelEntity != null)
					{
						info.Wheels.Add(wheelCornerModuleComponent);
						f.Wheels++;
					}
				}
				ConnectorComponent connectorComponent = entity2.TryGet<ConnectorComponent>();
				if (connectorComponent != null && connectorComponent.IsConnected)
				{
					f.Docked = true;
				}
				if ((entity2.TryGet<GyroscopeComponent>() != null) & flag)
				{
					f.Gyros++;
				}
				MagneticBlockComponent magneticBlockComponent = entity2.TryGet<MagneticBlockComponent>();
				if (magneticBlockComponent != null)
				{
					if (magneticBlockComponent.IsLocked)
					{
						Entity lockedEntity = magneticBlockComponent.LockedEntity;
						if (lockedEntity != null && (lockedEntity.TryGet<CubeGridComponent>() != null || lockedEntity.TryGet<CubeBlockComponent>() != null))
						{
							f.ParkedOnGrid = true;
						}
					}
					if (isRoot & flag)
					{
						(Vector3D Origin, Vector3 Dir) tuple = GearRay(magneticBlockComponent, com);
						Vector3D item = tuple.Origin;
						Vector3 item2 = tuple.Dir;
						int num2 = M.NearestDir(Vector3.Transform(item2, Quaternion.Inverse(wt.Orientation)));
						f.GearsByDir[num2]++;
						info.GearDepthByDir[num2] = MathF.Max(info.GearDepthByDir[num2], Vector3.Dot(M.Sub(item, com), item2));
						info.Gears.Add(new GearProbe(magneticBlockComponent, num2));
					}
				}
				if (isRoot)
				{
					ThrusterComponent thrusterComponent = entity2.TryGet<ThrusterComponent>();
					if (thrusterComponent != null && entity2.Data.TryGet<ThrustData>(out var data4) && !entity2.Data.Has<DisabledTag>() && classes.TryGetValue(data4.ThrustClass, out var value2))
					{
						float thrustEfficiency = GridMovementCollectorComponent.GetThrustEfficiency(in value2, density, 0f);
						float thrustPower = thrusterComponent.Definition.ThrustPower;
						rated.GetDirectionValue(data4.Direction) += thrustPower;
						ifPowered.GetDirectionValue(data4.Direction) += thrustPower * thrustEfficiency;
						there.GetDirectionValue(data4.Direction) += data4.MaxThrustPower * thrustEfficiency;
					}
				}
			}, includeSubgrids: false);
		}
		f.ThrustThere = Thrust6.From(there.Positive, there.Negative);
		f.ThrustIfPowered = Thrust6.From(ifPowered.Positive, ifPowered.Negative);
		f.ThrustRated = Thrust6.From(rated.Positive, rated.Negative);
		info.Radius = Math.Max(radius, 3f);
		f.Aboard = f.Distance < (double)(info.Radius * 0.8f);
		return info;
	}

	public static (Vector3D Origin, Vector3 Dir) GearRay(MagneticBlockComponent gear, Vector3D com)
	{
		EntityDetectorBaseComponent entityDetectorBaseComponent = gear.Entity.Components.OfType<EntityDetectorBaseComponent>().FirstOrDefault();
		Vector3D position;
		Vector3 v;
		if (entityDetectorBaseComponent != null)
		{
			WorldTransform transform = entityDetectorBaseComponent.GetTransform();
			position = transform.Position;
			v = M.Rotate(transform.Orientation, M.Forward);
		}
		else
		{
			WorldTransform worldTransform = gear.Entity.Data.GetWorldTransform();
			position = worldTransform.Position;
			v = M.Rotate(worldTransform.Orientation, M.Forward);
		}
		v = M.Norm(v);
		return (Origin: position, Dir: (Vector3.Dot(v, M.Sub(position, com)) >= 0f) ? v : (-v));
	}

	public static float AirDensityAt(Session server, PlayerView view)
	{
		float num = view.AirDensity;
		string value = "client character";
		if (num < 0f)
		{
			value = "server character";
			Entity entity = null;
			double num2 = 5.0;
			foreach (Entity item in server.GetEntitiesOfType<CharacterComponent>())
			{
				double num3 = M.Len(item.Data.GetWorldTransform().Position - view.Position);
				if (num3 < num2)
				{
					num2 = num3;
					entity = item;
				}
			}
			if (entity != null && entity.Data.TryGet<AirData>(out var data))
			{
				num = data.Density;
			}
			else
			{
				num = 0f;
				value = "none found - assuming vacuum";
			}
		}
		if (!_loggedAirSource)
		{
			_loggedAirSource = true;
			Log.Write($"Air density at the player: {num:0.000} ({value}), gravity {view.G:0.00} m/s² (total).");
		}
		AirDensityCache = num;
		return num;
	}

	private static string GridName(CubeGridComponent grid)
	{
		try
		{
			string text = grid.DisplayName.ToString();
			return string.IsNullOrWhiteSpace(text) ? "Unnamed ship" : text;
		}
		catch
		{
			return "Unnamed ship";
		}
	}
}
