using System;
using System.Collections.Generic;
using System.Diagnostics;
using Keen.Game2.Client.GameSystems.CameraSystems.Shake;
using Keen.VRage.Audio;
using Keen.VRage.Audio.EngineComponents;
using Keen.VRage.Core;
using Keen.VRage.Core.Game.Data;
using Keen.VRage.Core.Game.GameSystems.Audio;
using Keen.VRage.Core.Game.Systems;
using Keen.VRage.DCS.Components;
using Keen.VRage.Game.Client.Effects.Components;
using Keen.VRage.Library.Definitions;
using Keen.VRage.Library.Mathematics;
using Keen.VRage.Library.Utils;
using Keen.VRage.Render.Data;
using SE2Core;

namespace SE2ShipRecall2.Game;

internal static class Effects
{
#if SE2_40
	private const int NoBudget = -1;
#else
	private static int? NoBudget => null;
#endif

	private static readonly Guid DustLarge = new Guid("00600fdb-6fd7-4ce8-b70a-5f906b4865f4");

	private static readonly Guid DustSmall = new Guid("0478eb61-84de-4d0c-94a9-891ca9a4cd86");

	private static ParticleEffectHandle? _dust;

	private static readonly Guid FlareSmoke = new Guid("62038aaf-8bec-41ff-9639-32ba519f2416");

	private static readonly Guid FlareFire = new Guid("86b7b7e9-7372-4f8e-afc3-f5263bebdd5e");

	private static ParticleEffectHandle? _flareSmoke;

	private static ParticleEffectHandle? _flareFire;

	private static ArrivalMarker? _flareAt;

	private static bool _loggedFlare;

	private static int _thumps;

	private static int _bursts;

	private static double _thumpAt = -10.0;

	private static double _burstAt = -10.0;

	private static bool _loggedDust;

	private static readonly Stopwatch Clock = Stopwatch.StartNew();

	private static readonly List<(double At, Vector3D Where)> PendingBeeps = new List<(double, Vector3D)>();

	private static bool _loggedBeep;

	public static void Frame(Entity character, Vector3D cameraPos)
	{
		Session client = Sessions.Client;
		if (client == null)
		{
			return;
		}
		double totalSeconds = Clock.Elapsed.TotalSeconds;
		Beep(totalSeconds);
		Flare(client, Shared.Arrival);
		ShipFx fx = Shared.Fx;
		Tuning current = Tuning.Current;
		if (fx == null)
		{
			StopDust();
			Shake(character, Decay(totalSeconds, _thumpAt, 0.6) * current.TouchdownShake);
			return;
		}
		if (fx.Thumps != _thumps)
		{
			_thumps = fx.Thumps;
			_thumpAt = totalSeconds;
		}
		if (fx.Bursts != _bursts)
		{
			_bursts = fx.Bursts;
			_burstAt = totalSeconds;
		}
		double num = M.Len(fx.Com - cameraPos);
		float num2 = (float)Math.Clamp(1.0 - num / ((double)fx.Radius * 2.5 + 60.0), 0.0, 1.0);
		float num3 = Math.Clamp(M.Len(fx.Velocity) / 40f, 0f, 1f);
		float level = num2 * num2 * (current.FlybyShake * num3 + current.WashShake * fx.WashStrength) + Decay(totalSeconds, _thumpAt, 0.6) * current.TouchdownShake;
		Shake(character, level);
		if (fx.Wash)
		{
			Dust(client, fx, Decay(totalSeconds, _burstAt, 1.5));
		}
		else
		{
			StopDust();
		}
	}

	private static void Flare(Session client, ArrivalMarker? at)
	{
		if ((object)at == _flareAt)
		{
			return;
		}
		StopFlare();
		_flareAt = at;
		if (at == null || !Tuning.Current.ArrivalFlare)
		{
			return;
		}
		ParticleEffectsSessionComponent particleEffectsSessionComponent = client.SessionComponents.TryGet<ParticleEffectsSessionComponent>();
		if (particleEffectsSessionComponent != null)
		{
			Vector3 vector = M.Norm(at.Up);
			Vector3 forward = M.Norm(Vector3.Cross(vector, (MathF.Abs(vector.X) < 0.9f) ? M.Right : M.Up));
			WorldTransform worldTransform = new WorldTransform(at.Position + M.D(vector * 0.2f), Quaternion.CreateFromForwardUp(forward, vector));
			Tuning current = Tuning.Current;
			ParticleEffectBaseDefinition particleEffectBaseDefinition = Def(FlareSmoke);
			if (particleEffectBaseDefinition != null)
			{
				_flareSmoke = particleEffectsSessionComponent.TrySpawnEffect(worldTransform, particleEffectBaseDefinition, new ParticleEffectUserParameters
				{
					EmitterScaleMultiplier = current.FlareSmokeScale,
					ColorMultiplier = new ColorSRGB(1f, 0.12f, 0.08f)
				}, (IRenderParent)null, NoBudget, EntityType.Default, "ShipRecall.FlareSmoke", false, true);
			}
			ParticleEffectBaseDefinition particleEffectBaseDefinition2 = Def(FlareFire);
			if (particleEffectBaseDefinition2 != null)
			{
				_flareFire = particleEffectsSessionComponent.TrySpawnEffect(worldTransform, particleEffectBaseDefinition2, new ParticleEffectUserParameters
				{
					EmitterScaleMultiplier = 0.35f,
					ColorMultiplier = new ColorSRGB(1f, 0.25f, 0.2f)
				}, (IRenderParent)null, NoBudget, EntityType.Default, "ShipRecall.FlareFire", false, true);
			}
			if (!_loggedFlare)
			{
				_loggedFlare = true;
				Log.Write($"Arrival flare: smoke {((_flareSmoke != null) ? "on" : "refused")}, flare {((_flareFire != null) ? "on" : "refused")}.");
			}
		}
	}

