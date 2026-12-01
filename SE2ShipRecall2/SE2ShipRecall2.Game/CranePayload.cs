using System.Collections.Generic;
using Keen.VRage.DCS.Accessors;
using Keen.VRage.DCS.Components;
using Keen.VRage.Library.Mathematics;

namespace SE2ShipRecall2.Game;

internal sealed class CranePayload
{
	public ShipInfo Rover;

	public List<Entity> Crane = new List<Entity>();

	public Vector3 OffsetPos;

	public Quaternion OffsetRot;

	public float GearDepth;

	public float RideHeight;

	public HashSet<DEntity> Ignore = new HashSet<DEntity>();

	public bool Released;

	public int ParkTicks;

	public Vector3 DepartDir;

	public float DepartClimb;

	public double DepartStartAlt;
}
