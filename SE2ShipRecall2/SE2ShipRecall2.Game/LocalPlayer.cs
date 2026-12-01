using System;
using System.Reflection;
using HarmonyLib;
using Keen.Game2.Client.GameSystems.CameraSystems;
using Keen.Game2.Client.GameSystems.CameraSystems.Adapters;
using Keen.Game2.Client.GameSystems.GPS;
using Keen.Game2.Client.GameSystems.PlayerControl;
using Keen.Game2.Simulation.GameSystems.RangedAffectGenerators.Atmosphere;
using Keen.VRage.Core;
using Keen.VRage.Core.Game.Data;
using Keen.VRage.Core.Game.GameSystems.Gravity;
using Keen.VRage.DCS.Accessors;
using Keen.VRage.DCS.Components;
using Keen.VRage.Library.Mathematics;
using Keen.VRage.Physics.Data;
using SE2Core;

namespace SE2ShipRecall2.Game;

internal static class LocalPlayer
{
	private static FieldInfo? _characterField;

	private static AccessTools.FieldRef<GPSMarkerRenderSessionComponent, CameraComponent?>? _camera;

	private static bool _loggedAir;

	private static bool _loggedView;

	public static Entity? Character { get; private set; }

	internal static void Declare(Feature f)
	{
		f.Postfix(typeof(CharacterHUDComponent), "Keen.VRage.Core.Game.Systems.IInSceneListener.OnAddedToScene", typeof(LocalPlayer), "AddedPostfix", Type.EmptyTypes);
		f.Prefix(typeof(CharacterHUDComponent), "Keen.VRage.Core.Game.Systems.IInSceneListener.OnBeforeRemovedFromScene", typeof(LocalPlayer), "RemovedPrefix", Type.EmptyTypes);
		_characterField = f.NeedField(typeof(CharacterHUDComponent), "_character");
		f.Postfix(typeof(GPSMarkerRenderSessionComponent), "DrawHUDMarkers", typeof(LocalPlayer), "SampleView");
		FieldInfo fieldInfo = f.NeedField(typeof(GPSMarkerRenderSessionComponent), "_cameraComponent");
		if (fieldInfo != null)
		{
			_camera = AccessTools.FieldRefAccess<GPSMarkerRenderSessionComponent, CameraComponent>(fieldInfo);
		}
	}

	private static void AddedPostfix(CharacterHUDComponent __instance)
	{
		Character = _characterField?.GetValue(__instance) as Entity;
		Log.Write("Local character acquired (on foot).");
	}

	private static void RemovedPrefix(CharacterHUDComponent __instance)
	{
		if (!(_characterField?.GetValue(__instance) is Entity entity) || entity == Character)
		{
			Character = null;
			Shared.View = null;
			Log.Write("Local character released (seated, dead or left).");
		}
	}

	private static void SampleView(GPSMarkerRenderSessionComponent __instance)
	{
		Entity character = Character;
		if (character == null || _camera == null)
		{
			return;
		}
		CameraComponent cameraComponent = _camera(__instance);
		if (cameraComponent != null)
		{
			WorldTransform camWt = cameraComponent.Data.GetWorldTransform();
			DEntityContext data = character.Data;
			Vector3D position = data.GetWorldTransform().Position;
			Vector3 velocity = (data.TryGet<RigidBodyData>(out var data2) ? data2.LinearVelocity : Vector3.Zero);
			Vector3 vector = (data.TryGet<GravityEffectData>(out var data3) ? data3.GravitySum : Vector3.Zero);
			float num = -1f;
			if (data.TryGet<AirData>(out var data4))
			{
				num = data4.Density;
			}
			if (!_loggedAir)
			{
				_loggedAir = true;
				Log.Write((num >= 0f) ? $"Air density read from the client character ({num:0.00})." : "Client character has no AirData; the server copy will be asked.");
			}
			Shared.View = new PlayerView(position, velocity, vector, num, M.Norm(M.Rotate(camWt.Orientation, M.Forward)), M.Norm(M.Rotate(camWt.Orientation, M.Up)), M.Norm(M.Rotate(data.GetWorldTransform().Orientation, M.Up)));
			Hooks.Fx.Run(() =>
			{
				Effects.Frame(character, camWt.Position);
			});
			if (!_loggedView)
			{
				_loggedView = true;
				Log.Write($"Camera sampling live (g {M.Len(vector):0.00} m/s²).");
			}
		}
	}

	public static void RefreshIdentity()
	{
		ClientPlayersSessionComponent clientPlayersSessionComponent = Sessions.Client?.SessionComponents.TryGet<ClientPlayersSessionComponent>();
		Shared.Identity = ((clientPlayersSessionComponent != null) ? ((object)clientPlayersSessionComponent.LocalPlayerIdentity) : null);
	}
}
