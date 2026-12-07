namespace LibProsperoPkg.Remake.Gui.Services;

internal sealed record OsfMountStatus(bool IsInstalled, bool IsAdministrator, bool IsDriverPackageStaged, bool IsDriverInstalled, bool IsDriverAvailable, bool HasAvailableDriveLetter, string? ExecutablePath, char? AvailableDriveLetter)
{
	public bool CanAutoMount
	{
		get
		{
			if (IsInstalled && IsAdministrator && IsDriverInstalled && IsDriverAvailable)
			{
				return HasAvailableDriveLetter;
			}
			return false;
		}
	}
}
