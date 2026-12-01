using System;
using System.Collections.Generic;
using System.Linq;
using Keen.Game2.Simulation.WorldObjects.CubeBlocks.MechanicalBlocks.Wheels;
using Keen.Game2.Simulation.WorldObjects.CubeBlocks.Pilotable;
using Keen.Game2.Simulation.WorldObjects.CubeGrids;
using Keen.VRage.DCS.Components;
using Keen.VRage.Library.Mathematics;

namespace SE2ShipRecall2.Game;

internal sealed class ShipInfo
{
	public Entity Root;

	public CubeGridComponent Grid;

	public Entity[] Grids = Array.Empty<Entity>();

	public ShipFacts Facts = new ShipFacts();

	public Verdict Verdict = new Verdict(Ok: false, "", -1, 0f);

	public float Radius;

	public List<GearProbe> Gears = new List<GearProbe>();

	public int SeatForwardDir = -1;

	public string SeatSource = "grid forward";

	public float[] GearDepthByDir = new float[6];

	public List<WheelCornerModuleComponent> Wheels = new List<WheelCornerModuleComponent>();

	public Quaternion SeatLocal = Quaternion.Identity;

	public List<SeatComponent> Seats = new List<SeatComponent>();

	public bool GearsByDirAny => Facts.GearsByDir.Any((int n) => n > 0);

	public int MostGearDir()
	{
		int result = -1;
		int num = 0;
		for (int i = 0; i < 6; i++)
		{
			if (Facts.GearsByDir[i] > num)
			{
				num = Facts.GearsByDir[i];
				result = i;
			}
		}
		return result;
	}
}
