using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using Keen.Game2.Client.GameSystems.Blueprints;
using Keen.Game2.Simulation.GameSystems.Blueprints;
using Keen.Game2.Simulation.GameSystems.Economy;
using Keen.Game2.Simulation.GameSystems.Identities;
using Keen.Game2.Simulation.GameSystems.Ownership;
using Keen.Game2.Simulation.GameSystems.PCU;
using Keen.Game2.Simulation.GameSystems.Player;
using Keen.Game2.Simulation.RuntimeSystems.CoreScenes;
using Keen.Game2.Simulation.WorldObjects.CubeBlocks.ResourceDistribution.Resources;
using Keen.Game2.Simulation.WorldObjects.CubeGrids;
using Keen.Game2.Simulation.WorldObjects.CubeGrids.Physicss;
using Keen.VRage.Core;
using Keen.VRage.Core.Game.Components;
using Keen.VRage.Core.Game.Data;
using Keen.VRage.Core.Game.Systems;
using Keen.VRage.DCS.Accessors;
using Keen.VRage.DCS.Components;
using Keen.VRage.DCS.ObjectBuilders;
using Keen.VRage.Library.Mathematics;
using Keen.VRage.Library.Utils;
using Keen.VRage.Physics.Data;
using SE2Core;

namespace SE2ShipRecall2.Game;

internal static class DropShip
{
	private sealed class Pending
	{
		public CatalogEntry Entry;

		public PlayerView View;

		public List<Entity> Spawned = new List<Entity>();

		public int Ticks;
	}

	private static readonly object Lifetime = new object();

	private static volatile bool _loading;

	private static Pending? _pending;

	private static int _creditTick;

	public static bool Busy
	{
		get
		{
			if (!_loading)
			{
				return _pending != null;
			}
			return true;
		}
	}

	public static void Purchase(CatalogEntry e)
	{
		PlayerView view = Shared.View;
		if (view == null)
		{
			return;
		}
		if (!e.Found)
		{
			Shared.Toast(e.Title + ": blueprint not found");
			return;
		}
		bool flag = Busy;
		if (!flag)
		{
			RecallPhase phase = Shared.Status.Phase;
			bool flag2 = (uint)(phase - 1) <= 2u;
			flag = flag2;
		}
		if (flag)
		{
			Shared.Toast("A delivery is already on its way");
			return;
		}
		Wallet wallet = Shared.Wallet;
		if ((object)wallet != null && wallet.Credits < (double)e.Price)
		{
			Shared.Toast($"{e.Title} costs {e.Price:N0} - you have {wallet.Credits:N0}");
			return;
		}
		IBlueprints blueprints = FindBlueprints();
		if (blueprints == null)
		{
			Shared.Toast("Blueprint system not available");
			Log.Write("Drop ship: no IBlueprints service found.");
			return;
		}
		_loading = true;
		Shared.DropStatus = "Preparing " + e.Title + "...";
		Log.Write($"Drop ship: loading blueprint '{e.Folder}' ({e.Price} credits).");
		LoadAsync(blueprints, e, view);
	}

	private static async Task LoadAsync(IBlueprints blueprints, CatalogEntry e, PlayerView view)
	{
		_ = 1;
		try
		{
			Blueprint blueprint = await blueprints.TryLoadAsync(new BlueprintId(StringId.Get(e.Folder)), Lifetime);
			if (blueprint == null)
			{
				Fail(e, "blueprint couldn't be opened");
				return;
			}
			BlueprintEntityBundle blueprintEntityBundle = await blueprint.TryLoadGridAsync(Lifetime);
			if (blueprintEntityBundle == null)
			{
				Fail(e, "blueprint grid couldn't be loaded");
			}
			else
			{
				Shared.DropRequests.Enqueue((blueprintEntityBundle.Bundle, e, view));
			}
		}
		catch (Exception value)
		{
			Log.Write($"Drop ship: loading '{e.Folder}' failed: {value}");
			Fail(e, "loading failed");
		}
		finally
		{
			_loading = false;
		}
	}

	private static void Fail(CatalogEntry e, string why)
	{
		Shared.DropStatus = null;
		Shared.Toast(e.Title + ": " + why);
		Log.Write($"Drop ship: '{e.Title}' - {why}.");
	}

