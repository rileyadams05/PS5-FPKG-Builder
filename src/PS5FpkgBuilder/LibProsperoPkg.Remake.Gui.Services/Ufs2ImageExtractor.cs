using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Threading;
using LibProsperoPkg.PFS;
using UFS2Tool;

namespace LibProsperoPkg.Remake.Gui.Services;

internal sealed class Ufs2ImageExtractor
{
	private sealed class Ufs2FileSource
	{
		private readonly Ufs2Superblock? superblock;

		private readonly Ufs2Inode? inode;

		private readonly byte[]? bytes;

		public Ufs2FileSource(Ufs2Superblock superblock, Ufs2Inode inode)
		{
			this.superblock = superblock;
			this.inode = inode;
		}

		public Ufs2FileSource(byte[] bytes)
		{
			this.bytes = bytes;
		}

		public Stream Open(string imagePath)
		{
			if (bytes != null)
			{
				return new MemoryStream(bytes, writable: false);
			}
			return new Ufs2FileStream(imagePath, superblock, inode);
		}
	}

	private const int BufferSize = 1048576;

	public ExtractionResult Extract(string imagePath, string outputFolder, IProgress<string> progress, CancellationToken cancellationToken)
	{
		Directory.CreateDirectory(outputFolder);
		using Ufs2Volume ufs2Volume = new Ufs2Volume(imagePath);
		Ufs2VolumeEntry[] array = ufs2Volume.Entries.ToArray();
		string virtualRoot = DetectVirtualRoot(array);
		if (!string.IsNullOrWhiteSpace(virtualRoot))
		{
			progress.Report("Raiz virtual FFPKG detectada: /" + virtualRoot);
		}
		List<(Ufs2VolumeEntry, string)> list = (from entry in array
			where !entry.IsDirectory
			select (Entry: entry, RelativePath: ToGameRelativePath(entry.Path, virtualRoot)) into item
			where item.RelativePath != null
			select item).OrderBy<(Ufs2VolumeEntry, string), string>(((Ufs2VolumeEntry Entry, string RelativePath) item) => item.RelativePath, StringComparer.OrdinalIgnoreCase).ToList();
		long num = list.Sum<(Ufs2VolumeEntry, string)>(((Ufs2VolumeEntry Entry, string RelativePath) file) => file.Entry.Size);
		progress.Report($"Extraindo {list.Count} arquivo(s) do FFPKG/UFS2 ({StoragePreflightService.FormatBytes(num)})...");
		long num2 = 0L;
		Stopwatch stopwatch = Stopwatch.StartNew();
		byte[] array2 = new byte[1048576];
		foreach (var item in list)
		{
			cancellationToken.ThrowIfCancellationRequested();
			string path = ExtractionPath.CombineSafe(outputFolder, item.Item2);
			Directory.CreateDirectory(Path.GetDirectoryName(path));
			using Stream stream = ufs2Volume.OpenFile(item.Item1.Path);
			using FileStream fileStream = new FileStream(path, FileMode.Create, FileAccess.Write, FileShare.None, 1048576, FileOptions.SequentialScan);
			while (true)
			{
				cancellationToken.ThrowIfCancellationRequested();
				int num3 = stream.Read(array2, 0, array2.Length);
				if (num3 == 0)
				{
					break;
				}
				fileStream.Write(array2, 0, num3);
				num2 += num3;
				if (stopwatch.ElapsedMilliseconds >= 1000)
				{
					double value = ((num <= 0) ? 0.0 : Math.Clamp((double)num2 * 100.0 / (double)num, 0.0, 100.0));
					progress.Report($"Extraindo FFPKG/UFS2: {StoragePreflightService.FormatBytes(num2)} / {StoragePreflightService.FormatBytes(num)} ({value:0.0}%).");
					stopwatch.Restart();
				}
			}
		}
		return new ExtractionResult(list.Count, num2);
	}

