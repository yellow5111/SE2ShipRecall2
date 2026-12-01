namespace SE2ShipRecall2;

internal readonly record struct Destination(float Gravity, float AirDensity)
{
	public bool InGravity => Gravity >= Tuning.Current.GravityThreshold;
}
