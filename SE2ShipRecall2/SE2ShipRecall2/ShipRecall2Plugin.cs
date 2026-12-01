using System;
using System.IO;
using System.Threading;
using HarmonyLib;
using Keen.VRage.Core;
using Keen.VRage.Core.Plugins;
using Keen.VRage.Library.Utils;
using SE2Core;
using SE2ShipRecall2.Game;

namespace SE2ShipRecall2;

public class ShipRecall2Plugin : IPlugin, IDisposable
{
	private readonly Timer _timer;

	private bool _installed;

	private int _tickQueued;

	private volatile bool _disposed;

	public ShipRecall2Plugin(PluginHost host)
	{
		Log.Init("ShipRecall2");
		Log.Write("Plugin loaded.");
		_timer = new Timer((object? _) =>
		{
			Pump();
		}, null, TimeSpan.FromSeconds(2L), TimeSpan.FromSeconds(1L));
	}

	private void Pump()
	{
		try
		{
			if (!_disposed && ManualSingleton<VRageCore>.HasValue)
			{
				if (!_installed)
				{
					_installed = true;
					string directoryName = Path.GetDirectoryName(typeof(ShipRecall2Plugin).Assembly.Location);
					try
					{
						Tuning.Init(directoryName);
					}
					catch (Exception ex)
					{
						Log.Write("Tuning init failed: " + ex.Message);
					}
					InputCapture.LoadBindings();
					try
					{
						Catalog.InstallBundledBlueprints(directoryName);
					}
					catch (Exception ex2)
					{
						Log.Write("Blueprint install failed: " + ex2.Message);
					}
					try
					{
						Catalog.Load(directoryName);
					}
					catch (Exception ex3)
					{
						Log.Write("Catalog load failed: " + ex3.Message);
					}
					try
					{
						Feature.InstallAll(new Harmony("se2.ShipRecall2".ToLowerInvariant()));
					}
					catch (Exception value)
					{
						Log.Write($"Install failed: {value}");
					}
				}
				if (Interlocked.CompareExchange(ref _tickQueued, 1, 0) == 0)
				{
					Singleton<VRageCore>.Instance.UpdateQueue.Enqueue(() =>
					{
						Interlocked.Exchange(ref _tickQueued, 0);
						if (!_disposed)
						{
							try
							{
								Sessions.Refresh();
							}
							catch (Exception ex5)
							{
								Log.Write("Session refresh failed: " + ex5.Message);
							}
							Hooks.Tick();
						}
					});
				}
			}
		}
		catch (Exception ex4)
		{
			Log.Write("Pump error: " + ex4.Message);
		}
		Log.Flush();
	}

	public void Dispose()
	{
		_disposed = true;
		_timer.Dispose();
		Log.Close();
	}
}
