namespace LibProsperoPkg.Remake.Gui.Models;

internal sealed record SourceExtractionOutcome(string ExtractedFolder, SourceMetadata Metadata, string TemporaryRoot);
