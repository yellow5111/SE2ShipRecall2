namespace SE2ShipRecall2;

internal sealed class CatalogEntry
{
	public string Title = "";

	public int Blocks;

	public int Pcu;

	public bool Found;

	public byte[]? Thumb;

	public int ThumbW;

	public int ThumbH;

	public string Folder { get; set; } = "";

	public int Price { get; set; }
}
