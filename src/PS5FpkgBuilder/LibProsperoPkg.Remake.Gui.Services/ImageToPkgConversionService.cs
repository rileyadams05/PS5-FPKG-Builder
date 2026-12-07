using System;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using LibProsperoPkg.PFS;
using LibProsperoPkg.Remake.Gui.Models;

namespace LibProsperoPkg.Remake.Gui.Services;

internal sealed class ImageToPkgConversionService
{
	private readonly ExfatImageExtractor exfatExtractor = new ExfatImageExtractor();

	private readonly PfsImageExtractor pfsExtractor = new PfsImageExtractor();

	private readonly Ufs2ImageExtractor ufs2Extractor = new Ufs2ImageExtractor();

	private readonly Ufs2ToolImageExtractor legacyUfs2Extractor = new Ufs2ToolImageExtractor();

	private readonly SourceMetadataReader metadataReader = new SourceMetadataReader();

	private readonly PackageBuildService buildService = new PackageBuildService();

	private readonly BuildRequestValidator validator = new BuildRequestValidator();

	private readonly VirtualImageBuildService virtualBuildService = new VirtualImageBuildService();

	private readonly OsfMountService osfMountService = new OsfMountService();

	private readonly AmprLz4PackInspector amprLz4Inspector = new AmprLz4PackInspector();

	public async Task<ConversionOutcome> ConvertAsync(ConversionRequest request, IProgress<string> progress, CancellationToken cancellationToken)
	{
		ConversionOutcome conversionOutcome = await TryBuildFromOsfMountAsync(request, progress, cancellationToken);
		if (conversionOutcome != null)
		{
			return conversionOutcome;
		}
		ConversionOutcome conversionOutcome2 = await virtualBuildService.TryBuildAsync(request, progress, cancellationToken);
		if (conversionOutcome2 != null)
		{
			return conversionOutcome2;
		}
		SourceExtractionOutcome extraction = await ExtractSourceCoreAsync(request, useOutputFolderAsSource: false, progress, cancellationToken);
		string fullPath = Path.GetFullPath(request.OutputFolder);
		bool buildSucceeded = false;
		BuildRequest buildRequest = request.BuildRequest.Clone();
		buildRequest.SourceFolder = extraction.ExtractedFolder;
		buildRequest.OutputFolder = fullPath;
		buildRequest.TemporaryDirectory = Path.Combine(extraction.TemporaryRoot, "temp");
		ApplyExtractedMetadata(buildRequest, extraction.Metadata);
		try
		{
			ValidationResult validationResult = validator.ValidateAndNormalize(buildRequest);
			if (!validationResult.Success || validationResult.Request == null)
			{
				throw new InvalidOperationException(validationResult.Error ?? "Campos inválidos para gerar o PKG.");
			}
			progress.Report("Gerando PKG a partir da pasta temporária extraída...");
			BuildOutcome build = await buildService.BuildAsync(validationResult.Request, progress, cancellationToken);
			buildSucceeded = true;
			return new ConversionOutcome(extraction.ExtractedFolder, build, extraction.Metadata);
		}
		finally
		{
			if (buildSucceeded || cancellationToken.IsCancellationRequested)
			{
				DeleteTemporaryRoot(extraction.TemporaryRoot, progress);
			}
		}
	}

