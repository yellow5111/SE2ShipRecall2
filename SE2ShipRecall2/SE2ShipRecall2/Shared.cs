using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using Keen.VRage.Library.Mathematics;

namespace SE2ShipRecall2;

internal static class Shared
{
	public static volatile PlayerView? View;

	public static volatile bool MenuOpen;

	public static volatile object? Identity;

	public static readonly ConcurrentQueue<(object Handle, PlayerView View)> Requests = new ConcurrentQueue<(object, PlayerView)>();

	public static volatile IReadOnlyList<ShipRow> Ships = Array.Empty<ShipRow>();

	public static volatile bool ShipsScanned;

	public static volatile RecallStatus Status = RecallStatus.Idle;

	public static readonly ConcurrentQueue<string> Toasts = new ConcurrentQueue<string>();

	public static volatile ShipFx? Fx;

	public static volatile bool CatalogOpen;

	public static volatile Wallet? Wallet;

	public static volatile string? DropStatus;

	public static readonly ConcurrentQueue<(object Bundle, CatalogEntry Entry, PlayerView View)> DropRequests = new ConcurrentQueue<(object, CatalogEntry, PlayerView)>();

	public static volatile ArrivalMarker? Arrival;

	public static readonly ConcurrentQueue<Vector3D> Beeps = new ConcurrentQueue<Vector3D>();

	public static void Toast(string text)
	{
		Toasts.Enqueue(text);
	}
}
