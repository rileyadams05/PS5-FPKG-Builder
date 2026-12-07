namespace LibProsperoPkg.Remake.Gui.Services;

internal enum UpdateAssetKind
{
	BrowserFallback,
	Msi,
	Zip
}

internal sealed record UpdateInfo(
	string CurrentVersion,
	string NewVersion,
	string DownloadUrl,
	string AssetFileName,
	UpdateAssetKind AssetKind,
	string ReleasePageUrl);

internal sealed record UpdateProgress(string Stage, double? Percent);
