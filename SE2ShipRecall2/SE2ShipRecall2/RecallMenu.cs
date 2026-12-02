using System;
using System.Collections.Generic;
using System.Linq;
using System.Runtime.InteropServices;
using System.Threading;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.ApplicationLifetimes;
using Avalonia.Controls.Primitives;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Media.Imaging;
using Avalonia.Platform;
using Avalonia.Threading;
using SE2Core;

namespace SE2ShipRecall2;

internal static class RecallMenu
{
	private static Timer? _timer;

	private static string _keyLabel = "";

	private static Func<int> _selected = () => 0;

	private static string _catalogKeyLabel = "";

	private static Func<int> _catalogSelected = () => 0;

	private static readonly Dictionary<CatalogEntry, WriteableBitmap?> Thumbs = new Dictionary<CatalogEntry, WriteableBitmap>();

	private static Border? _menu;

	private static Border? _status;

	private static StackPanel? _rows;

	private static TextBlock? _statusText;

	private static string? _menuKey;

	private static string? _statusKey;

	private static readonly List<(string Text, DateTime Until)> Toasts = new List<(string, DateTime)>();

	private static IBrush? _panelBg;

	private static IBrush? _selBg;

	private static IBrush? _white;

	private static IBrush? _dim;

	private static IBrush? _green;

	private static IBrush? _amber;

	private static IBrush? _cyan;

	public static void Start(string keyLabel, Func<int> selected, string catalogKeyLabel, Func<int> catalogSelected)
	{
		_keyLabel = keyLabel;
		_selected = selected;
		_catalogKeyLabel = catalogKeyLabel;
		_catalogSelected = catalogSelected;
		if (_timer == null)
		{
			_timer = new Timer((object? _) =>
			{
				// Dispatcher.UIThread binds on first touch; before the game sets up Avalonia that steals the UI thread and the menu stays black.
				if (Application.Current != null)
				{
					Dispatcher.UIThread.Post(Refresh);
				}
			}, null, 500, 100);
		}
	}

	private static void Refresh()
	{
		try
		{
			if (EnsureAttached())
			{
				RefreshMenu();
				RefreshStatus();
			}
		}
		catch (Exception ex)
		{
			Log.Write("Menu draw failed: " + ex.Message);
		}
	}

