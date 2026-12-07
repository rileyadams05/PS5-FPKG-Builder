using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Threading;
using System.Threading.Tasks;
using LibProsperoPkg.Content;
using LibProsperoPkg.PFS;
using LibProsperoPkg.PFS.Compression;
using LibProsperoPkg.PKG;
using LibProsperoPkg.Remake.Gui.Models;
using LibProsperoPkg.Util;

namespace LibProsperoPkg.Remake.Gui.Services;

internal sealed class VirtualImageBuildService
{
	private sealed class ProgressWriteStream(Stream inner, Action<int> onBytesWritten) : Stream
	{
		public override bool CanRead => false;

		public override bool CanSeek => inner.CanSeek;

		public override bool CanWrite => true;

		public override long Length => inner.Length;

		public override long Position
		{
			get
			{
				return inner.Position;
			}
			set
			{
				inner.Position = value;
			}
		}

		public override void Flush()
		{
			inner.Flush();
		}

		public override int Read(byte[] buffer, int offset, int count)
		{
			throw new NotSupportedException();
		}

		public override long Seek(long offset, SeekOrigin origin)
		{
			return inner.Seek(offset, origin);
		}

		public override void SetLength(long value)
		{
			inner.SetLength(value);
		}

		public override void Write(byte[] buffer, int offset, int count)
		{
			inner.Write(buffer, offset, count);
			onBytesWritten(count);
		}

		public override void Write(ReadOnlySpan<byte> buffer)
		{
			inner.Write(buffer);
			onBytesWritten(buffer.Length);
		}

		protected override void Dispose(bool disposing)
		{
			if (disposing)
			{
				inner.Dispose();
			}
			base.Dispose(disposing);
		}
	}

	private const long GeneratedFileBufferLimit = 268435456L;

	private readonly ExfatImageExtractor exfatExtractor = new ExfatImageExtractor();

	private readonly PfsImageExtractor pfsExtractor = new PfsImageExtractor();

	private readonly Ufs2ImageExtractor ufs2Extractor = new Ufs2ImageExtractor();

	private readonly SourceMetadataReader metadataReader = new SourceMetadataReader();

	private readonly BuildRequestValidator validator = new BuildRequestValidator();

	public async Task<ConversionOutcome?> TryBuildAsync(ConversionRequest request, IProgress<string> progress, CancellationToken cancellationToken)
	{
		string inputPath = Path.GetFullPath(request.InputPath);
		if (request.BuildRequest.ImageMode != PublisherImageMode.PlaintextNoAuth)
		{
			progress.Report("Montagem virtual direta disponível apenas para PLAINTEXT_NOAUTH; usando fluxo de extração.");
			return null;
		}
		if (Path.GetExtension(inputPath).ToLowerInvariant() == ".ffpfsc")
		{
			progress.Report("Montagem virtual direta ainda não está disponível para este formato; usando fluxo de extração.");
			return null;
		}
		string fullPath = Path.GetFullPath(string.IsNullOrWhiteSpace(request.WorkFolder) ? Path.GetTempPath() : request.WorkFolder);
		string path = ExtractionPath.SanitizeFileName(Path.GetFileNameWithoutExtension(inputPath));
		string conversionRoot = UniqueDirectory(Path.Combine(fullPath, "ps5-fpkg-builder-virtual", path));
		string metadataFolder = Path.Combine(conversionRoot, "metadata-source");
		string tempFolder = Path.Combine(conversionRoot, "temp");
		try
		{
			Directory.CreateDirectory(metadataFolder);
			Directory.CreateDirectory(tempFolder);
			FSDir root = await Task.Run(() => TryCreateVirtualRoot(inputPath, progress, cancellationToken), cancellationToken);
			if (root == null)
			{
				return null;
			}
			BuildRequest buildRequest = request.BuildRequest.Clone();
			buildRequest.SourceFolder = metadataFolder;
			buildRequest.OutputFolder = Path.GetFullPath(request.OutputFolder);
			buildRequest.TemporaryDirectory = tempFolder;
			await PrepareVirtualRootAsync(root, buildRequest, metadataFolder, Path.Combine(conversionRoot, "file-cache"), progress, cancellationToken);
			SourceMetadata metadata = metadataReader.Read(metadataFolder);
			ApplyExtractedMetadata(buildRequest, metadata);
			ValidationResult validationResult = validator.ValidateAndNormalize(buildRequest);
			if (!validationResult.Success || validationResult.Request == null)
			{
				throw new InvalidOperationException(validationResult.Error ?? "Campos inválidos para gerar o PKG.");
			}
			progress.Report("Gerando PKG por montagem virtual, com cache temporário apenas quando necessário...");
			BuildOutcome build = await BuildFromVirtualRootAsync(root, validationResult.Request, progress, cancellationToken);
			return new ConversionOutcome(inputPath, build, metadata);
		}
		catch (NotSupportedException ex)
		{
			progress.Report("Montagem virtual indisponível; usando fluxo de extração. Motivo: " + ex.Message);
			return null;
		}
		finally
		{
			DeleteTemporaryRoot(conversionRoot, progress);
		}
	}