	private async Task<ConversionOutcome?> TryBuildFromOsfMountAsync(ConversionRequest request, IProgress<string> progress, CancellationToken cancellationToken)
	{
		string inputPath = Path.GetFullPath(request.InputPath);
		if (Path.GetExtension(inputPath).ToLowerInvariant() != ".exfat" && !ExfatImageExtractor.LooksLikeExfat(inputPath))
		{
			return null;
		}
		OsfMountedImage osfMountedImage = await osfMountService.TryMountExfatAsync(inputPath, progress, cancellationToken);
		if (osfMountedImage == null)
		{
			return null;
		}
		ConversionOutcome result;
		await using (osfMountedImage)
		{
			string fullPath = Path.GetFullPath(string.IsNullOrWhiteSpace(request.WorkFolder) ? Path.GetTempPath() : request.WorkFolder);
			Directory.CreateDirectory(fullPath);
			string path = ExtractionPath.SanitizeFileName(Path.GetFileNameWithoutExtension(inputPath));
			string temporaryRoot = UniqueDirectory(Path.Combine(fullPath, "ps5-fpkg-builder-osfmount", path));
			bool buildSucceeded = false;
			try
			{
				SourceMetadata metadata = metadataReader.Read(osfMountedImage.RootPath);
				ValidateAmprLz4Source(osfMountedImage.RootPath, progress);
				if (metadata.Error != null)
				{
					progress.Report("Aviso ao ler metadados da unidade OSFMount: " + metadata.Error);
				}
				else if (metadata.ParamJsonExists)
				{
					progress.Report("Metadados encontrados na unidade OSFMount.");
				}
				else
				{
					progress.Report("sce_sys/param.json não encontrado na unidade OSFMount; o build tentará gerar o mínimo necessário.");
				}
				BuildRequest buildRequest = request.BuildRequest.Clone();
				buildRequest.SourceFolder = osfMountedImage.RootPath;
				buildRequest.OutputFolder = Path.GetFullPath(request.OutputFolder);
				buildRequest.TemporaryDirectory = Path.Combine(temporaryRoot, "temp");
				ApplyExtractedMetadata(buildRequest, metadata);
				ValidationResult validationResult = validator.ValidateAndNormalize(buildRequest);
				if (!validationResult.Success || validationResult.Request == null)
				{
					throw new InvalidOperationException(validationResult.Error ?? "Campos inválidos para gerar o PKG.");
				}
				progress.Report("Gerando PKG a partir da unidade montada pelo OSFMount...");
				BuildOutcome build = await buildService.BuildAsync(validationResult.Request, progress, cancellationToken);
				buildSucceeded = true;
				result = new ConversionOutcome(inputPath, build, metadata);
			}
			finally
			{
				if (buildSucceeded || cancellationToken.IsCancellationRequested)
				{
					DeleteOsfMountTemporaryRoot(temporaryRoot, progress);
				}
			}
		}
		return result;
	}

	public async Task<SourceExtractionOutcome> ExtractSourceAsync(ConversionRequest request, IProgress<string> progress, CancellationToken cancellationToken)
	{
		return await ExtractSourceCoreAsync(request, useOutputFolderAsSource: true, progress, cancellationToken);
	}

	private async Task<SourceExtractionOutcome> ExtractSourceCoreAsync(ConversionRequest request, bool useOutputFolderAsSource, IProgress<string> progress, CancellationToken cancellationToken)
	{
		string fullPath = Path.GetFullPath(request.InputPath);
		string fullPath2 = Path.GetFullPath(string.IsNullOrWhiteSpace(request.WorkFolder) ? Path.GetTempPath() : request.WorkFolder);
		Directory.CreateDirectory(fullPath2);
		string path = ExtractionPath.SanitizeFileName(Path.GetFileNameWithoutExtension(fullPath));
		string conversionRoot = UniqueDirectory(Path.Combine(fullPath2, "ps5-fpkg-builder-conversion", path));
		string extractedFolder = ((useOutputFolderAsSource && !string.IsNullOrWhiteSpace(request.OutputFolder)) ? UniqueDirectory(Path.GetFullPath(request.OutputFolder)) : Path.Combine(conversionRoot, "source"));
		try
		{
			Directory.CreateDirectory(extractedFolder);
			progress.Report("Preparando extração para: " + fullPath);
			await ExtractPreparedImageAsync(await PrepareImageAsync(fullPath, conversionRoot, progress, cancellationToken), extractedFolder, conversionRoot, progress, cancellationToken);
			SourceMetadata sourceMetadata = metadataReader.Read(extractedFolder);
			ValidateAmprLz4Source(extractedFolder, progress);
			if (sourceMetadata.Error != null)
			{
				progress.Report("Aviso ao ler metadados extraídos: " + sourceMetadata.Error);
			}
			else if (sourceMetadata.ParamJsonExists)
			{
				progress.Report("Metadados encontrados na imagem extraída.");
			}
			else
			{
				progress.Report("sce_sys/param.json não encontrado; o build tentará gerar o mínimo necessário.");
			}
			return new SourceExtractionOutcome(extractedFolder, sourceMetadata, conversionRoot);
		}
		catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
		{
			DeleteTemporaryRoot(conversionRoot, progress);
			throw;
		}
	}

