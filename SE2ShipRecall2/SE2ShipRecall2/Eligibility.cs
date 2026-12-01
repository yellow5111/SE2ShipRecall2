using System;

namespace SE2ShipRecall2;

internal static class Eligibility
{
	public static Verdict Judge(ShipFacts s, Destination at)
	{
		Tuning current = Tuning.Current;
		if (s.IsStatic)
		{
			return No("Station (static grid)");
		}
		if (s.Docked)
		{
			return No("Docked by connector");
		}
		if (s.Piloted)
		{
			return No("Someone is piloting it");
		}
		if (s.Aboard)
		{
			return No("You are aboard");
		}
		if (s.Busy)
		{
			return No("Already on its way");
		}
		if (s.Mass <= 0f)
		{
			return No("No mass data yet");
		}
		Verdict verdict = JudgeFlight(s, at);
		if (verdict.Ok || !at.InGravity)
		{
			return verdict;
		}
		if (s.Wheels >= current.RoverMinWheels && s.HasSeat)
		{
			return new Verdict(Ok: true, $"Drives to you  ({s.Wheels} wheels)", -1, 0f, Drive: true);
		}
		if (s.Wheels >= current.RoverMinWheels)
		{
			return No("Rover has no seat to drive from");
		}
		return verdict;
	}

	private static Verdict JudgeFlight(ShipFacts s, Destination at)
	{
		Tuning current = Tuning.Current;
		if (s.Gyros == 0)
		{
			return No("No working gyroscope");
		}
		if (!at.InGravity)
		{
			float x = s.ThrustThere[5] / s.Mass;
			float y = s.ThrustThere[4] / s.Mass;
			float num = MathF.Min(x, y);
			if (num >= current.SpaceMinAccel)
			{
				return new Verdict(Ok: true, $"Pulls up alongside  ({num:0.0} m/s² brake)", -1, 0f);
			}
			float num2 = MathF.Min(s.ThrustRated[5], s.ThrustRated[4]) / s.Mass;
			float num3 = MathF.Min(s.ThrustIfPowered[5], s.ThrustIfPowered[4]) / s.Mass;
			if (num2 < current.SpaceMinAccel)
			{
				return No("Needs thrusters facing forward and back");
			}
			if (num3 < current.SpaceMinAccel)
			{
				return No("Thrusters don't work in space (atmospheric)");
			}
			return No("Thrusters have no power or fuel");
		}
		int num4 = -1;
		int num5 = 0;
		for (int i = 0; i < 6; i++)
		{
			if (s.GearsByDir[i] > num5)
			{
				num5 = s.GearsByDir[i];
				num4 = i;
			}
		}
		if (num4 < 0)
		{
			return No("No working landing gear");
		}
		int dir = M.Opposite(num4);
		float num6 = s.Mass * at.Gravity;
		float num7 = s.ThrustThere[dir] / num6;
		if (num7 >= current.MinTwr)
		{
			return new Verdict(Ok: true, $"Lands on {num5} gear  (TWR {num7:0.00})", num4, num7);
		}
		float num8 = s.ThrustIfPowered[dir] / num6;
		float num9 = s.ThrustRated[dir] / num6;
		if (num9 < current.MinTwr)
		{
			return No($"Too heavy to land here (TWR {num9:0.00}, needs {current.MinTwr:0.0})", num4, num7);
		}
		if (num8 < current.MinTwr)
		{
			return No((at.AirDensity > current.ThickAirDensity) ? $"Lift thrusters don't work in atmosphere (TWR {num7:0.00})" : $"Lift thrusters need thicker air (TWR {num7:0.00})", num4, num7);
		}
		return No($"Thrusters have no power or fuel (TWR {num7:0.00})", num4, num7);
	}

	private static Verdict No(string reason, int down = -1, float twr = 0f)
	{
		return new Verdict(Ok: false, reason, down, twr);
	}
}
