namespace LibProsperoPkg.Remake.Gui.ImageReaders.Models;

public class PkgMetadata
{
	public string FilePath { get; set; } = string.Empty;

	public string FileName { get; set; } = string.Empty;

	public string GameTitle { get; set; } = string.Empty;

	public string ContentId { get; set; } = "—";

	public string TitleId { get; set; } = "—";

	public string PackageType { get; set; } = "—";

	public long FileSize { get; set; }

	public string PackageDigest { get; set; } = string.Empty;

	public string Version { get; set; } = string.Empty;

	public string Region { get; set; } = string.Empty;

	public string Standard { get; set; } = string.Empty;

	public string Backport { get; set; } = string.Empty;

	public string Firmware { get; set; } = string.Empty;

	public string ReleaseDate { get; set; } = string.Empty;

	public byte[]? IconBytes { get; set; }

	public byte[]? BackgroundBytes { get; set; }

	public bool HasAprEmu { get; set; }

	public bool IsDlc { get; set; }

	public string FileSizeDisplay => FormatBytes(FileSize);

	public static string FormatBytes(long bytes)
	{
		if (bytes <= 0)
		{
			return "—";
		}
		if (!((double)bytes >= 1099511627776.0))
		{
			if (!((double)bytes >= 1073741824.0))
			{
				if (!((double)bytes >= 1048576.0))
				{
					if (!((double)bytes >= 1024.0))
					{
						return $"{bytes} B";
					}
					return $"{(double)bytes / 1024.0:0} KB";
				}
				return $"{(double)bytes / 1048576.0:0.#} MB";
			}
			return $"{(double)bytes / 1073741824.0:0.##} GB";
		}
		return $"{(double)bytes / 1099511627776.0:0.##} TB";
	}

	public static string DetectRegionFromContentId(string? contentId)
	{
		if (string.IsNullOrWhiteSpace(contentId) || contentId.Length < 2)
		{
			return string.Empty;
		}
		switch (contentId.Substring(0, 2).ToUpperInvariant())
		{
		case "UP":
			return "USA";
		case "EP":
			return "EUR";
		case "JP":
			return "JPN";
		case "HP":
		case "AP":
			return "ASIA";
		case "KP":
			return "KOR";
		default:
			return string.Empty;
		}
	}
}
