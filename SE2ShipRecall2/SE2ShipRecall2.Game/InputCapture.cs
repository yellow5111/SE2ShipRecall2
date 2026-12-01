using System;
using System.Collections.Generic;
using System.IO;
using System.Text.Json;
using Keen.VRage.Core;
using Keen.VRage.Core.Input;
using Keen.VRage.Core.Platform;
using Keen.VRage.DCS.Components;
using Keen.VRage.Input;
using Keen.VRage.Input.EngineComponents;
using Keen.VRage.Library.Utils;
using SE2Core;
using SE2PluginHub.Shared;

namespace SE2ShipRecall2.Game;

internal static class InputCapture
{
	private static readonly DigitalInput MenuKey = HubKeys.Get("menu", "Keyboard::Numpad1");

	private static readonly DigitalInput CatalogKey = HubKeys.Get("catalog", "Keyboard::Numpad2");

	private static readonly HashSet<Guid> MouseActions = new HashSet<Guid>
	{
		new Guid("7dff0428-9066-423e-abb6-0561ffe02ce1"),
		new Guid("f1789abd-986b-464a-9c2a-7ebd13c53c25"),
		new Guid("ba689cc1-83f3-4473-aef6-882607dd3467"),
		new Guid("d7e89256-139e-4394-ba9f-094829416245")
	};

	private static bool _subscribed;

	private static bool _keyWas;

	private static bool _catKeyWas;

	private static bool _lmbWas;

	private static bool _rmbWas;

	private static IPlatformWindow? _window;

	public static volatile int Selected;

	public static volatile int CatalogSelected;

	public static string CatalogKeyLabel => HubKeys.Label("catalog", "Keyboard::Numpad2");

	public static string MenuKeyLabel => HubKeys.Label("menu", "Keyboard::Numpad1");

	internal static void DeclareSwallow(Feature f)
	{
		f.Prefix(typeof(InputContext), "Dispatch", typeof(InputCapture), "DispatchPrefix");
	}

	public static void LoadBindings()
	{
		try
		{
			_003C_003Ey__InlineArray8<string> buffer = default;
			buffer[0] = AppContext.BaseDirectory;
			buffer[1] = "..";
			buffer[2] = "GameData";
			buffer[3] = "Vanilla";
			buffer[4] = "Content";
			buffer[5] = "MainMenuData";
			buffer[6] = "Input";
			buffer[7] = "ActionControlMapping.def";
			using JsonDocument jsonDocument = JsonDocument.Parse(File.ReadAllText(Path.GetFullPath(Path.Combine(buffer))));
			foreach (JsonProperty item in jsonDocument.RootElement.GetProperty("$Value").GetProperty("ControlsPerAction").EnumerateObject())
			{
				string rawText = item.Value.GetRawText();
				if (Guid.TryParse(item.Name, out var result) && (rawText.Contains("Mouse::Left") || rawText.Contains("Mouse::Right") || rawText.Contains("Mouse::Middle") || rawText.Contains("Mouse::VerticalWheel")))
				{
					MouseActions.Add(result);
				}
			}
			Log.Write($"Input: {MouseActions.Count} mouse actions are swallowed while the menu is open.");
		}
		catch (Exception ex)
		{
			Log.Write("Could not read ActionControlMapping.def (" + ex.Message + "); using the built-in tool action list.");
		}
	}

	public static void EnsureSubscribed()
	{
		if (_subscribed)
		{
			return;
		}
		Entity engine = Singleton<VRageCore>.Instance.Engine;
		InputEngineComponent inputEngineComponent = engine?.TryGet<InputEngineComponent>();
		if (inputEngineComponent != null)
		{
			inputEngineComponent.DeviceManager.OnBeforeProcessInput += OnInput;
			try
			{
				_window = engine.Single<IPlatformWindows>().Window;
			}
			catch (Exception ex)
			{
				Log.Write("No platform window (" + ex.Message + "); focus check off.");
			}
			_subscribed = true;
			Log.Write("Input polling attached (" + MenuKeyLabel + " opens the recall menu).");
		}
	}

