namespace LibProsperoPkg.Remake.Gui.Services;

internal sealed class PackageExtractionResult
{
	public string PackagePath { get; set; } = "";

	public string OutputFolder { get; set; } = "";

	public bool Success { get; set; }

	public string? Error { get; set; }

	public int CntEntryCount { get; set; }

	public int OuterFileCount { get; set; }

	public int InnerFileCount { get; set; }
}