	private static void StopFlare()
	{
		_flareSmoke?.StopEmitting();
		_flareSmoke?.DisposeAfterParticlesDie();
		_flareFire?.StopEmitting();
		_flareFire?.DisposeAfterParticlesDie();
		_flareSmoke = (_flareFire = null);
	}

	private static ParticleEffectBaseDefinition? Def(Guid id)
	{
		if (!Singleton<DefinitionManager>.Instance.TryGetDefinition(id, out Definition definition))
		{
			return null;
		}
		return definition as ParticleEffectBaseDefinition;
	}

	private static void Beep(double now)
	{
		Tuning current = Tuning.Current;
		Vector3D result;
		while (Shared.Beeps.TryDequeue(out result))
		{
			for (int i = 0; i < Math.Max(1, current.RoverBeeps); i++)
			{
				PendingBeeps.Add((now + (double)((float)i * current.RoverBeepGap), result));
			}
		}
		for (int num = PendingBeeps.Count - 1; num >= 0; num--)
		{
			if (!(PendingBeeps[num].At > now))
			{
				Vector3D item = PendingBeeps[num].Where;
				PendingBeeps.RemoveAt(num);
				try
				{
					AudioEngineComponent audioEngineComponent = Singleton<VRageCore>.Instance.Engine?.TryGet<AudioEngineComponent>();
					AudioEvent? audioEvent = AudioEvent.FromString(current.RoverBeepEvent);
					if (audioEngineComponent == null || !audioEvent.HasValue)
					{
						if (!_loggedBeep)
						{
							_loggedBeep = true;
							Log.Write("Beep: no audio engine or bad RoverBeepEvent; no beep.");
						}
					}
					else
					{
						audioEvent.Value.Play(audioEngineComponent, new WorldTransform(item, Quaternion.Identity));
						if (!_loggedBeep)
						{
							_loggedBeep = true;
							Log.Write("Beep played (" + current.RoverBeepEvent + ").");
						}
					}
				}
				catch (Exception ex)
				{
					if (!_loggedBeep)
					{
						_loggedBeep = true;
						Log.Write("Beep failed: " + ex.Message);
					}
				}
			}
		}
	}

	private static float Decay(double now, double at, double seconds)
	{
		return (float)Math.Clamp(1.0 - (now - at) / seconds, 0.0, 1.0);
	}

	private static void Shake(Entity character, float level)
	{
		if (!(level <= 0.05f))
		{
			(character.GetTopLevelParent() ?? character).AddCameraShake(Math.Min(level, 15f), 15f);
		}
	}

	private static void Dust(Session client, ShipFx fx, float burst)
	{
		float emitterScaleMultiplier = Tuning.Current.DustScale * Math.Clamp(fx.Radius / 8f, 0.5f, 3f) * (0.35f + 0.65f * fx.WashStrength) * (1f + 1.5f * burst);
		ParticleEffectUserParameters particleEffectUserParameters = new ParticleEffectUserParameters();
		particleEffectUserParameters.EmitterScaleMultiplier = emitterScaleMultiplier;
		ParticleEffectUserParameters parameters = particleEffectUserParameters;
		Vector3 vector = M.Norm(M.Sub(fx.Com, fx.WashPoint));
		if (M.Len(vector) < 0.5f)
		{
			return;
		}
		Vector3 forward = M.Norm(Vector3.Cross(vector, (MathF.Abs(vector.X) < 0.9f) ? M.Right : M.Up));
		WorldTransform worldTransform = new WorldTransform(fx.WashPoint, Quaternion.CreateFromForwardUp(forward, vector));
		if (_dust == null)
		{
			ParticleEffectsSessionComponent particleEffectsSessionComponent = client.SessionComponents.TryGet<ParticleEffectsSessionComponent>();
			ParticleEffectBaseDefinition particleEffectBaseDefinition = (Singleton<DefinitionManager>.Instance.TryGetDefinition((fx.Radius > 10f) ? DustLarge : DustSmall, out Definition definition) ? (definition as ParticleEffectBaseDefinition) : null);
			if (particleEffectsSessionComponent == null || particleEffectBaseDefinition == null)
			{
				if (!_loggedDust)
				{
					_loggedDust = true;
					Log.Write("Landing dust effect not available; no dust.");
				}
				return;
			}
			_dust = particleEffectsSessionComponent.TrySpawnEffect(worldTransform, particleEffectBaseDefinition, parameters, (IRenderParent)null, NoBudget, EntityType.Default, "ShipRecall.Dust", true, true);
			if (!_loggedDust)
			{
				_loggedDust = true;
				Log.Write((_dust != null) ? "Landing dust spawned." : "Landing dust refused by the particle budget.");
			}
		}
		else
		{
			_dust.SetParameters(in parameters);
			_dust.UpdateParent(null, worldTransform);
		}
	}

	private static void StopDust()
	{
		_dust?.DisposeAfterParticlesDie();
		_dust = null;
	}
}
