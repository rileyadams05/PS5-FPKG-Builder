namespace LibProsperoPkg.Remake.Gui.Models;

internal sealed record ValidationResult(bool Success, BuildRequest? Request, string? Error)
{
	public static ValidationResult Ok(BuildRequest request)
	{
		return new ValidationResult(Success: true, request, null);
	}

	public static ValidationResult Fail(string error)
	{
		return new ValidationResult(Success: false, null, error);
	}
}
