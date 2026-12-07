namespace LibProsperoPkg.Remake.Gui.Models;

internal sealed class ConversionRequest
{
	public string InputPath { get; set; } = "";

	public string OutputFolder { get; set; } = "";

	public string WorkFolder { get; set; } = "";

	public BuildRequest BuildRequest { get; set; } = new BuildRequest();
}