	internal static IBlueprints? FindBlueprints()
	{
		Entity engine = Singleton<VRageCore>.Instance.Engine;
		BlueprintSystemComponent blueprintSystemComponent = engine?.TryGet<BlueprintSystemComponent>();
		if (blueprintSystemComponent != null)
		{
			return blueprintSystemComponent;
		}
		if (engine?.Scene?.UserObject is GameCoreScene gameCoreScene)
		{
			BlueprintSystemComponent blueprintSystemComponent2 = gameCoreScene.GameClientEntity()?.TryGet<BlueprintSystemComponent>();
			if (blueprintSystemComponent2 != null)
			{
				return blueprintSystemComponent2;
			}
			foreach (Entity entity in gameCoreScene.Entities)
			{
				BlueprintSystemComponent blueprintSystemComponent3 = entity.TryGet<BlueprintSystemComponent>();
				if (blueprintSystemComponent3 != null)
				{
					return blueprintSystemComponent3;
				}
			}
		}
		return null;
	}

	public static void ServerTick(Session server)
	{
		if (Shared.CatalogOpen && ++_creditTick % 30 == 1)
		{
			double? num = Credits(server);
			object wallet;
			if (num.HasValue)
			{
				double valueOrDefault = num.GetValueOrDefault();
				wallet = new Wallet(valueOrDefault);
			}
			else
			{
				wallet = null;
			}
			Shared.Wallet = (Wallet?)wallet;
		}
		if (_pending == null && Shared.DropRequests.TryDequeue(out (object, CatalogEntry, PlayerView) result))
		{
			Spawn(server, result.Item1, result.Item2, result.Item3);
		}
		if (_pending != null)
		{
			Check(server, _pending);
		}
	}

	private static double? Credits(Session server)
	{
		try
		{
			if (!(Shared.Identity is IdentityId identity))
			{
				return null;
			}
			return (double)server.Get<IPerPlayerData>().GetPerPlayerData<PlayerCreditsData>(identity).Credits;
		}
		catch
		{
			return null;
		}
	}

	private static void Spawn(Session server, object bundleObj, CatalogEntry e, PlayerView view)
	{
		try
		{
			if (!(bundleObj is EntityBundle source) || !(Shared.Identity is IdentityId owner))
			{
				Fail(e, "nothing to spawn");
				return;
			}
			double? num = Credits(server);
			if (num.HasValue)
			{
				double valueOrDefault = num.GetValueOrDefault();
				if (valueOrDefault < (double)e.Price)
				{
					Fail(e, $"costs {e.Price:N0} - you have {valueOrDefault:N0}");
					return;
				}
			}
			Vector3 vector = NaturalGravity.At(server, view.Position, view.Gravity);
			bool flag = M.Len(vector) >= Tuning.Current.GravityThreshold;
			Vector3 vector2 = (flag ? M.Norm(-vector) : M.Norm(view.CameraUp));
			Vector3 vector3 = M.Norm(M.Flatten(view.CameraForward, vector2));
			Vector3D vector3D = (flag ? (view.Position + M.D(vector2 * 1500f - vector3 * 900f)) : (view.Position - M.D(view.CameraForward * 1500f)));
			List<Entity> list = SpawnAt(server, source, vector3D, Quaternion.CreateFromForwardUp(vector3.Equals(Vector3.Zero) ? M.Forward : vector3, vector2), owner);
			List<Entity> list2 = list.Where((Entity x) => x.TryGet<CubeGridComponent>() != null).ToList();
			if (list2.Count == 0)
			{
				Fail(e, "the blueprint spawned no grid");
				return;
			}
			_pending = new Pending
			{
				Entry = e,
				View = view,
				Spawned = list
			};
			Shared.DropStatus = "Preparing " + e.Title + "...";
			Log.Write($"Drop ship: spawned '{e.Title}' ({list.Count} entities, {list2.Count} grid(s)) at staging {M.Len(vector3D - view.Position):0} m away; checking it.");
		}
		catch (Exception value)
		{
			Log.Write($"Drop ship: spawning '{e.Title}' failed: {value}");
			Fail(e, "spawning failed");
		}
	}

