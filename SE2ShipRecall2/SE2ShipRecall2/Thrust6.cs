using Keen.VRage.Library.Mathematics;

namespace SE2ShipRecall2;

internal struct Thrust6
{
	public float PX;

	public float NX;

	public float PY;

	public float NY;

	public float PZ;

	public float NZ;

	public float this[int dir] => dir switch
	{
		0 => PX, 
		1 => NX, 
		2 => PY, 
		3 => NY, 
		4 => PZ, 
		_ => NZ, 
	};

	public static Thrust6 From(Vector3 positive, Vector3 negative)
	{
		return new Thrust6
		{
			PX = positive.X,
			NX = negative.X,
			PY = positive.Y,
			NY = negative.Y,
			PZ = positive.Z,
			NZ = negative.Z
		};
	}
}
