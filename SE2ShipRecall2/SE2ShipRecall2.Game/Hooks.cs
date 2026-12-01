using System;
using Keen.Game2.Simulation.WorldObjects.CubeBlocks.Movement;
using Keen.Game2.Simulation.WorldObjects.Movement;
using Keen.Game2.Simulation.WorldObjects.Shared.Movement;
using Keen.VRage.Core;
using Keen.VRage.Core.Game.GameSystems.Gravity;
using Keen.VRage.Core.Game.Systems;
using Keen.VRage.DCS.Accessors;
using Keen.VRage.DCS.Components;
using Keen.VRage.DCS.Scenes;
using Keen.VRage.Library.Mathematics;
using Keen.VRage.Physics.Data;
using SE2Core;

namespace SE2ShipRecall2.Game;

[FeatureDeclarations]
internal static class Hooks
{
	public static Feature Player;

	public static Feature Flight;

	public static Feature Menu;

	public static Feature Swallow;

	public static Feature Fx;

	public static void Declare()
	{
		Player = Feature.Define("Local player", LocalPlayer.Declare);
		Flight = Feature.Define("Recall flight", DeclareFlight, Player);
		Menu = Feature.Define("Recall menu", (Feature _) =>
		{
		}, Flight);
		Swallow = Feature.Define("Menu takes the mouse", InputCapture.DeclareSwallow, Menu);
		Fx = Feature.Define("Landing effects", (Feature _) =>
		{
		}, Flight);
	}

	private static void DeclareFlight(Feature f)
	{
		f.Prefix(typeof(Scene), "Tick", typeof(Hooks), "TickPrefix", new Type[1] { typeof(bool) });
		f.Prefix(typeof(ThrustComponent), "ComputeThrust", typeof(Hooks), "ThrustPrefix");
		f.Postfix(typeof(ThrustComponent), "ComputeThrust", typeof(Hooks), "ThrustPostfix");
	}

	public static void Tick()
	{
		Player.Run(LocalPlayer.RefreshIdentity);
		Flight.Run(CraneBlueprint.Preload);
		Menu.Run(() =>
		{
			InputCapture.EnsureSubscribed();
			RecallMenu.Start(InputCapture.MenuKeyLabel, () => InputCapture.Selected, InputCapture.CatalogKeyLabel, () => InputCapture.CatalogSelected);
		});
		Tuning.Reload();
	}

	private static void TickPrefix(Scene __instance)
	{
		Session server = Sessions.Server;
		if (server != null && __instance == server.Scene)
		{
			RecallFlight.Tick(server);
		}
	}

	private static void ThrustPrefix(Optional<CustomGravity> gravityData, out Vector3 __state)
	{
		__state = (gravityData.HasValue ? gravityData.Value.Value : default(Vector3));
	}

	private static void ThrustPostfix(DEntity entity, in MaxThrustData thrustData, in WorldTransform worldTransform, in RigidBodyMassProperties massData, EntityData<ActiveThrustData> activeThrustData, Writable<VoluntaryThrustData> voluntaryThrustData, Optional<CustomGravity> gravityData, OptionalWritable<GravityEffectData> gravityEffect, Vector3 __state)
	{
		Entity activeRoot = RecallFlight.ActiveRoot;
		if (activeRoot == null || !entity.Equals(activeRoot.DEntity))
		{
			return;
		}
		Vector3 vector = __state;
		if (gravityData.HasValue && gravityData.Value.Value != vector)
		{
			gravityData.Value.Value = vector;
			if (gravityEffect.HasValue)
			{
				gravityEffect.SetChanged();
			}
		}
		float mass = massData.Mass;
		if (!RecallFlight.ThrustOn || !(mass > 0f))
		{
			activeThrustData.TryRemoveFrom(entity);
			Vector3 flames = RecallFlight.Flames;
			if (voluntaryThrustData.Value.VoluntaryThrust != flames)
			{
				voluntaryThrustData.WritableValue.VoluntaryThrust = flames;
			}
			return;
		}
		Quaternion rotation = Quaternion.Inverse(worldTransform.Orientation);
		Vector3 vector2 = Vector3.Transform((RecallFlight.ThrustAccel - vector) * mass, rotation);
		Vector3 positive = thrustData.Regular.Positive;
		Vector3 negative = thrustData.Regular.Negative;
		Vector3 value = new Vector3(Side(vector2.X, positive.X, negative.X), Side(vector2.Y, positive.Y, negative.Y), Side(vector2.Z, positive.Z, negative.Z));
		Vector3 vector3 = Vector3.Transform(value, worldTransform.Orientation);
		RecallFlight.ThrustAchieved = vector3 / mass + vector;
		float num = vector.Length();
		if (num > 0.001f && gravityData.HasValue)
		{
			Vector3 vector4 = -vector / num;
			float num2 = Math.Clamp(Vector3.Dot(vector3 / mass, vector4), 0f, num);
			gravityData.Value.Value = vector + vector4 * num2;
			if (gravityEffect.HasValue)
			{
				gravityEffect.SetChanged();
			}
			vector3 -= vector4 * (num2 * mass);
		}
		Vector3 vector5 = Vector3.Transform(vector3, rotation) * (1f / 60f);
		if (vector5 == Vector3.Zero)
		{
			activeThrustData.TryRemoveFrom(entity);
		}
		else
		{
			activeThrustData[entity].ComputedThrustPerFrame = vector5;
		}
		Vector3 vector6 = new Vector3(Frac(value.X, positive.X, negative.X), Frac(value.Y, positive.Y, negative.Y), Frac(value.Z, positive.Z, negative.Z));
		if (voluntaryThrustData.Value.VoluntaryThrust != vector6)
		{
			voluntaryThrustData.WritableValue.VoluntaryThrust = vector6;
		}
		RecallFlight.HookTicks++;
		static float Frac(float v, float p, float n)
		{
			if (!(v >= 0f))
			{
				if (!(MathF.Abs(n) > 1f))
				{
					return 0f;
				}
				return v / MathF.Abs(n);
			}
			if (!(MathF.Abs(p) > 1f))
			{
				return 0f;
			}
			return v / MathF.Abs(p);
		}
		static float Side(float v, float p, float n)
		{
			if (!(v >= 0f))
			{
				return MathF.Max(v, 0f - MathF.Abs(n));
			}
			return MathF.Min(v, MathF.Abs(p));
		}
	}
}
