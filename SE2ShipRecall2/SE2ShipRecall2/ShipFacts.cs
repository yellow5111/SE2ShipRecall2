namespace SE2ShipRecall2;

internal sealed class ShipFacts
{
	public string Name = "";

	public double Distance;

	public float Mass;

	public bool IsStatic;

	public bool Docked;

	public bool Piloted;

	public bool Aboard;

	public bool Busy;

	public bool ParkedOnGrid;

	public int Gyros;

	public int Wheels;

	public bool HasSeat;

	public int[] GearsByDir = new int[6];

	public Thrust6 ThrustThere;

	public Thrust6 ThrustIfPowered;

	public Thrust6 ThrustRated;
}