	private static void RefreshMenu()
	{
		if (Shared.CatalogOpen)
		{
			RefreshCatalog();
			return;
		}
		bool menuOpen = Shared.MenuOpen;
		IReadOnlyList<ShipRow> ships = Shared.Ships;
		int num = Math.Clamp(_selected(), 0, ships.Count);
		bool skyCrane = Tuning.Current.SkyCrane;
		string text = ((!menuOpen) ? "" : ($"{Shared.ShipsScanned}|{num}|{skyCrane}|" + string.Join(";", ships.Select((ShipRow s) => $"{s.Name}|{s.Distance:0}|{s.Ok}|{s.Status}"))));
		if (text == _menuKey)
		{
			return;
		}
		_menuKey = text;
		_menu.IsVisible = menuOpen;
		if (!menuOpen)
		{
			return;
		}
		_rows.Children.Clear();
		_rows.Children.Add(new TextBlock
		{
			Text = "RECALL SHIP",
			FontSize = 20.0,
			FontWeight = FontWeight.Bold,
			Foreground = _cyan,
			Margin = new Thickness(0.0, 0.0, 0.0, 6.0)
		});
		if (!Shared.ShipsScanned)
		{
			_rows.Children.Add(Line("Scanning...", _dim, 15.0));
		}
		else if (ships.Count == 0)
		{
			_rows.Children.Add(Line("You don't own any ships", _dim, 15.0));
		}
		for (int num2 = 0; num2 < ships.Count; num2++)
		{
			ShipRow shipRow = ships[num2];
			TextBlock item = new TextBlock
			{
				Text = shipRow.Name,
				FontSize = 17.0,
				FontWeight = FontWeight.DemiBold,
				Foreground = (shipRow.Ok ? _white : _dim),
				TextTrimming = TextTrimming.CharacterEllipsis,
				MaxWidth = 300.0
			};
			TextBlock textBlock = new TextBlock
			{
				Text = ((shipRow.Distance >= 1000.0) ? $"{shipRow.Distance / 1000.0:0.0} km" : $"{shipRow.Distance:0} m"),
				FontSize = 15.0,
				Foreground = _dim,
				HorizontalAlignment = HorizontalAlignment.Right
			};
			Grid grid = new Grid
			{
				ColumnDefinitions = new ColumnDefinitions("*,Auto")
			};
			grid.Children.Add(item);
			Grid.SetColumn(textBlock, 1);
			grid.Children.Add(textBlock);
			StackPanel stackPanel = new StackPanel
			{
				Spacing = 1.0
			};
			stackPanel.Children.Add(grid);
			stackPanel.Children.Add(Line(shipRow.Status, shipRow.Ok ? _green : _amber, 13.0));
			Controls children = _rows.Children;
			Border border = new Border
			{
				Child = stackPanel
			};
			IBrush? background;
			if (num2 != num)
			{
				IBrush transparent = Brushes.Transparent;
				background = transparent;
			}
			else
			{
				background = _selBg;
			}
			border.Background = background;
			IBrush? borderBrush;
			if (num2 != num)
			{
				IBrush transparent = Brushes.Transparent;
				borderBrush = transparent;
			}
			else
			{
				borderBrush = _cyan;
			}
			border.BorderBrush = borderBrush;
			border.BorderThickness = new Thickness(2.0, 0.0, 0.0, 0.0);
			border.Padding = new Thickness(10.0, 5.0);
			border.CornerRadius = new CornerRadius(2.0);
			children.Add(border);
		}
		Grid grid2 = new Grid
		{
			ColumnDefinitions = new ColumnDefinitions("*,Auto")
		};
		grid2.Children.Add(new TextBlock
		{
			Text = "Sky crane for rovers",
			FontSize = 15.0,
			Foreground = _white
		});
		TextBlock textBlock2 = new TextBlock
		{
			Text = (skyCrane ? "ON" : "OFF"),
			FontSize = 15.0,
			FontWeight = FontWeight.Bold,
			Foreground = (skyCrane ? _green : _amber)
		};
		Grid.SetColumn(textBlock2, 1);
		grid2.Children.Add(textBlock2);
		Controls children2 = _rows.Children;
		Border border2 = new Border
		{
			Child = grid2
		};
		IBrush? background2;
		if (num != ships.Count)
		{
			IBrush transparent = Brushes.Transparent;
			background2 = transparent;
		}
		else
		{
			background2 = _selBg;
		}
		border2.Background = background2;
		IBrush? borderBrush2;
		if (num != ships.Count)
		{
			IBrush transparent = Brushes.Transparent;
			borderBrush2 = transparent;
		}
		else
		{
			borderBrush2 = _cyan;
		}
		border2.BorderBrush = borderBrush2;
		border2.BorderThickness = new Thickness(2.0, 0.0, 0.0, 0.0);
		border2.Padding = new Thickness(10.0, 5.0);
		border2.CornerRadius = new CornerRadius(2.0);
		border2.Margin = new Thickness(0.0, 6.0, 0.0, 0.0);
		children2.Add(border2);
		_rows.Children.Add(Line("Wheel  select     LMB  recall / toggle     RMB / " + _keyLabel + "  close", _dim, 13.0, new Thickness(0.0, 8.0, 0.0, 0.0)));
	}

	private static TextBlock Line(string text, IBrush brush, double size, Thickness? margin = null)
	{
		return new TextBlock
		{
			Text = text,
			FontSize = size,
			Foreground = brush,
			TextWrapping = TextWrapping.Wrap,
			MaxWidth = 380.0,
			Margin = margin.GetValueOrDefault()
		};
	}

