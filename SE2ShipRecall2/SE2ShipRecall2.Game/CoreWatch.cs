using System;
using System.Collections.Generic;
using Keen.Game2.Simulation.WorldObjects.CubeBlocks;
using Keen.Game2.Simulation.WorldObjects.CubeGrids;
using Keen.VRage.Core.Game.Data;
using Keen.VRage.Core.Game.Systems;
using Keen.VRage.DCS.Components;
using Keen.VRage.Library.Mathematics;
using Keen.VRage.Physics.Data;
using Keen.VRage.Voxels.Components;
using SE2Core;

namespace SE2ShipRecall2.Game;

internal static class CoreWatch
{
	public static void Check(Session server, DateTime lastTeleport)
	{
		try
		{
			List<(Vector3D, float, string)> list = new List<(Vector3D, float, string)>();
			foreach (Entity item4 in server.GetEntitiesOfType<VoxelPlanetComponent>())
			{
				VoxelPlanetComponent voxelPlanetComponent = item4.TryGet<VoxelPlanetComponent>();
				if (voxelPlanetComponent != null)
				{
					list.Add((item4.Data.GetWorldTransform().Position, voxelPlanetComponent.Radius, item4.DebugName ?? "planet"));
				}
			}
			if (list.Count == 0)
			{
				return;
			}
			List<Entity> list2 = null;
			foreach (Entity item5 in server.GetEntitiesOfType<CubeGridComponent>())
			{
				CubeGridComponent cubeGridComponent = item5.TryGet<CubeGridComponent>();
				if (cubeGridComponent == null || cubeGridComponent.GridClosing)
				{
					continue;
				}
				Vector3D position = item5.Data.GetWorldTransform().Position;
				foreach (var item6 in list)
				{
					Vector3D item = item6.Item1;
					float item2 = item6.Item2;
					string item3 = item6.Item3;
					double num = M.Len(position - item);
					if (!(num > (double)item2 * 0.5))
					{
						int blocks = 0;
						cubeGridComponent.VisitAllBlocksWithComponent((CubeBlockComponent _) =>
						{
							blocks++;
						}, includeSubgrids: false);
						float value = (item5.Data.TryGet<RigidBodyData>(out var data) ? M.Len(data.LinearVelocity) : 0f);
						double totalSeconds = (DateTime.UtcNow - lastTeleport).TotalSeconds;
						Log.Write($"CORE WATCH: grid '{SafeName(cubeGridComponent)}' ({item5.DebugName}) is {num:0} m from the centre of {item3} (radius {item2:0} m): {blocks} block(s), from split {cubeGridComponent.SpawnedFromSplit}, {value:0.0} m/s, {((lastTeleport == DateTime.MinValue) ? "no recall teleport yet" : $"{totalSeconds:0.0} s after the last recall teleport")}. Removing it.");
						(list2 ?? (list2 = new List<Entity>())).Add(item5);
						break;
					}
				}
			}
			if (list2 == null)
			{
				return;
			}
			foreach (Entity item7 in list2)
			{
				server.MarkEntityForClose(item7);
			}
			Shared.Toast($"Ship Recall removed {list2.Count} stray grid piece(s) from a planet's core (see log)");
		}
		catch (Exception ex)
		{
			Log.Write("Core watch failed: " + ex.Message);
		}
	}

	private static string SafeName(CubeGridComponent grid)
	{
		try
		{
			return grid.DisplayName.ToString();
		}
		catch
		{
			return "?";
		}
	}
}
