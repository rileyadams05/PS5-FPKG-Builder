namespace LibProsperoPkg.Remake.Gui.Models;

internal sealed record SourceMetadata(bool ParamJsonExists, string? ContentId, string? TitleId, string? Title, string? Version, string Region, string? CoverPath, string? BackgroundPath, AmprLz4Info? AmprLz4, string? Error)
{
	public static SourceMetadata Missing()
	{
		return new SourceMetadata(ParamJsonExists: false, null, null, null, null, "", null, null, null, null);
	}

	public static SourceMetadata Failed(string error)
	{
		return new SourceMetadata(ParamJsonExists: false, null, null, null, null, "", null, null, null, error);
	}
}
