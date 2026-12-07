using System;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Threading;
using LibProsperoPkg.PFS;
using LibProsperoPkg.Remake.Gui.Models;

namespace LibProsperoPkg.Remake.Gui.Services;

internal sealed class AmprLz4FolderBuildService
{
	private readonly AmprLz4PackInspector inspector = new AmprLz4PackInspector();

	public bool CanBuildPreserved(string sourceFolder)
	{
		AmprLz4Info amprLz4Info = inspector.Inspect(sourceFolder);
		if ((object)amprLz4Info != null && amprLz4Info.IsComplete && amprLz4Info.EmulatorIndexExists)
		{
			return amprLz4Info.RuntimeLibraryExists;
		}
		return false;
	}

	public BuildOutcome Build(BuildRequest request, IProgress<string> progress, CancellationToken cancellationToken)
	{
		AmprLz4Info amprLz4Info = inspector.Inspect(request.SourceFolder);
		if ((object)amprLz4Info == null || !amprLz4Info.Detected)
		{
			throw new InvalidDataException("Pasta AMPR/LZ4 não detectada.");
		}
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
			throw new InvalidDataException("AMPR/LZ4 precisa de ampr_emu.index na raiz da pasta.");
		}
		if (!amprLz4Info.RuntimeLibraryExists)
		{
			throw new InvalidDataException("AMPR/LZ4 precisa de fakelib/libSceAmpr.sprx na pasta fonte.");
		}
		progress.Report($"AMPR/LZ4 preservado: {amprLz4Info.PackedFileCount:N0} arquivo(s) empacotado(s), {amprLz4Info.VolumeCount:N0} volume(s), {StoragePreflightService.FormatBytes(amprLz4Info.VolumeBytes)} em volumes.");
		foreach (string warning in amprLz4Info.Warnings)
		{
			progress.Report("Aviso AMPR/LZ4: " + warning);
		}
		FSDir root = BuildPreservedTree(request.SourceFolder, progress, cancellationToken);
		progress.Report("Gerando PKG AMPR/LZ4 preservando a árvore shadowmount...");
		return VirtualImageBuildService.BuildFromPreservedRoot(root, request, progress, cancellationToken);
	}

	private static FSDir BuildPreservedTree(string sourceFolder, IProgress<string> progress, CancellationToken cancellationToken)
	{
		string fullPath = Path.GetFullPath(sourceFolder);
		FSDir fSDir = new FSDir();
		long fileCount = 0L;
		long totalBytes = 0L;
		Stopwatch stopwatch = Stopwatch.StartNew();
		progress.Report("AMPR/LZ4: escaneando pasta preparada sem alterar fakelib/runtime...");
		Populate(fSDir, new DirectoryInfo(fullPath), cancellationToken, ref fileCount, ref totalBytes, stopwatch, progress);
		progress.Report($"AMPR/LZ4: árvore preservada pronta: {fileCount:N0} arquivo(s), {StoragePreflightService.FormatBytes(totalBytes)}.");
		return fSDir;
	}

	private static void Populate(FSDir target, DirectoryInfo source, CancellationToken cancellationToken, ref long fileCount, ref long totalBytes, Stopwatch stopwatch, IProgress<string> progress)
	{
		cancellationToken.ThrowIfCancellationRequested();
		foreach (FileInfo item2 in source.EnumerateFiles().OrderBy<FileInfo, string>((FileInfo fileInfo) => fileInfo.Name, StringComparer.Ordinal))
		{
			cancellationToken.ThrowIfCancellationRequested();
			FSFile item = new FSFile(item2.FullName)
			{
				name = item2.Name,
				Parent = target
			};
			target.Files.Add(item);
			fileCount++;
			totalBytes += item2.Length;
			if (stopwatch.ElapsedMilliseconds >= 1000)
			{
				progress.Report($"AMPR/LZ4: escaneados {fileCount:N0} arquivo(s), {StoragePreflightService.FormatBytes(totalBytes)}.");
				stopwatch.Restart();
			}
		}
		foreach (DirectoryInfo item3 in source.EnumerateDirectories().OrderBy<DirectoryInfo, string>((DirectoryInfo directoryInfo) => directoryInfo.Name, StringComparer.Ordinal))
		{
			cancellationToken.ThrowIfCancellationRequested();
			if ((item3.Attributes & FileAttributes.ReparsePoint) != FileAttributes.None)
			{
				progress.Report("Aviso AMPR/LZ4: ponto de nova análise ignorado: " + item3.FullName);
				continue;
			}
			FSDir fSDir = new FSDir
			{
				name = item3.Name,
				Parent = target
			};
			target.Dirs.Add(fSDir);
			Populate(fSDir, item3, cancellationToken, ref fileCount, ref totalBytes, stopwatch, progress);
		}
	}
}