	private static void ApplyExtractedMetadata(BuildRequest buildRequest, SourceMetadata metadata)
	{
		if (!string.IsNullOrWhiteSpace(metadata.ContentId))
		{
			buildRequest.ContentId = metadata.ContentId;
		}
		if (!string.IsNullOrWhiteSpace(metadata.Title))
		{
			buildRequest.Title = metadata.Title;
		}
		if (!string.IsNullOrWhiteSpace(metadata.Version))
		{
			buildRequest.Version = metadata.Version;
		}
	}

	private void ValidateAmprLz4Source(string sourceFolder, IProgress<string> progress)
	{
		AmprLz4Info amprLz4Info = amprLz4Inspector.Inspect(sourceFolder);
		if ((object)amprLz4Info == null || !amprLz4Info.Detected)
		{
			return;
		}
		progress.Report($"AMPR/LZ4 detectado: {amprLz4Info.PackedFileCount:N0} arquivo(s) empacotado(s), {amprLz4Info.VolumeCount:N0} volume(s), {StoragePreflightService.FormatBytes(amprLz4Info.VolumeBytes)} em volumes.");
		if (!string.IsNullOrWhiteSpace(amprLz4Info.Error))
		{
			throw new InvalidDataException("Manifesto AMPR/LZ4 inválido: " + amprLz4Info.Error);
		}
		if (amprLz4Info.MissingVolumes.Count > 0)
		{
			throw new InvalidDataException("AMPR/LZ4 incompleto; volume(s) ausente(s) ou inválido(s): " + string.Join(", ", amprLz4Info.MissingVolumes.Take(3)));
		}
		if (!amprLz4Info.EmulatorIndexExists)
		{
			progress.Report("Aviso AMPR/LZ4: ampr_emu.index não encontrado.");
		}
		if (!amprLz4Info.RuntimeLibraryExists)
		{
			progress.Report("Aviso AMPR/LZ4: fakelib/libSceAmpr.sprx não encontrado.");
		}
		foreach (string warning in amprLz4Info.Warnings)
		{
			progress.Report("Aviso AMPR/LZ4: " + warning);
		}
	}

	private static async Task<string> PrepareImageAsync(string inputPath, string conversionRoot, IProgress<string> progress, CancellationToken cancellationToken)
	{
		if (ProsperoPfsc.IsPfsc(inputPath))
		{
			string unpackedPath = Path.Combine(conversionRoot, Path.GetFileNameWithoutExtension(inputPath) + GuessInnerExtension(inputPath));
			progress.Report("PFSC detectado; descompactando imagem...");
			await Task.Run(() => ProsperoPfsc.Unpack(inputPath, unpackedPath, progress.Report), cancellationToken);
			return unpackedPath;
		}
		return inputPath;
	}

