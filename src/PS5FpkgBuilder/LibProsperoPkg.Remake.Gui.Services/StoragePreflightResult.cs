namespace LibProsperoPkg.Remake.Gui.Services;

internal sealed record StoragePreflightResult(bool Success, string? Error)
{
	public static StoragePreflightResult Ok()
	{
		return new StoragePreflightResult(Success: true, null);
	}

	public static StoragePreflightResult Fail(string error)
	{
		return new StoragePreflightResult(Success: false, error);
	}
}