	private static void RefreshCatalog()
	{
		IReadOnlyList<CatalogEntry> entries = Catalog.Entries;
		int num = Math.Clamp(_catalogSelected(), 0, Math.Max(0, entries.Count - 1));
		Wallet wallet = Shared.Wallet;
		string text = $"CAT|{num}|{wallet?.Credits:0}|{entries.Count}";
		if (text == _menuKey)
		{
			return;
		}
		_menuKey = text;
		_menu.IsVisible = true;
		_rows.Children.Clear();
		Grid grid = new Grid
		{
			ColumnDefinitions = new ColumnDefinitions("*,Auto"),
			Margin = new Thickness(0.0, 0.0, 0.0, 6.0)
		};
		grid.Children.Add(new TextBlock
		{
			Text = "DROP SHIP",
			FontSize = 20.0,
			FontWeight = FontWeight.Bold,
			Foreground = _cyan
		});
		TextBlock textBlock = new TextBlock
		{
			Text = ((wallet == null) ? "credits ..." : $"{wallet.Credits:N0} credits"),
			FontSize = 15.0,
			Foreground = _white,
			VerticalAlignment = VerticalAlignment.Center
		};
		Grid.SetColumn(textBlock, 1);
		grid.Children.Add(textBlock);
		_rows.Children.Add(grid);
		if (entries.Count == 0)
		{
			_rows.Children.Add(Line("No ships in ShipRecall.catalog.json", _dim, 15.0));
		}
		for (int i = 0; i < entries.Count; i++)
		{
			CatalogEntry catalogEntry = entries[i];
			bool flag = wallet == null || wallet.Credits >= (double)catalogEntry.Price;
			StackPanel stackPanel = new StackPanel
			{
				Spacing = 1.0,
				VerticalAlignment = VerticalAlignment.Center
			};
			stackPanel.Children.Add(new TextBlock
			{
				Text = catalogEntry.Title,
				FontSize = 17.0,
				FontWeight = FontWeight.DemiBold,
				Foreground = (catalogEntry.Found ? _white : _dim),
				TextTrimming = TextTrimming.CharacterEllipsis,
				MaxWidth = 280.0
			});
			stackPanel.Children.Add(Line(catalogEntry.Found ? $"{catalogEntry.Blocks:N0} blocks   {catalogEntry.Pcu:N0} PCU" : "blueprint not found", _dim, 13.0));
			stackPanel.Children.Add(Line($"{catalogEntry.Price:N0} credits", flag ? _green : _amber, 15.0));
			Grid grid2 = new Grid
			{
				ColumnDefinitions = new ColumnDefinitions("Auto,*")
			};
			WriteableBitmap writeableBitmap = Thumb(catalogEntry);
			Border item = new Border
			{
				Width = 72.0,
				Height = 72.0,
				Margin = new Thickness(0.0, 0.0, 12.0, 0.0),
				Background = new SolidColorBrush(Color.FromRgb(20, 26, 32)),
				CornerRadius = new CornerRadius(3.0),
				Child = ((writeableBitmap == null) ? null : new Image
				{
					Source = writeableBitmap,
					Width = 72.0,
					Height = 72.0,
					Stretch = Stretch.UniformToFill
				})
			};
			grid2.Children.Add(item);
			Grid.SetColumn(stackPanel, 1);
			grid2.Children.Add(stackPanel);
			Controls children = _rows.Children;
			Border border = new Border
			{
				Child = grid2
			};
			IBrush? background;
			if (i != num)
			{
				IBrush transparent = Brushes.Transparent;
				background = transparent;
			}
			else
			{
				background = _selBg;
			}
			border.Background = background;
			IBrush? borderBrush;
			if (i != num)
			{
				IBrush transparent = Brushes.Transparent;
				borderBrush = transparent;
			}
			else
			{
				borderBrush = _cyan;
			}
			border.BorderBrush = borderBrush;
			border.BorderThickness = new Thickness(2.0, 0.0, 0.0, 0.0);
			border.Padding = new Thickness(8.0, 5.0);
			border.CornerRadius = new CornerRadius(2.0);
			children.Add(border);
		}
		_rows.Children.Add(Line("Wheel  select     LMB  buy and deliver     RMB / " + _catalogKeyLabel + "  close", _dim, 13.0, new Thickness(0.0, 8.0, 0.0, 0.0)));
		_rows.Children.Add(Line("Checked like a recall before you pay: if it can't reach you here, it isn't charged.", _dim, 12.0));
	}

	private static WriteableBitmap? Thumb(CatalogEntry e)
	{
		if (Thumbs.TryGetValue(e, out WriteableBitmap value))
		{
			return value;
		}
		WriteableBitmap writeableBitmap = null;
		try
		{
			if (e.Thumb != null && e.ThumbW > 0 && e.ThumbH > 0)
			{
				writeableBitmap = new WriteableBitmap(new PixelSize(e.ThumbW, e.ThumbH), new Vector(96.0, 96.0), PixelFormat.Bgra8888, AlphaFormat.Opaque);
				using ILockedFramebuffer lockedFramebuffer = writeableBitmap.Lock();
				Marshal.Copy(e.Thumb, 0, lockedFramebuffer.Address, e.ThumbW * e.ThumbH * 4);
			}
		}
		catch (Exception ex)
		{
			Log.Write("Catalog thumbnail for '" + e.Title + "' failed: " + ex.Message);
			writeableBitmap = null;
		}
		Thumbs[e] = writeableBitmap;
		return writeableBitmap;
	}