	private FSDir? TryCreateVirtualRoot(string inputPath, IProgress<string> progress, CancellationToken cancellationToken)
	{
		string text = Path.GetExtension(inputPath).ToLowerInvariant();
		if (text == ".exfat" || ExfatImageExtractor.LooksLikeExfat(inputPath))
		{
			return exfatExtractor.BuildVirtualTree(inputPath, progress, cancellationToken);
		}
		if ((text == ".ffpfs" || text == ".pfs") ? true : false)
		{
			return pfsExtractor.TryBuildVirtualTree(inputPath, progress, cancellationToken);
		}
		if (text == ".ffpkg")
		{
			return ufs2Extractor.BuildVirtualTree(inputPath, progress, cancellationToken);
		}
		return null;
	}

	private static Task PrepareVirtualRootAsync(FSDir root, BuildRequest buildRequest, string metadataFolder, string cacheFolder, IProgress<string> progress, CancellationToken cancellationToken)
	{
		return Task.Run(delegate
		{
			progress.Report("Preparando montagem virtual em segundo plano...");
			EnsureSystemFiles(root, buildRequest);
			CopySceSysToMetadataFolder(root, metadataFolder, cancellationToken);
			MaterializeLargeVirtualFiles(root, cacheFolder, progress, cancellationToken);
		}, cancellationToken);
	}

	private static Task<BuildOutcome> BuildFromVirtualRootAsync(FSDir root, BuildRequest request, IProgress<string> progress, CancellationToken cancellationToken)
	{
		return Task.Run(() => BuildFromPreservedRoot(root, request, progress, cancellationToken), cancellationToken);
	}