	public FSDir BuildVirtualTree(string imagePath, IProgress<string> progress, CancellationToken cancellationToken)
	{
		Ufs2VolumeEntry[] array;
		using (Ufs2Volume ufs2Volume = new Ufs2Volume(imagePath))
		{
			array = ufs2Volume.Entries.OrderBy<Ufs2VolumeEntry, string>((Ufs2VolumeEntry entry) => entry.Path, StringComparer.OrdinalIgnoreCase).ToArray();
		}
		string virtualRoot = DetectVirtualRoot(array);
		if (!string.IsNullOrWhiteSpace(virtualRoot))
		{
			progress.Report("Raiz virtual FFPKG detectada: /" + virtualRoot);
		}
		List<(Ufs2VolumeEntry, string)> list = (from entry in array
			where !entry.IsDirectory
			select (Entry: entry, RelativePath: ToGameRelativePath(entry.Path, virtualRoot)) into item
			where item.RelativePath != null
			select item).OrderBy<(Ufs2VolumeEntry, string), string>(((Ufs2VolumeEntry Entry, string RelativePath) item) => item.RelativePath, StringComparer.OrdinalIgnoreCase).ToList();
		long bytes = list.Sum<(Ufs2VolumeEntry, string)>(((Ufs2VolumeEntry Entry, string RelativePath) file) => file.Entry.Size);
		progress.Report($"Montagem virtual FFPKG/UFS2: {list.Count} arquivo(s), {StoragePreflightService.FormatBytes(bytes)}.");
		FSDir fSDir = new FSDir();
		foreach (Ufs2VolumeEntry item in array.Where((Ufs2VolumeEntry entry) => entry.IsDirectory))
		{
			cancellationToken.ThrowIfCancellationRequested();
			string text = ToGameRelativePath(item.Path, virtualRoot);
			if (!string.IsNullOrWhiteSpace(text))
			{
				EnsureDirectory(fSDir, text);
			}
		}
		Dictionary<string, Ufs2FileSource> dictionary = LoadFileSources(imagePath, list.Select<(Ufs2VolumeEntry, string), Ufs2VolumeEntry>(((Ufs2VolumeEntry Entry, string RelativePath) file) => file.Entry).ToList(), cancellationToken);
		foreach (var item2 in list)
		{
			cancellationToken.ThrowIfCancellationRequested();
			if (!dictionary.TryGetValue(item2.Item1.Path, out var source))
			{
				continue;
			}
			AddVirtualFile(fSDir, item2.Item2, item2.Item1.Size, delegate(Stream destination)
			{
				cancellationToken.ThrowIfCancellationRequested();
				using Stream stream = source.Open(imagePath);
				stream.CopyTo(destination, 1048576);
			});
		}
		return fSDir;
	}

	private static string DetectVirtualRoot(IEnumerable<Ufs2VolumeEntry> entries)
	{
		Ufs2VolumeEntry ufs2VolumeEntry = (from entry in entries
			where !entry.IsDirectory && (entry.Path.Equals("sce_sys/param.json", StringComparison.OrdinalIgnoreCase) || entry.Path.EndsWith("/sce_sys/param.json", StringComparison.OrdinalIgnoreCase))
			orderby entry.Path.Length
			select entry).ThenBy<Ufs2VolumeEntry, string>((Ufs2VolumeEntry entry) => entry.Path, StringComparer.OrdinalIgnoreCase).FirstOrDefault();
		if (ufs2VolumeEntry == null || ufs2VolumeEntry.Path.Length == "sce_sys/param.json".Length)
		{
			return string.Empty;
		}
		string path = ufs2VolumeEntry.Path;
		int num = "sce_sys/param.json".Length + 1;
		return path.Substring(0, path.Length - num).Replace('\\', '/').Trim('/');
	}

	private static string? ToGameRelativePath(string imagePath, string virtualRoot)
	{
		string text = imagePath.Replace('\\', '/').Trim('/');
		if (string.IsNullOrWhiteSpace(virtualRoot))
		{
			return text;
		}
		if (text.Equals(virtualRoot, StringComparison.OrdinalIgnoreCase))
		{
			return string.Empty;
		}
		if (!text.StartsWith(virtualRoot + "/", StringComparison.OrdinalIgnoreCase))
		{
			return null;
		}
		return text.Substring(virtualRoot.Length + 1);
	}

	private static Dictionary<string, Ufs2FileSource> LoadFileSources(string imagePath, IReadOnlyList<Ufs2VolumeEntry> files, CancellationToken cancellationToken)
	{
		Dictionary<string, Ufs2FileSource> dictionary = new Dictionary<string, Ufs2FileSource>(StringComparer.OrdinalIgnoreCase);
		using Ufs2Image ufs2Image = new Ufs2Image(imagePath, readOnly: true);
		foreach (Ufs2VolumeEntry file in files)
		{
			cancellationToken.ThrowIfCancellationRequested();
			Ufs2Inode ufs2Inode = ufs2Image.ReadInode(file.InodeNumber);
			if (ufs2Inode.IsSymlink)
			{
				dictionary[file.Path] = new Ufs2FileSource(ufs2Image.ReadFile(file.InodeNumber));
			}
			else if (ufs2Inode.IsRegularFile)
			{
				dictionary[file.Path] = new Ufs2FileSource(ufs2Image.Superblock, ufs2Inode);
			}
		}
		return dictionary;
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

	private static void AddVirtualFile(FSDir root, string relativePath, long length, Action<Stream> writer)
	{
		string text = relativePath.Replace('\\', '/').Trim('/');
		int num = text.LastIndexOf('/');
		FSDir fSDir = ((num >= 0) ? EnsureDirectory(root, text.Substring(0, num)) : root);
		string name = ((num >= 0) ? text.Substring(num + 1) : text);
		if (!string.IsNullOrWhiteSpace(name))
		{
			fSDir.Files.RemoveAll((FSFile file) => string.Equals(file.name, name, StringComparison.Ordinal));
			fSDir.Files.Add(new FSFile(writer, name, length)
			{
				Parent = fSDir
			});
		}
	}
}
