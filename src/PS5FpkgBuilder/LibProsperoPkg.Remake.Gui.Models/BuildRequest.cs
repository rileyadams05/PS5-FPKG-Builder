namespace LibProsperoPkg.Remake.Gui.Models;

internal sealed class BuildRequest
{
	public string SourceFolder { get; set; } = "";

	public string OutputFolder { get; set; } = "";

	public string TemporaryDirectory { get; set; } = "";

	public string ContentId { get; set; } = "";

	public string Title { get; set; } = "";

	public string Version { get; set; } = "01.000.000";

	public string Passcode { get; set; } = new string('0', 32);

	public PackageBuildMode PackageMode { get; set; }

	public PublisherImageMode ImageMode { get; set; } = PublisherImageMode.PlaintextNoAuth;

	public KrakenBackendMode KrakenBackend { get; set; }

	public string PublishingToolsLibraryPath { get; set; } = "";

	public bool OverrideSdkVersion { get; set; }

	public int SdkVersionMajor { get; set; } = 9;

	public int KrakenCompressionLevel { get; set; } = 7;

	public int KrakenMaxDegreeOfParallelism { get; set; }

	public int PlayGoChunkCount { get; set; } = 64;

	public bool DeterministicBuild { get; set; } = true;

	public bool CalculateFinalSha256 { get; set; } = true;

	public BuildRequest Clone()
	{
		return (BuildRequest)MemberwiseClone();
	}
}