	internal static BuildOutcome BuildFromPreservedRoot(FSDir root, BuildRequest request, IProgress<string> progress, CancellationToken cancellationToken)
	{
		Directory.CreateDirectory(request.OutputFolder);
		Directory.CreateDirectory(request.TemporaryDirectory);
		string text = ComposeOutputPath(request.OutputFolder, request.ContentId, request.Version);
		string text2 = Path.Combine(request.TemporaryDirectory, "." + Path.GetFileName(text) + "." + Guid.NewGuid().ToString("N") + ".cnt.tmp");
		bool flag = request.ImageMode == PublisherImageMode.PlaintextNoAuth;
		bool num = ShouldUseAmprLz4CompatibilityMode(root);
		bool flag2 = flag;
		if (num)
		{
			progress.Report(flag ? "AMPR/LZ4 detectado; usando pipeline PPR/NAPS padrão exigido por PLAINTEXT_NOAUTH." : "AMPR/LZ4 detectado; preservando a árvore preparada.");
		}
		ProsperoPkgBuildProperties props = new ProsperoPkgBuildProperties
		{
			SourceFolder = request.SourceFolder,
			SourceMode = ProsperoSourceMode.Folder,
			TemporaryDirectory = request.TemporaryDirectory,
			DeferPublisherPfsEmbedding = true,
			PrepositionedFihOutputPath = text,
			ContentId = request.ContentId,
			PrimaryId = request.ContentId,
			Passcode = request.Passcode,
			VolumeType = MapVolumeType(request.PackageMode),
			TimeStamp = DateTime.UnixEpoch,
			CompressInnerImage = flag2,
			InnerCompression = (flag2 ? ProsperoInnerCompression.Kraken : ProsperoInnerCompression.None),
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
			KrakenBackend = MapKrakenBackend(request.KrakenBackend),
			PublishingToolsLibraryPath = request.PublishingToolsLibraryPath,
			UsePublisherPprNaps = flag2,
			PlayGoChunkCount = request.PlayGoChunkCount,
			SdkVersionOverride = (request.OverrideSdkVersion ? new ulong?(ProsperoSdkVersions.GetByMajor(request.SdkVersionMajor).ExecutableVersion) : ((ulong?)null)),
			PublisherImageMode = ((request.ImageMode != PublisherImageMode.Native) ? ProsperoPublisherImageMode.PlaintextNoAuth : ProsperoPublisherImageMode.Native),
			DeterministicBuild = request.DeterministicBuild,
			CancellationToken = cancellationToken
		};
		byte[] nestedImageDigest = null;
		object siInputs = null;
		List<string> warnings = new List<string>();
		try
		{
			InvokeBuildPublisherImage(props, request.SourceFolder, text2, root, progress, out nestedImageDigest, out siInputs);
			cancellationToken.ThrowIfCancellationRequested();
			string? siValue = GetSiValue<string>(siInputs, "PrepositionedOuterImagePath");
			string siValue2 = GetSiValue<string>(siInputs, "TemporaryOuterImagePath");
			string externalPfsImagePath = siValue ?? siValue2;
			bool flag3 = siValue != null;
			Func<Stream, byte[], byte[]> siArchiveStreamWithChunkCrcFactory = (Stream mountImage, byte[] playGoChunkCrc) => ProsperoSiArchive.BuildDebugSiSegment(GetSiValue<ProsperoPfsImageXmlOptions>(siInputs, "Xml"), GetSiValue<byte[]>(siInputs, "PlayGoChunkDat"), mountImage, GetSiValue<long>(siInputs, "InnerImageSize"), warnings, GetSiValue<byte[]>(siInputs, "NapsMeta18"), GetSiValue<bool>(siInputs, "IncludePfsImageXml"), GetSiValue<IReadOnlyList<(string, long)>>(siInputs, "ContentFiles"), GetSiValue<ProsperoPs5InnerImageResult>(siInputs, "InnerImage"), GetSiValue<IProsperoNapsIntegrityProvider>(siInputs, "NapsIntegrityProvider"), GetSiValue<byte[]>(siInputs, "NapsPfsImageKey"), GetSiValue<byte[]>(siInputs, "NapsPfsImageSeed"), cancellationToken, delegate(string message)
			{
				progress.Report("[finalize] " + message);
			}, playGoChunkCrc);
			progress.Report("Finalizando CNT em imagem FIH debug...");
			IReadOnlyList<string> collection = ProsperoFihBuilder.BuildFromCnt(text2, text, ProsperoFihVariant.Debug, progress.Report, null, null, null, nestedImageDigest, (long)GetSiValue<ulong>(siInputs, "NapsLayoutSize"), GetSiValue<long>(siInputs, "NestedMetaBaseBlocks"), GetSiValue<uint>(siInputs, "ContentVersionHigh"), (int)GetSiValue<uint>(siInputs, "FihNapsFileCount"), GetSiValue<int>(siInputs, "AppFileCount"), GetSiValue<int>(siInputs, "SparseAfidCount"), GetSiValue<int>(siInputs, "EmptyFileCount"), GetSiValue<int>(siInputs, "OuterSuperblockIndex"), null, cancellationToken, externalPfsImagePath, flag3 ? 65536 : 0, flag3, GetSiValue<byte[]>(siInputs, "PrecomputedOuterBlockCrc32C"), siArchiveStreamWithChunkCrcFactory, GetSiValue<long>(siInputs, "InnerNdblock"));
			warnings.AddRange(collection);
			progress.Report("Build concluída.");
			return new BuildOutcome(Path.GetFullPath(text), warnings);
		}
		catch (TargetInvocationException ex) when (ex.InnerException != null)
		{
			TryDelete(text);
			throw ex.InnerException;
		}
		catch
		{
			TryDelete(text);
			throw;
		}
		finally
		{
			TryDelete(text2);
			if (siInputs != null)
			{
				TryDelete(GetSiValue<string>(siInputs, "TemporaryInnerImagePath"));
				TryDelete(GetSiValue<string>(siInputs, "TemporaryOuterImagePath"));
			}
		}
	}

