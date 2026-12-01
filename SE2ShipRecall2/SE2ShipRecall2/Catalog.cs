using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.Json;
using SE2Core;

namespace SE2ShipRecall2;

internal static class Catalog
{
	private sealed class FileModel
	{
		public List<CatalogEntry> Ships { get; set; } = new List<CatalogEntry>();
	}

	private static readonly (string Folder, int Price)[] Defaults = new (string, int)[3]
	{
		("Grasshopper 2", 150),
		("AREV-E6 2", 400),
		("Aquila", 1000)
	};

	public static IReadOnlyList<CatalogEntry> Entries { get; private set; } = Array.Empty<CatalogEntry>();

	public static string BlueprintRoot => Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "SpaceEngineers2", "AppData", "Blueprints");

	public static void InstallBundledBlueprints(string folder)
	{
		string path = Path.Combine(folder, "Blueprints");
		if (!Directory.Exists(path))
		{
			return;
		}
		string[] directories = Directory.GetDirectories(path);
		foreach (string text in directories)
		{
			string text2 = Path.Combine(BlueprintRoot, Path.GetFileName(text));
			if (Directory.Exists(text2))
			{
				continue;
			}
			try
			{
				string[] files = Directory.GetFiles(text, "*", SearchOption.AllDirectories);
				foreach (string text3 in files)
				{
					string text4 = Path.Combine(text2, Path.GetRelativePath(text, text3));
					Directory.CreateDirectory(Path.GetDirectoryName(text4));
					File.Copy(text3, text4, overwrite: false);
				}
				Log.Write($"Blueprint '{Path.GetFileName(text)}' installed to {BlueprintRoot}.");
			}
			catch (Exception ex)
			{
				Log.Write("Blueprint '" + Path.GetFileName(text) + "' not installed: " + ex.Message);
			}
		}
	}

	public static void Load(string folder)
	{
		string path = Path.Combine(folder, "ShipRecall.catalog.json");
		FileModel fileModel;
		try
		{
			if (!File.Exists(path))
			{
				fileModel = new FileModel
				{
					Ships = Defaults.Select(((string Folder, int Price) d) =>
					{
						CatalogEntry catalogEntry = new CatalogEntry();
						(catalogEntry.Folder, catalogEntry.Price) = d;
						return catalogEntry;
					}).ToList()
				};
				File.WriteAllText(path, JsonSerializer.Serialize(fileModel, new JsonSerializerOptions
				{
					WriteIndented = true
				}));
			}
			else
			{
				fileModel = JsonSerializer.Deserialize<FileModel>(File.ReadAllText(path)) ?? new FileModel();
			}
		}
		catch (Exception ex)
		{
			Log.Write("Catalog file not read (" + ex.Message + "); using the defaults.");
			fileModel = new FileModel
			{
				Ships = Defaults.Select(((string Folder, int Price) d) =>
				{
					CatalogEntry catalogEntry = new CatalogEntry();
					(catalogEntry.Folder, catalogEntry.Price) = d;
					return catalogEntry;
				}).ToList()
			};
		}
		foreach (CatalogEntry ship in fileModel.Ships)
		{
			ReadBlueprint(ship);
		}
		Entries = fileModel.Ships;
		Log.Write($"Catalog: {Entries.Count((CatalogEntry e) => e.Found)} of {Entries.Count} blueprints found ({string.Join(", ", Entries.Select((CatalogEntry e) => $"{e.Title} {e.Price}"))}).");
	}

	private static void ReadBlueprint(CatalogEntry e)
	{
		e.Title = e.Folder;
		string text = Path.Combine(BlueprintRoot, e.Folder);
		if (!Directory.Exists(text))
		{
			return;
		}
		e.Found = true;
		try
		{
			using JsonDocument jsonDocument = JsonDocument.Parse(File.ReadAllText(Path.Combine(text, ".container-info")));
			JsonElement property = jsonDocument.RootElement.GetProperty("$Value").GetProperty("Meta");
			if (property.TryGetProperty("BaseMetadata", out var value) && value.TryGetProperty("Title", out var value2) && value2.ValueKind == JsonValueKind.String)
			{
				e.Title = value2.GetString() ?? e.Folder;
			}
			if (property.TryGetProperty("BlockCount", out var value3))
			{
				e.Blocks = value3.GetInt32();
			}
			if (property.TryGetProperty("PCU", out var value4))
			{
				e.Pcu = value4.GetInt32();
			}
		}
		catch
		{
		}
		try
		{
			byte[] array = PngDecoder.DecodeRgba(File.ReadAllBytes(Path.Combine(text, "icon.png")), out var width, out var height);
			if (array != null)
			{
				int factor = Math.Max(1, width / 96);
				e.Thumb = PngDecoder.Shrink(array, width, height, factor, out e.ThumbW, out e.ThumbH);
			}
		}
		catch (Exception ex)
		{
			Log.Write($"Catalog: icon for '{e.Folder}' not read ({ex.Message}).");
		}
	}
}
