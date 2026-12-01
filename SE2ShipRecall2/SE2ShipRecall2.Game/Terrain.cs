using System;
using Keen.VRage.Core.Game.Data;
using Keen.VRage.Core.Game.Systems;
using Keen.VRage.DCS.Components;
using Keen.VRage.Library.Mathematics;
using Keen.VRage.Voxels.Components;
using SE2Core;

namespace SE2ShipRecall2.Game;

internal static class Terrain
{
	private static VoxelPlanetComponent? _planet;

	private static float _bias;

	private static bool _logged;

	private static int _failures;

	public static void Unbind()
	{
		_planet = null;
		_bias = 0f;
	}

	public static void Bind(Session server, Vector3D player)
	{
		_planet = null;
		_bias = 0f;
		double num = double.MaxValue;
		foreach (Entity item in server.GetEntitiesOfType<VoxelPlanetComponent>())
		{
			VoxelPlanetComponent voxelPlanetComponent = item.TryGet<VoxelPlanetComponent>();
			if (voxelPlanetComponent != null)
			{
				double num2 = M.Len(item.Data.GetWorldTransform().Position - player) - (double)voxelPlanetComponent.RadiusWithMaxHills;
				if (num2 < num)
				{
					num = num2;
					_planet = voxelPlanetComponent;
				}
			}
		}
		if (!_logged)
		{
			_logged = true;
			Log.Write((_planet != null) ? $"Height map: planet r={_planet.Radius / 1000f:0.0} km found in the server session." : "Height map: no planet in the server session; planning on raycasts only.");
		}
	}

	public static void Calibrate(Vector3D ground)
	{
		_bias = 0f;
		float? num = Raw(ground);
		if (num.HasValue)
		{
			float value = (_bias = num.GetValueOrDefault());
			Log.Write($"Height map calibrated at the landing spot: map reads {value:+0.0;-0.0} m off the real ground.");
		}
	}

	public static float? HeightAbove(Vector3D world)
	{
		float? num = Raw(world);
		if (num.HasValue)
		{
			float valueOrDefault = num.GetValueOrDefault();
			return valueOrDefault - _bias;
		}
		return null;
	}

	private static float? Raw(Vector3D world)
	{
		VoxelPlanetComponent planet = _planet;
		if (planet == null)
		{
			return null;
		}
		try
		{
			Vector3 vector = planet.WorldToLocalPosition(world);
			float sampledHeight = planet.QueryMaterialAndBiome(vector, 0, pinned: false).SampledHeight;
			if (float.IsNaN(sampledHeight))
			{
				sampledHeight = planet.QueryMaterialAndBiome(vector, 2, pinned: false).SampledHeight;
			}
			if (float.IsNaN(sampledHeight))
			{
				return null;
			}
			return M.Len(vector) - (planet.AtmosphereRadius + sampledHeight);
		}
		catch (Exception ex)
		{
			if (_failures++ < 3)
			{
				Log.Write("Height map query failed: " + ex.Message);
			}
			return null;
		}
	}
}