	private static bool ShouldUseAmprLz4CompatibilityMode(FSDir root)
	{
		if (TryGetFile(root, "ampr_assets.index") != null && TryGetFile(root, "ampr_emu.index") != null)
		{
			return TryGetFile(root, "fakelib/libSceAmpr.sprx") != null;
		}
		return false;
	}

	private static FSFile? TryGetFile(FSDir root, string relativePath)
	{
		string[] parts = relativePath.Replace('\\', '/').Split('/', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
		if (parts.Length == 0)
		{
			return null;
		}
		FSDir fSDir = root;
		int index;
		for (index = 0; index < parts.Length - 1; index++)
		{
			FSDir fSDir2 = fSDir.Dirs.FirstOrDefault((FSDir dir) => string.Equals(dir.name, parts[index], StringComparison.OrdinalIgnoreCase));
			if (fSDir2 == null)
			{
				return null;
			}
			fSDir = fSDir2;
		}
		return fSDir.Files.FirstOrDefault((FSFile file) => string.Equals(file.name, parts[^1], StringComparison.OrdinalIgnoreCase));
	}

	private static void InvokeBuildPublisherImage(ProsperoPkgBuildProperties props, string sourceFolder, string outputPath, FSDir root, IProgress<string> progress, out byte[] nestedImageDigest, out object? siInputs)
	{
		MethodInfo methodInfo = typeof(ProsperoPkgBuilder).GetMethod("BuildPublisherImage", BindingFlags.Static | BindingFlags.NonPublic) ?? throw new MissingMethodException(typeof(ProsperoPkgBuilder).FullName, "BuildPublisherImage");
		object[] array = new object[7]
		{
			props,
			sourceFolder,
			outputPath,
			root,
			new Action<string>(progress.Report),
			null,
			null
		};
		methodInfo.Invoke(null, array);
		nestedImageDigest = ((byte[])array[5]) ?? Array.Empty<byte>();
		siInputs = array[6];
		if (siInputs == null)
		{
			throw new InvalidOperationException("O build virtual não retornou os dados de finalização SI.");
		}
	}

	private static T? GetSiValue<T>(object? siInputs, string propertyName)
	{
		if (siInputs == null)
		{
			return default(T);
		}
		PropertyInfo property = siInputs.GetType().GetProperty(propertyName, BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic);
		if (property == null)
		{
			return default(T);
		}
		object value = property.GetValue(siInputs);
		if (value is T)
		{
			return (T)value;
		}
		return default(T);
	}

	private static void EnsureSystemFiles(FSDir root, BuildRequest request)
	{
		FSDir fSDir = EnsureDirectory(root, "sce_sys");
		if (fSDir.GetFile("param.json") == null)
		{
			AddBytes(fSDir, "param.json", BuildMinimalParamJson(request));
		}
		if (fSDir.GetFile("pfs-version.dat") == null)
		{
			string canonical = ProsperoContentVersion.ParseOrDefault(request.Version).Canonical;
			AddBytes(fSDir, "pfs-version.dat", Encoding.ASCII.GetBytes(canonical));
		}
		if (request.PackageMode == PackageBuildMode.Application && fSDir.GetFile("keystone") == null)
		{
			AddBytes(fSDir, "keystone", Crypto.CreateKeystone(request.Passcode, 3));
		}
	}

	private static void CopySceSysToMetadataFolder(FSDir root, string metadataFolder, CancellationToken cancellationToken)
	{
		FSDir fSDir = root.Dirs.FirstOrDefault((FSDir dir) => string.Equals(dir.name, "sce_sys", StringComparison.Ordinal));
		if (fSDir != null)
		{
			string text = Path.Combine(metadataFolder, "sce_sys");
			Directory.CreateDirectory(text);
			CopyDirectory(fSDir, text, cancellationToken);
		}
	}

	private static void MaterializeLargeVirtualFiles(FSDir root, string cacheFolder, IProgress<string> progress, CancellationToken cancellationToken)
	{
		List<(FSDir, int, FSFile)> list = (from item in EnumerateFiles(root)
			where item.File.SourcePath == null && item.File.Size > 268435456
			orderby item.File.Size descending
			select item).ToList();
		if (list.Count == 0)
		{
			return;
		}
		Directory.CreateDirectory(cacheFolder);
		long totalBytes = list.Sum<(FSDir, int, FSFile)>(((FSDir Parent, int Index, FSFile File) item) => item.File.Size);
		progress.Report($"Cache temporário: {list.Count} arquivo(s) grande(s), {StoragePreflightService.FormatBytes(totalBytes)}.");
		long totalWritten = 0L;
		Stopwatch reportTimer = Stopwatch.StartNew();
		for (int num = 0; num < list.Count; num++)
		{
			cancellationToken.ThrowIfCancellationRequested();
			(FSDir, int, FSFile) tuple = list[num];
			string text = tuple.Item3.FullPath().TrimStart('/').Replace('\\', '/');
			string text2 = ExtractionPath.CombineSafe(cacheFolder, text);
			Directory.CreateDirectory(Path.GetDirectoryName(text2));
			progress.Report($"Cacheando arquivo grande {num + 1}/{list.Count}: /{text} ({StoragePreflightService.FormatBytes(tuple.Item3.Size)}).");
			long fileWritten = 0L;
			using (FileStream inner = new FileStream(text2, FileMode.Create, FileAccess.Write, FileShare.None, 1048576, FileOptions.SequentialScan))
			{
				using ProgressWriteStream obj = new ProgressWriteStream(inner, delegate(int bytes)
				{
					cancellationToken.ThrowIfCancellationRequested();
					fileWritten += bytes;
					totalWritten += bytes;
					if (reportTimer.ElapsedMilliseconds >= 1000)
					{
						double value2 = ((totalBytes <= 0) ? 0.0 : Math.Clamp((double)totalWritten * 100.0 / (double)totalBytes, 0.0, 100.0));
						progress.Report($"Cache temporário: {StoragePreflightService.FormatBytes(totalWritten)} / {StoragePreflightService.FormatBytes(totalBytes)} ({value2:0.0}%).");
						reportTimer.Restart();
					}
				});
				tuple.Item3.Write(obj);
			}
			long length = new FileInfo(text2).Length;
			if (length != tuple.Item3.Size || fileWritten != tuple.Item3.Size)
			{
				throw new IOException($"Cache temporário incompleto para '/{text}' ({length:N0}/{tuple.Item3.Size:N0} bytes).");
			}
			FSFile value = new FSFile(text2)
			{
				name = tuple.Item3.name,
				Parent = tuple.Item1,
				LayoutPriority = tuple.Item3.LayoutPriority,
				Compress = tuple.Item3.Compress,
				PprKrakenCompression = tuple.Item3.PprKrakenCompression
			};
			tuple.Item1.Files[tuple.Item2] = value;
		}
		progress.Report("Cache temporário concluído.");
	}

	private static IEnumerable<(FSDir Parent, int Index, FSFile File)> EnumerateFiles(FSDir root)
	{
		for (int index = 0; index < root.Files.Count; index++)
		{
			yield return (Parent: root, Index: index, File: root.Files[index]);
		}
		foreach (FSDir dir in root.Dirs)
		{
			foreach (var item in EnumerateFiles(dir))
			{
				yield return item;
			}
		}
	}

	private static void CopyDirectory(FSDir source, string targetFolder, CancellationToken cancellationToken)
	{
		Directory.CreateDirectory(targetFolder);
		foreach (FSFile file in source.Files)
		{
			cancellationToken.ThrowIfCancellationRequested();
			using FileStream obj = new FileStream(Path.Combine(targetFolder, file.name), FileMode.Create, FileAccess.Write, FileShare.None, 1048576);
			file.Write(obj);
		}
		foreach (FSDir dir in source.Dirs)
		{
			cancellationToken.ThrowIfCancellationRequested();
			CopyDirectory(dir, Path.Combine(targetFolder, dir.name), cancellationToken);
		}
	}

	private static FSDir EnsureDirectory(FSDir root, string relativePath)
	{
		FSDir fSDir = root;
		string[] array = relativePath.Split('/', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
		foreach (string part in array)
		{
			FSDir fSDir2 = fSDir.Dirs.FirstOrDefault((FSDir dir) => string.Equals(dir.name, part, StringComparison.Ordinal));
			if (fSDir2 == null)
			{
				fSDir2 = new FSDir
				{
					name = part,
					Parent = fSDir
				};
				fSDir.Dirs.Add(fSDir2);
			}
			fSDir = fSDir2;
		}
		return fSDir;
	}

	private static void AddBytes(FSDir directory, string name, byte[] bytes)
	{
		directory.Files.RemoveAll((FSFile file) => string.Equals(file.name, name, StringComparison.Ordinal));
		directory.Files.Add(new FSFile(delegate(Stream destination)
		{
			destination.Write(bytes, 0, bytes.Length);
		}, name, bytes.Length)
		{
			Parent = directory
		});
	}

	private static byte[] BuildMinimalParamJson(BuildRequest request)
	{
		string text = ((request.ContentId.Length >= 16) ? request.ContentId.Substring(7, 9) : "PPSA00000");
		string text2 = (string.IsNullOrWhiteSpace(request.Title) ? text : request.Title);
		string canonical = ProsperoContentVersion.ParseOrDefault(request.Version).Canonical;
		JsonObject jsonObject = new JsonObject
		{
			["conceptId"] = "10000000",
			["contentId"] = request.ContentId,
			["masterVersion"] = "01.00",
			["requiredSystemSoftwareVersion"] = "00.00.00.00",
			["titleId"] = text,
			["localizedParameters"] = new JsonObject
			{
				["defaultLanguage"] = "en-US",
				["en-US"] = new JsonObject { ["titleName"] = text2 }
			},
			["applicationCategoryType"] = 0,
			["contentVersion"] = canonical
		};
		return Encoding.UTF8.GetBytes(jsonObject.ToJsonString(new JsonSerializerOptions
		{
			WriteIndented = true
		}));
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

	private static string ComposeOutputPath(string outputFolder, string contentId, string version)
	{
		string packageNameComponent = ProsperoContentVersion.ParseOrDefault(version).PackageNameComponent;
		return Path.Combine(outputFolder, $"{contentId}-A{packageNameComponent}-V{packageNameComponent}.pkg");
	}

	private static ProsperoVolumeType MapVolumeType(PackageBuildMode mode)
	{
		if (mode == PackageBuildMode.AdditionalContentData)
		{
			return ProsperoVolumeType.AdditionalContentData;
		}
		return ProsperoVolumeType.Application;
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
			if (!Path.GetFileName(Path.GetDirectoryName(text) ?? "").Equals("ps5-fpkg-builder-virtual", StringComparison.OrdinalIgnoreCase))
			{
				progress.Report("Pasta temporária preservada por segurança: " + text);
			}
			else if (Directory.Exists(text))
			{
				Directory.Delete(text, recursive: true);
				progress.Report("Pasta temporária virtual removida: " + text);
			}
		}
		catch (Exception ex)
		{
			progress.Report("Aviso: não foi possível remover a pasta temporária virtual: " + ex.Message);
		}
	}

	private static void TryDelete(string? path)
	{
		try
		{
			if (!string.IsNullOrWhiteSpace(path) && File.Exists(path))
			{
				File.Delete(path);
			}
		}
		catch
		{
		}
	}
}
