namespace LibProsperoPkg.Remake.Gui.Models;

internal sealed record PackageReadResult(string PackagePath, string PackageKind, string ContentId, string TitleId, string Title, string Version, string ContentVersion, string MasterVersion, string Region, string PackageType, string ConceptId, string ApplicationDrmType, string ApplicationCategoryType, string RequiredSystemSoftwareVersion, string SdkVersion, string FileSize, string EntrySummary, byte[]? CoverImage, byte[]? BackgroundImage);