	private static void ChargeBatteries(Pending p)
	{
		int charged = 0;
		int filled = 0;
		HashSet<string> seen = new HashSet<string>();
		foreach (Entity item in p.Spawned)
		{
			CubeGridComponent cubeGridComponent = item.TryGet<CubeGridComponent>();
			if (cubeGridComponent == null || cubeGridComponent.GridClosing)
			{
				continue;
			}
			cubeGridComponent.VisitAllBlocksWithComponent((ResourceContainerComponent rc) =>
			{
				try
				{
					ResourceTypeDefinition resourceType = rc.ResourceType;
					string text = $"{resourceType.Name} {resourceType}";
					seen.Add(resourceType.Name.ToString());
					bool flag = !resourceType.RequiresConveyors;
					bool flag2 = text.Contains("Hydrogen", StringComparison.OrdinalIgnoreCase);
					if (flag || flag2)
					{
						ref ResourceContainerComponent.ResourceContainerData writePtr = ref rc.ResourceEntity.GetWritePtr<ResourceContainerComponent.ResourceContainerData>();
						writePtr.CurrentChargeValue = writePtr.MaxCapacity;
						if (flag)
						{
							charged++;
						}
						else
						{
							filled++;
						}
					}
				}
				catch
				{
				}
			}, includeSubgrids: false);
		}
		if (p.Ticks > 40)
		{
			Log.Write($"Drop ship: '{p.Entry.Title}' powered on, {charged} batter{((charged == 1) ? "y" : "ies")} charged and {filled} hydrogen tank(s) filled to 100% (container types: {string.Join(", ", seen)}).");
		}
	}

	internal static List<Entity> SpawnAt(Session server, EntityBundle source, Vector3D position, Quaternion orientation, IdentityId owner)
	{
		EntityBundle entityBundle = source.DeepClone();
		WorldTransform transform = entityBundle.RootBuilders[0].OB<WorldTransformComponent, WorldTransformComponentObjectBuilder>().Transform;
		entityBundle.TransformInvBundle(transform);
		entityBundle.TransformBundle(new WorldTransform
		{
			Position = position,
			Orientation = orientation
		});
		Span<EntityObjectBuilder> rootBuilders = entityBundle.RootBuilders;
		for (int i = 0; i < rootBuilders.Length; i++)
		{
			EntityObjectBuilder prefab = rootBuilders[i];
			CubeGridObjectBuilder cubeGridObjectBuilder = prefab.TryGetOB<CubeGridComponent, CubeGridObjectBuilder>();
			if (cubeGridObjectBuilder != null)
			{
				cubeGridObjectBuilder.IsTurnedOn = true;
			}
			GridPhysicsObjectBuilder gridPhysicsObjectBuilder = prefab.TryGetOB<GridPhysicsComponent, GridPhysicsObjectBuilder>();
			if (gridPhysicsObjectBuilder != null)
			{
				gridPhysicsObjectBuilder.MotionType = BodyArgs.Motion.Dynamic;
				gridPhysicsObjectBuilder.LinearVelocity = default;
				gridPhysicsObjectBuilder.AngularVelocity = default;
			}
		}
		foreach (EntityObjectBuilder builder in entityBundle.Builders)
		{
			OwnershipObjectBuilder ownershipObjectBuilder = builder.TryGetOB<OwnershipComponent, OwnershipObjectBuilder>();
			if (ownershipObjectBuilder != null)
			{
				ownershipObjectBuilder.Owner = owner;
			}
		}
		PCUSessionComponent pCUSessionComponent = server.SessionComponents.TryGet<PCUSessionComponent>();
		int? num = null;
		bool flag = server.SessionComponents.TryGet<IdentitiesSessionComponent>()?.IsNPC(owner) ?? false;
		if (pCUSessionComponent != null && !flag && !owner.Equals(default))
		{
			num = pCUSessionComponent.MaxPerPlayerPCU;
			if (pCUSessionComponent.GetPCU(owner) + 100000 > num)
			{
				pCUSessionComponent.MaxPerPlayerPCU = 536870911;
			}
			else
			{
				num = null;
			}
		}
		List<Entity> list;
		try
		{
			list = server.Get<IEntitySpawner>().SpawnBundle(new GameEntitySerializer.BundleInitArgs
			{
				Bundle = entityBundle
			}).ToList();
		}
		catch (Exception value)
		{
			Log.Write($"Spawn failed: {value} | player PCU {pCUSessionComponent?.GetPCU(owner)} / cap {num ?? pCUSessionComponent?.MaxPerPlayerPCU}.");
			throw;
		}
		finally
		{
			if (num.HasValue)
			{
				int valueOrDefault = num.GetValueOrDefault();
				if (pCUSessionComponent != null)
				{
					pCUSessionComponent.MaxPerPlayerPCU = valueOrDefault;
				}
			}
		}
		foreach (Entity item in list)
		{
			OwnershipComponent ownershipComponent = item.TryGet<OwnershipComponent>();
			if (ownershipComponent != null)
			{
				ownershipComponent.Owner = owner;
			}
		}
		return list;
	}

