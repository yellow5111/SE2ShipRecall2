using System;
using System.Linq;
using Keen.Game2.Simulation.GameSystems.RangedAffectGenerators.Gravity;
using Keen.VRage.Core.Game.Data;
using Keen.VRage.Core.Game.Systems;
using Keen.VRage.DCS.Components;
using Keen.VRage.Library.Mathematics;
using SE2Core;

namespace SE2ShipRecall2.Game;

internal static class NaturalGravity
{
	private static bool _logged;

	public static Vector3 At(Session server, Vector3D position, Vector3 total)
	{
		Vector3 zero = Vector3.Zero;
		int num = 0;
		int num2 = 0;
		foreach (Entity item in server.GetEntitiesOfType<GravityGeneratorComponent>())
		{
			GravityGeneratorComponent gravityGeneratorComponent = item.TryGet<GravityGeneratorComponent>();
			if (gravityGeneratorComponent != null)
			{
				if (!IsVoxelBody(item) && !IsVoxelBody(item.GetTopLevelParent() ?? item))
				{
					num2++;
					continue;
				}
				zero += gravityGeneratorComponent.GetGravityAtPoint(position).GravitySum;
				num++;
			}
		}
		if (!_logged)
		{
			_logged = true;
			Log.Write($"Natural gravity at the player: {M.Len(zero):0.00} m/s² from {num} planet/moon generator(s) (total incl. {num2} artificial generator(s): {M.Len(total):0.00} m/s²).");
		}
		return zero;
	}

	private static bool IsVoxelBody(Entity e)
	{
		return e.Components.Any((Component c) => c.GetType().Name.Contains("Voxel", StringComparison.Ordinal));
	}
}
