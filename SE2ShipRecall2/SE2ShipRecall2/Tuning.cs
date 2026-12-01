using System;
using System.IO;
using System.Text.Json;
using SE2Core;

namespace SE2ShipRecall2;

internal sealed class Tuning
{
	private static string? _path;

	private static DateTime _stamp;

	public float MinTwr { get; set; } = 1.2f;

	public float SpaceMinAccel { get; set; } = 0.3f;

	public float GravityThreshold { get; set; } = 0.3f;

	public float ThickAirDensity { get; set; } = 0.3f;

	public float SpawnDistance { get; set; } = 550f;

	public float SpawnDistanceSpace { get; set; } = 800f;

	public float CruiseAltitude { get; set; } = 90f;

	public float TerrainClearance { get; set; } = 35f;

	public float CruiseSpeed { get; set; } = 70f;

	public float CruiseSpeedSpace { get; set; } = 75f;

	public float BrakeAccel { get; set; } = 12f;

	public float MaxAccelCap { get; set; } = 15f;

	public bool RealThrust { get; set; } = true;

	public float ThrustVelocityGain { get; set; } = 3f;

	public float ThrustBiasGain { get; set; } = 0.06f;

	public float LandingGap { get; set; } = 6f;

	public float ParkGapSpace { get; set; } = 12f;

	public float MaxSlopeDeg { get; set; } = 22f;

	public float MaxStep { get; set; } = 2.5f;

	public float PreferredAngle { get; set; } = 35f;

	public float ApproachDistance { get; set; } = 60f;

	public float ApproachHeight { get; set; } = 18f;

	public float PathClearance { get; set; } = 18f;

	public float MaxLateralAccel { get; set; } = 16f;

	public float PathAccel { get; set; } = 9f;

	public float HoverHeight { get; set; } = 5f;

	public float HoverSeconds { get; set; } = 0.25f;

	public bool HoverWhenNoSpot { get; set; } = true;

	public float HoverOnlyClearance { get; set; } = 3f;

	public float HoverHoldSeconds { get; set; } = 180f;

	public float FinalYawDeg { get; set; } = 25f;

	public float DescentAccel { get; set; } = 2.5f;

	public float DescentSpeedMax { get; set; } = 8f;

	public float DescentSpeedMin { get; set; } = 0.9f;

	public float MaxGroundTilt { get; set; } = 20f;

	public float GearCreepSpeed { get; set; } = 0.3f;

	public float GearContactDistance { get; set; } = 0.35f;

	public bool BreakTrees { get; set; } = true;

	public float TreeDamage { get; set; } = 5000f;

	public float TreeImpulse { get; set; } = 4f;

	public int RoverMinWheels { get; set; } = 3;

	public float RoverSpawnDistance { get; set; } = 120f;

	public float RoverSpeed { get; set; } = 12f;

	public float RoverBrake { get; set; } = 2.5f;

	public float RoverStopGap { get; set; } = 4f;

	public float RoverSteerGain { get; set; } = 1.6f;

	public float RoverTimeoutSeconds { get; set; } = 75f;

	public string RoverBeepEvent { get; set; } = "event:/UI/SoundBlock/SoundBlockButton_0505_1";

	public int RoverBeeps { get; set; } = 2;

	public float RoverBeepGap { get; set; } = 0.28f;

	public bool SkyCrane { get; set; } = true;

	public string SkyCraneBlueprint { get; set; } = "SkyCrane";

	public float CraneDespawnDistance { get; set; } = 700f;

	public float GuardLookAhead { get; set; } = 2.5f;

	public float GuardLookAheadSpace { get; set; } = 4f;

	public float GuardClimbRate { get; set; } = 40f;

	public float GuardMargin { get; set; } = 10f;

	public float TreeAllowance { get; set; } = 22f;

	public float PositionGain { get; set; } = 1.5f;

	public float TurnGain { get; set; } = 1.8f;

	public float MaxTurnRate { get; set; } = 0.9f;

	public float BankPerAccel { get; set; } = 0.035f;

	public float MaxBank { get; set; } = 0.45f;

	public float LeanResponse { get; set; } = 0.2f;

	public float TimeoutSeconds { get; set; } = 120f;

	public float FlybyShake { get; set; } = 5f;

	public float WashShake { get; set; } = 1.2f;

	public float TouchdownShake { get; set; } = 4f;

	public float WashHeight { get; set; } = 30f;

	public float DustScale { get; set; } = 1f;

	public bool ArrivalFlare { get; set; } = true;

	public float FlareSmokeScale { get; set; } = 0.8f;

	public static Tuning Current { get; private set; } = new Tuning();

	public static void Init(string folder)
	{
		_path = Path.Combine(folder, "ShipRecall.tuning.json");
		if (!File.Exists(_path))
		{
			try
			{
				File.WriteAllText(_path, JsonSerializer.Serialize(Current, new JsonSerializerOptions
				{
					WriteIndented = true
				}));
			}
			catch (Exception ex)
			{
				Log.Write("Could not write tuning file: " + ex.Message);
			}
		}
		Reload();
	}

	public static void Save()
	{
		if (_path == null)
		{
			return;
		}
		try
		{
			File.WriteAllText(_path, JsonSerializer.Serialize(Current, new JsonSerializerOptions
			{
				WriteIndented = true
			}));
			_stamp = File.GetLastWriteTimeUtc(_path);
		}
		catch (Exception ex)
		{
			Log.Write("Tuning not saved: " + ex.Message);
		}
	}

	public static void Reload()
	{
		if (_path == null || !File.Exists(_path))
		{
			return;
		}
		try
		{
			DateTime lastWriteTimeUtc = File.GetLastWriteTimeUtc(_path);
			if (!(lastWriteTimeUtc == _stamp))
			{
				_stamp = lastWriteTimeUtc;
				Current = JsonSerializer.Deserialize<Tuning>(File.ReadAllText(_path)) ?? new Tuning();
				Log.Write("Tuning loaded.");
			}
		}
		catch (Exception ex)
		{
			Log.Write("Tuning file not loaded (" + ex.Message + "); keeping previous values.");
		}
	}
}