	internal static async Task<EntityBundle?> LoadBundleAsync(IBlueprints blueprints, string folder)
	{
		Blueprint blueprint = await blueprints.TryLoadAsync(new BlueprintId(StringId.Get(folder)), Lifetime);
		if (blueprint == null)
		{
			return null;
		}
		return (await blueprint.TryLoadGridAsync(Lifetime))?.Bundle;
	}

	private static void Check(Session server, Pending p)
	{
		p.Ticks++;
		foreach (Entity item in p.Spawned)
		{
			CubeGridComponent cubeGridComponent = item.TryGet<CubeGridComponent>();
			if (cubeGridComponent != null && !cubeGridComponent.GridClosing)
			{
				DEntityContext data = item.Data;
				if (data.Has<RigidBodyData>())
				{
					data = item.Data;
					ref RigidBodyData writePtr = ref data.GetWritePtr<RigidBodyData>();
					writePtr.LinearVelocity = Vector3.Zero;
					writePtr.AngularVelocity = Vector3.Zero;
				}
			}
		}
		if (p.Ticks == 5 || p.Ticks == 44)
		{
			ChargeBatteries(p);
		}
		if (p.Ticks < 45)
		{
			return;
		}
		_pending = null;
		Shared.DropStatus = null;
		PlayerView view = Shared.View ?? p.View;
		ShipScan.Scan(server, view, null);
		ShipInfo shipInfo = ShipScan.Known.Values.FirstOrDefault((ShipInfo i) => i.Grids.Any((Entity g) => p.Spawned.Contains(g)));
		if (shipInfo == null || !shipInfo.Verdict.Ok)
		{
			string text = shipInfo?.Verdict.Reason ?? "it didn't come up as your ship";
			foreach (Entity item2 in p.Spawned)
			{
				if (item2.GetTopLevelParent() == null || item2.GetTopLevelParent() == item2)
				{
					server.MarkEntityForClose(item2);
				}
			}
			Shared.Toast(p.Entry.Title + " can't be delivered here: " + text + " - not charged");
			Log.Write($"Drop ship: '{p.Entry.Title}' refused after the check: {text}. Removed, not charged.");
			return;
		}
		if (Shared.Identity is IdentityId identity)
		{
			try
			{
				server.Get<IPerPlayerData>().GetPerPlayerData<PlayerCreditsData>(identity).ModifyCredits(-p.Entry.Price);
			}
			catch (Exception ex)
			{
				Log.Write("Drop ship: charging failed (" + ex.Message + "); delivering anyway.");
			}
		}
		double? num = Credits(server);
		object wallet;
		if (num.HasValue)
		{
			double valueOrDefault = num.GetValueOrDefault();
			wallet = new Wallet(valueOrDefault);
		}
		else
		{
			wallet = null;
		}
		Shared.Wallet = (Wallet?)wallet;
		Log.Write($"Drop ship: '{p.Entry.Title}' passed ({shipInfo.Verdict.Reason}); charged {p.Entry.Price}. Delivering.");
		Shared.Toast($"Bought {p.Entry.Title} for {p.Entry.Price:N0}");
		RecallFlight.Begin(shipInfo.Root, view);
	}
}