	private async Task ExtractPreparedImageAsync(string imagePath, string extractedFolder, string conversionRoot, IProgress<string> progress, CancellationToken cancellationToken)
	{
		string text = Path.GetExtension(imagePath).ToLowerInvariant();
		if (ExfatImageExtractor.LooksLikeExfat(imagePath) || text == ".exfat")
		{
			await Task.Run(() => exfatExtractor.Extract(imagePath, extractedFolder, progress, cancellationToken), cancellationToken);
			return;
		}
		if (text == ".ffpkg")
		{
			try
			{
				await Task.Run(() => ufs2Extractor.Extract(imagePath, extractedFolder, progress, cancellationToken), cancellationToken);
			}
			catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
			{
				throw;
			}
			catch (Exception ex2)
			{
				progress.Report("Leitura FFPKG/UFS2 gerenciada falhou; tentando fallback UFS2Tool. Motivo: " + ex2.Message);
				await legacyUfs2Extractor.ExtractAsync(imagePath, extractedFolder, progress, cancellationToken);
			}
			return;
		}
		bool flag = LooksLikePfs(imagePath);
		if (!flag)
		{
			bool flag2 = ((text == ".ffpfs" || text == ".pfs") ? true : false);
			flag = flag2;
		}
		if (!flag)
		{
			throw new InvalidDataException("Formato não reconhecido. Use arquivos .exfat, .ffpkg, .ffpfs ou .ffpfsc.");
		}
		await Task.Run(() => pfsExtractor.Extract(imagePath, extractedFolder, conversionRoot, progress, cancellationToken), cancellationToken);
	}

	private static bool LooksLikePfs(string imagePath)
	{
		try
		{
			ProsperoPfsImage.Inspect(imagePath);
			return true;
		}
		catch
		{
			return false;
		}
	}

	private static string GuessInnerExtension(string inputPath)
	{
		string text = Path.GetFileNameWithoutExtension(inputPath).ToLowerInvariant();
		if (text.EndsWith(".exfat", StringComparison.OrdinalIgnoreCase))
		{
			return ".exfat";
		}
		if (text.EndsWith(".ffpkg", StringComparison.OrdinalIgnoreCase))
		{
			return ".ffpkg";
		}
		if (text.EndsWith(".ffpfs", StringComparison.OrdinalIgnoreCase))
		{
			return ".ffpfs";
		}
		return ".flat";
	}

	private static string UniqueDirectory(string basePath)
	{
		string text = basePath;
		int num = 1;
		while (Directory.Exists(text))
		{
			text = basePath + "-" + num.ToString("00");
			num++;
		}
		return text;
	}

	private static void DeleteTemporaryRoot(string temporaryRoot, IProgress<string> progress)
	{
		try
		{
			string text = Path.TrimEndingDirectorySeparator(Path.GetFullPath(temporaryRoot));
			if (!Path.GetFileName(Path.GetDirectoryName(text) ?? "").Equals("ps5-fpkg-builder-conversion", StringComparison.OrdinalIgnoreCase))
			{
				progress.Report("Pasta temporária preservada por segurança: " + text);
			}
			else if (Directory.Exists(text))
			{
				Directory.Delete(text, recursive: true);
				progress.Report("Pasta temporária extraída removida: " + text);
			}
		}
		catch (Exception ex)
		{
			progress.Report("Aviso: não foi possível remover a pasta temporária extraída: " + ex.Message);
		}
	}

	private static void DeleteOsfMountTemporaryRoot(string temporaryRoot, IProgress<string> progress)
	{
		try
		{
			string text = Path.TrimEndingDirectorySeparator(Path.GetFullPath(temporaryRoot));
			if (!Path.GetFileName(Path.GetDirectoryName(text) ?? "").Equals("ps5-fpkg-builder-osfmount", StringComparison.OrdinalIgnoreCase))
			{
				progress.Report("Pasta temporária OSFMount preservada por segurança: " + text);
			}
			else if (Directory.Exists(text))
			{
				Directory.Delete(text, recursive: true);
				progress.Report("Pasta temporária OSFMount removida: " + text);
			}
		}
		catch (Exception ex)
		{
			progress.Report("Aviso: não foi possível remover a pasta temporária OSFMount: " + ex.Message);
		}
	}
}
