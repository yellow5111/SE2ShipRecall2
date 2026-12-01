using System;
using System.IO;
using System.Threading;
using System.Threading.Tasks;
using Keen.Game2.Client.GameSystems.Blueprints;
using Keen.VRage.Core.Game.Systems;
using SE2Core;

namespace SE2ShipRecall2.Game;

internal static class CraneBlueprint
{
	private static object? _bundle;

	private static volatile bool _loading;

	private static string? _loadedFolder;

	public static object? Bundle => Volatile.Read(in _bundle);

	public static object? Take()
	{
		return Interlocked.Exchange(ref _bundle, null);
	}

	public static void Preload()
	{
		Tuning current = Tuning.Current;
		if (current.SkyCrane && !_loading && Sessions.Client != null && (Bundle == null || !(_loadedFolder == current.SkyCraneBlueprint)) && Directory.Exists(Path.Combine(Catalog.BlueprintRoot, current.SkyCraneBlueprint)))
		{
			IBlueprints blueprints = DropShip.FindBlueprints();
			if (blueprints != null)
			{
				_loading = true;
				string skyCraneBlueprint = current.SkyCraneBlueprint;
				Load(blueprints, skyCraneBlueprint);
			}
		}
	}

	private static async Task Load(IBlueprints blueprints, string folder)
	{
		try
		{
			EntityBundle entityBundle = await DropShip.LoadBundleAsync(blueprints, folder);
			Volatile.Write(ref _bundle, entityBundle);
			_loadedFolder = folder;
			Log.Write((entityBundle != null) ? ("Sky crane blueprint '" + folder + "' loaded.") : ("Sky crane blueprint '" + folder + "' couldn't be loaded."));
		}
		catch (Exception ex)
		{
			Log.Write("Sky crane blueprint load failed: " + ex.Message);
			_loadedFolder = folder;
		}
		finally
		{
			_loading = false;
		}
	}
}