	private static void OnInput(InputDeviceManager dm)
	{
		Hooks.Menu.Run(() =>
		{
			IInputDevice keyboard = dm.Keyboard;
			IInputDevice mouse = dm.Mouse;
			if (keyboard != null && mouse != null)
			{
				bool flag = _window == null || (_window.IsActive && !_window.ShowCursor);
				bool flag2 = LocalPlayer.Character != null;
				if ((Shared.MenuOpen || Shared.CatalogOpen) && SE2PrototypePack.ModeLock.HeldByOther("recall"))
				{
					Close();
					CloseCatalog();
				}
				if (!Shared.MenuOpen && !Shared.CatalogOpen)
				{
					SE2PrototypePack.ModeLock.Release("recall");
				}
				bool digitalState = keyboard.GetDigitalState(MenuKey);
				if ((digitalState && !_keyWas) & flag)
				{
					if (Shared.MenuOpen)
					{
						Close();
					}
					else if (!flag2)
					{
						Shared.Toast("Ship recall works on foot");
					}
					else
					{
						Open();
					}
				}
				_keyWas = digitalState;
				bool digitalState2 = keyboard.GetDigitalState(CatalogKey);
				if ((digitalState2 && !_catKeyWas) & flag)
				{
					if (Shared.CatalogOpen)
					{
						CloseCatalog();
					}
					else if (!flag2)
					{
						Shared.Toast("The drop ship catalog works on foot");
					}
					else
					{
						if (Shared.MenuOpen)
						{
							Close();
						}
						CatalogSelected = Math.Clamp(CatalogSelected, 0, Math.Max(0, Catalog.Entries.Count - 1));
						Shared.CatalogOpen = true;
						SE2PrototypePack.ModeLock.Take("recall");
						Log.Write("Drop ship catalog opened.");
					}
				}
				_catKeyWas = digitalState2;
				bool digitalState3 = mouse.GetDigitalState(MouseInputs.Left);
				bool digitalState4 = mouse.GetDigitalState(MouseInputs.Right);
				if (Shared.CatalogOpen)
				{
					if (!flag2 || !flag)
					{
						CloseCatalog();
					}
					else
					{
						float analogState = mouse.GetAnalogState(MouseInputs.VerticalWheel);
						int count = Catalog.Entries.Count;
						if (analogState != 0f && count > 0)
						{
							CatalogSelected = Math.Clamp(CatalogSelected + ((!(analogState > 0f)) ? 1 : (-1)), 0, count - 1);
						}
						if (digitalState3 && !_lmbWas && count > 0)
						{
							CatalogEntry e = Catalog.Entries[Math.Clamp(CatalogSelected, 0, count - 1)];
							CloseCatalog();
							DropShip.Purchase(e);
						}
						else if (digitalState4 && !_rmbWas)
						{
							CloseCatalog();
						}
					}
				}
				else if (Shared.MenuOpen)
				{
					if (!flag2 || !flag)
					{
						Close();
					}
					else
					{
						float analogState2 = mouse.GetAnalogState(MouseInputs.VerticalWheel);
						int num = Shared.Ships.Count + 1;
						if (analogState2 != 0f && num > 0)
						{
							Selected = Math.Clamp(Selected + ((!(analogState2 > 0f)) ? 1 : (-1)), 0, num - 1);
						}
						if (digitalState3 && !_lmbWas)
						{
							Confirm();
						}
						if (digitalState4 && !_rmbWas)
						{
							Close();
						}
					}
				}
				_lmbWas = digitalState3;
				_rmbWas = digitalState4;
			}
		});
	}

	private static void Open()
	{
		Selected = 0;
		Shared.ShipsScanned = false;
		Shared.MenuOpen = true;
		SE2PrototypePack.ModeLock.Take("recall");
		Log.Write("Recall menu opened.");
	}

	private static void CloseCatalog()
	{
		Shared.CatalogOpen = false;
		Log.Write("Drop ship catalog closed.");
	}

	private static void Close()
	{
		Shared.MenuOpen = false;
		Log.Write("Recall menu closed.");
	}

	private static void Confirm()
	{
		IReadOnlyList<ShipRow> ships = Shared.Ships;
		if (Selected >= ships.Count)
		{
			Tuning.Current.SkyCrane = !Tuning.Current.SkyCrane;
			Tuning.Save();
			Shared.Toast("Sky crane for rovers: " + (Tuning.Current.SkyCrane ? "ON" : "OFF - rovers drive in"));
			Log.Write("Sky crane toggled " + (Tuning.Current.SkyCrane ? "on" : "off") + " from the menu.");
		}
		else
		{
			if (ships.Count == 0)
			{
				return;
			}
			ShipRow shipRow = ships[Math.Clamp(Selected, 0, ships.Count - 1)];
			if (!shipRow.Ok)
			{
				Shared.Toast(shipRow.Name + ": " + shipRow.Status);
				return;
			}
			PlayerView view = Shared.View;
			if (!(view == null))
			{
				Shared.Requests.Enqueue((shipRow.Handle, view));
				Log.Write($"Recall requested: '{shipRow.Name}' ({shipRow.Distance:0} m away).");
				Close();
			}
		}
	}

	private static bool DispatchPrefix(InputActionDefinition action, ControlActivation activation)
	{
		if ((!Shared.MenuOpen && !Shared.CatalogOpen) || activation == ControlActivation.End || activation == ControlActivation.Cancel)
		{
			return true;
		}
		try
		{
			if (MouseActions.Contains(action.Guid))
			{
				return false;
			}
		}
		catch
		{
		}
		return true;
	}
}