	private static void RefreshStatus()
	{
		DateTime now = DateTime.UtcNow;
		string result;
		while (Shared.Toasts.TryDequeue(out result))
		{
			Toasts.Add((result, now.AddSeconds(4.0)));
		}
		Toasts.RemoveAll(((string Text, DateTime Until) t) => t.Until < now);
		if (Toasts.Count > 3)
		{
			Toasts.RemoveRange(0, Toasts.Count - 3);
		}
		RecallStatus status = Shared.Status;
		List<string> list = new List<string>();
		if (status.Phase == RecallPhase.Inbound)
		{
			list.Add($"{status.Ship} inbound   {status.Distance:0} m");
		}
		else if (status.Phase == RecallPhase.Hovering)
		{
			list.Add(status.Ship + " hovering - climb aboard");
		}
		else if (status.Phase == RecallPhase.Landing)
		{
			list.Add($"{status.Ship} landing   {status.Distance:0} m");
		}
		string dropStatus = Shared.DropStatus;
		if (dropStatus != null)
		{
			list.Add(dropStatus);
		}
		list.AddRange(Toasts.Select(((string Text, DateTime Until) t) => t.Text));
		string text = string.Join("\n", list);
		if (!(text == _statusKey))
		{
			_statusKey = text;
			_status.IsVisible = list.Count > 0;
			_statusText.Text = text;
		}
	}

	private static bool EnsureAttached()
	{
		if (_menu?.Parent != null && _status?.Parent != null)
		{
			return true;
		}
		Window top = (Application.Current?.ApplicationLifetime as IClassicDesktopStyleApplicationLifetime)?.MainWindow;
		if (top == null)
		{
			return false;
		}
		OverlayLayer overlayLayer = OverlayLayer.GetOverlayLayer(top);
		if (overlayLayer == null)
		{
			return false;
		}
		if (_panelBg == null)
		{
			_panelBg = new SolidColorBrush(Color.FromArgb(200, 8, 14, 20));
		}
		if (_selBg == null)
		{
			_selBg = new SolidColorBrush(Color.FromArgb(90, 60, 200, 230));
		}
		if (_white == null)
		{
			_white = new SolidColorBrush(Color.FromRgb(235, 240, 245));
		}
		if (_dim == null)
		{
			_dim = new SolidColorBrush(Color.FromRgb(130, 140, 150));
		}
		if (_green == null)
		{
			_green = new SolidColorBrush(Color.FromRgb(110, 230, 140));
		}
		if (_amber == null)
		{
			_amber = new SolidColorBrush(Color.FromRgb(byte.MaxValue, 175, 70));
		}
		if (_cyan == null)
		{
			_cyan = new SolidColorBrush(Color.FromRgb(80, 210, 240));
		}
		_rows = new StackPanel
		{
			Spacing = 3.0
		};
		_menu = new Border
		{
			Child = _rows,
			Background = _panelBg,
			Padding = new Thickness(16.0, 12.0),
			CornerRadius = new CornerRadius(4.0),
			Width = 470.0,
			IsHitTestVisible = false,
			IsVisible = false
		};
		_statusText = new TextBlock
		{
			FontSize = 18.0,
			Foreground = _white,
			TextAlignment = TextAlignment.Center
		};
		_status = new Border
		{
			Child = _statusText,
			Background = new SolidColorBrush(Color.FromArgb(150, 0, 0, 0)),
			Padding = new Thickness(14.0, 6.0),
			CornerRadius = new CornerRadius(4.0),
			IsHitTestVisible = false,
			IsVisible = false
		};
		Border menu = _menu;
		Border status = _status;
		overlayLayer.Children.Add(menu);
		overlayLayer.Children.Add(status);
		_menuKey = (_statusKey = null);
		menu.LayoutUpdated += (object? _, EventArgs _) =>
		{
			Place();
		};
		status.LayoutUpdated += (object? _, EventArgs _) =>
		{
			Place();
		};
		Place();
		Log.Write("Recall overlay attached.");
		return true;
		void Place()
		{
			double width = top.Bounds.Width;
			double height = top.Bounds.Height;
			double num = Math.Round(width * 0.62);
			double num2 = Math.Round(Math.Max(20.0, (height - menu.Bounds.Height) / 2.0));
			if (Canvas.GetLeft(menu) != num)
			{
				Canvas.SetLeft(menu, num);
			}
			if (Canvas.GetTop(menu) != num2)
			{
				Canvas.SetTop(menu, num2);
			}
			double num3 = Math.Round(Math.Max(0.0, (width - status.Bounds.Width) / 2.0));
			double num4 = Math.Round(height * 0.7);
			if (Canvas.GetLeft(status) != num3)
			{
				Canvas.SetLeft(status, num3);
			}
			if (Canvas.GetTop(status) != num4)
			{
				Canvas.SetTop(status, num4);
			}
		}
	}
}
