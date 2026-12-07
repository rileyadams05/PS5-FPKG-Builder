using System;
using System.IO;
using System.Threading;
using System.Threading.Tasks;
using LibProsperoPkg.Content;
using LibProsperoPkg.PFS.Compression;
using LibProsperoPkg.PKG;
using LibProsperoPkg.Remake.Gui.Models;

namespace LibProsperoPkg.Remake.Gui.Services;

internal sealed class PackageBuildService
{
	private readonly AmprLz4FolderBuildService amprLz4BuildService = new AmprLz4FolderBuildService();

	public Task<BuildOutcome> BuildAsync(BuildRequest request, IProgress<string> progress, CancellationToken cancellationToken)
	{
		return Task.Run(delegate
		{
			if (amprLz4BuildService.CanBuildPreserved(request.SourceFolder))
			{
				return amprLz4BuildService.Build(request, progress, cancellationToken);
			}
			bool flag = request.ImageMode == PublisherImageMode.PlaintextNoAuth;
			ProsperoBuildResult prosperoBuildResult = ProsperoPackageBuilder.Build(new ProsperoBuildOptions
			{
				SourceFolder = request.SourceFolder,
				SourceMode = ProsperoSourceMode.Folder,
				OutputFolder = request.OutputFolder,
				TemporaryDirectory = request.TemporaryDirectory,
				ContentId = request.ContentId,
				PrimaryId = request.ContentId,
				TitleId = ((request.ContentId.Length >= 16) ? request.ContentId.Substring(7, 9) : request.ContentId),
				Title = request.Title,
				Version = request.Version,
				Passcode = request.Passcode,
				Mode = MapPackageMode(request.PackageMode),
				OutputFormat = ProsperoOutputFormat.DebugImage,
				PublisherImageMode = MapImageMode(request.ImageMode),
				KrakenBackend = MapKrakenBackend(request.KrakenBackend),
				PublishingToolsLibraryPath = request.PublishingToolsLibraryPath,
				SdkVersionOverride = (request.OverrideSdkVersion ? new ulong?(ProsperoSdkVersions.GetByMajor(request.SdkVersionMajor).ExecutableVersion) : ((ulong?)null)),
				KrakenCompressionLevel = request.KrakenCompressionLevel,
				KrakenMaxDegreeOfParallelism = request.KrakenMaxDegreeOfParallelism,
				KrakenCompressionBlockSize = 262144,
				PfsCompressionFormat = ProsperoPfsCompressionFormat.Version2,
				PreCompressionShufflePattern = ProsperoPfsShufflePattern.None,
				ShufflePredictionCompressionLevel = null,
				SkipPfsInputDataAllowedCheck = false,
				EnableShufflePatternAnalysis = false,
				EnableOuterBlockCoalescing = true,
				EnableRelocationAlignmentAdjustment = true,
				PlayGoChunkCount = request.PlayGoChunkCount,
				DeterministicBuild = request.DeterministicBuild,
				UsePublisherPprNaps = flag,
				RequirePublisherCompatibility = false,
				CompressInnerImage = flag,
				InnerCompression = (flag ? ProsperoInnerCompression.Kraken : ProsperoInnerCompression.None),
				CancellationToken = cancellationToken,
				GenerateParamJsonIfMissing = true
			}, progress.Report);
			cancellationToken.ThrowIfCancellationRequested();
			return new BuildOutcome(Path.GetFullPath(prosperoBuildResult.OutputPath), prosperoBuildResult.Warnings);
		}, cancellationToken);
	}

	private static ProsperoPackageMode MapPackageMode(PackageBuildMode mode)
	{
		return mode switch
		{
			PackageBuildMode.Homebrew => ProsperoPackageMode.Homebrew, 
			PackageBuildMode.AdditionalContentData => ProsperoPackageMode.AdditionalContentData, 
			_ => ProsperoPackageMode.Application, 
		};
	}

	private static ProsperoPublisherImageMode MapImageMode(PublisherImageMode mode)
	{
		if (mode != PublisherImageMode.Native)
		{
			return ProsperoPublisherImageMode.PlaintextNoAuth;
		}
		return ProsperoPublisherImageMode.Native;
	}

	private static ProsperoKrakenBackend MapKrakenBackend(KrakenBackendMode mode)
	{
		return mode switch
		{
			KrakenBackendMode.BuiltIn => ProsperoKrakenBackend.BuiltIn, 
			KrakenBackendMode.Automatic => ProsperoKrakenBackend.Automatic, 
			KrakenBackendMode.Uncompressed => ProsperoKrakenBackend.Uncompressed, 
			_ => ProsperoKrakenBackend.PublishingToolsRequired, 
		};
	}
}
