using System;
using System.Buffers.Binary;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Security.Cryptography;
using System.Text;
using System.Threading;
using System.Threading.Tasks;

namespace UFS2Tool;

public static class Ufs2Operations
{
	private const int BufferSize = 1048576;

	public static Task<Ufs2VerificationResult> VerifyAsync(string imagePath, IProgress<Ufs2Progress>? progress = null, CancellationToken cancellationToken = default(CancellationToken))
	{
		return Task.Run(() => Verify(imagePath, progress, cancellationToken), cancellationToken);
	}

	public static async Task ExtractAsync(string imagePath, string outputDirectory, IProgress<Ufs2Progress>? progress = null, CancellationToken cancellationToken = default(CancellationToken))
	{
		string destination = Path.GetFullPath(outputDirectory);
		if (Directory.Exists(destination) || File.Exists(destination))
		{
			throw new IOException("The extraction destination already exists: " + destination);
		}
		string temporary = destination + "." + Guid.NewGuid().ToString("N") + ".tmp";
		try
		{
			Directory.CreateDirectory(temporary);
			using Ufs2Volume volume = new Ufs2Volume(imagePath);
			foreach (Ufs2VolumeEntry item in from entry in volume.Entries
				where entry.IsDirectory
				orderby entry.Path.Count((char value) => value == '/')
				select entry)
			{
				Directory.CreateDirectory(ResolveOutput(temporary, item.Path));
			}
			Ufs2VolumeEntry[] array = volume.Entries.Where((Ufs2VolumeEntry entry) => !entry.IsDirectory).OrderBy<Ufs2VolumeEntry, string>((Ufs2VolumeEntry entry) => entry.Path, StringComparer.OrdinalIgnoreCase).ToArray();
			long total = array.Sum((Ufs2VolumeEntry entry) => entry.Size);
			long copied = 0L;
			byte[] buffer = new byte[1048576];
			Ufs2VolumeEntry[] array2 = array;
			foreach (Ufs2VolumeEntry ufs2VolumeEntry in array2)
			{
				cancellationToken.ThrowIfCancellationRequested();
				string path = ResolveOutput(temporary, ufs2VolumeEntry.Path);
				Directory.CreateDirectory(Path.GetDirectoryName(path));
				using Stream input = volume.OpenFile(ufs2VolumeEntry.Path);
				await using FileStream output = new FileStream(path, FileMode.CreateNew, FileAccess.Write, FileShare.None, 1048576, FileOptions.Asynchronous | FileOptions.SequentialScan);
				while (true)
				{
					int read = await input.ReadAsync(buffer, cancellationToken).ConfigureAwait(continueOnCapturedContext: false);
					if (read == 0)
					{
						break;
					}
					await output.WriteAsync(buffer.AsMemory(0, read), cancellationToken).ConfigureAwait(continueOnCapturedContext: false);
					copied += read;
					progress?.Report(new Ufs2Progress("Extracting FFPKG", copied, total));
				}
			}
			Directory.Move(temporary, destination);
		}
		catch
		{
			TryDeleteDirectory(temporary);
			throw;
		}
	}

	public static async Task<Ufs2VerificationResult> CreateFromDirectoryAsync(string sourceDirectory, string outputPath, string? volumeName = null, IProgress<Ufs2Progress>? progress = null, CancellationToken cancellationToken = default(CancellationToken), int blockSize = 32768, int fragmentSize = 4096, int bytesPerInode = 262144, int minFreePercent = 0)
	{
		string source = Path.GetFullPath(sourceDirectory);
		string output = Path.GetFullPath(outputPath);
		if (!Directory.Exists(source))
		{
			throw new DirectoryNotFoundException(source);
		}
		if (File.Exists(output))
		{
			throw new IOException("The output file already exists: " + output);
		}
		Directory.CreateDirectory(Path.GetDirectoryName(output));
		string temporary = output + "." + Guid.NewGuid().ToString("N") + ".tmp";
		try
		{
			progress?.Report(new Ufs2Progress("Creating UFS2 FFPKG", 0L, 1L));
			await Task.Run(delegate
			{
				cancellationToken.ThrowIfCancellationRequested();
				Ufs2ImageCreator ufs2ImageCreator = new Ufs2ImageCreator();
				ufs2ImageCreator.FilesystemFormat = 2;
				ufs2ImageCreator.SectorSize = 4096;
				ufs2ImageCreator.BlockSize = blockSize;
				ufs2ImageCreator.FragmentSize = fragmentSize;
				ufs2ImageCreator.BytesPerInode = bytesPerInode;
				ufs2ImageCreator.SizeSlackPercent = 2.0;
				ufs2ImageCreator.SizeSlackBytes = 2097152L;
				ufs2ImageCreator.MinFreePercent = minFreePercent;
				ufs2ImageCreator.SoftUpdates = false;
				ufs2ImageCreator.SoftUpdatesJournal = false;
				ufs2ImageCreator.OptimizationPreference = "space";
				ufs2ImageCreator.NoSnapDir = true;
				ufs2ImageCreator.VolumeName = SanitizeVolumeName(volumeName);
				ufs2ImageCreator.Output = TextWriter.Null;
				ufs2ImageCreator.ErrorOutput = TextWriter.Null;
				ufs2ImageCreator.CancellationToken = cancellationToken;
				ufs2ImageCreator.Progress = delegate(string stage, long completed, long total, string unit)
				{
					progress?.Report(new Ufs2Progress(stage, completed, total, unit));
				};
				ufs2ImageCreator.CreateImageFromDirectory(temporary, source, 0L);
				cancellationToken.ThrowIfCancellationRequested();
			}, cancellationToken).ConfigureAwait(continueOnCapturedContext: false);
			Ufs2VerificationResult verification = await VerifyAsync(temporary, progress, cancellationToken).ConfigureAwait(continueOnCapturedContext: false);
			await VerifySourceMatchesImageAsync(source, temporary, verification, progress, cancellationToken).ConfigureAwait(continueOnCapturedContext: false);
			File.Move(temporary, output);
			return verification with
			{
				ImagePath = output
			};
		}
		catch
		{
			TryDeleteFile(temporary);
			throw;
		}
	}

	public static async Task<Ufs2VerificationResult> RebuildWithEditsAsync(string imagePath, Action<string> editStaging, IProgress<Ufs2Progress>? progress = null, CancellationToken cancellationToken = default(CancellationToken))
	{
		ArgumentNullException.ThrowIfNull(editStaging, "editStaging");
		return await RebuildWithEditsAsync(imagePath, delegate(string staging, CancellationToken token)
		{
			token.ThrowIfCancellationRequested();
			editStaging(staging);
			token.ThrowIfCancellationRequested();
			return Task.CompletedTask;
		}, progress, cancellationToken).ConfigureAwait(continueOnCapturedContext: false);
	}

	public static async Task<Ufs2VerificationResult> RebuildWithEditsAsync(string imagePath, Func<string, CancellationToken, Task> editStaging, IProgress<Ufs2Progress>? progress = null, CancellationToken cancellationToken = default(CancellationToken))
	{
		ArgumentNullException.ThrowIfNull(editStaging, "editStaging");
		string image = Path.GetFullPath(imagePath);
		string path = Path.GetDirectoryName(image) ?? throw new IOException("The FFPKG has no parent directory.");
		string text = Guid.NewGuid().ToString("N");
		string staging = Path.Combine(path, ".PS5PKGTool-ffpkg-edit-" + text);
		string replacement = image + "." + text + ".rebuild";
		string backup = image + "." + text + ".backup";
		string volumeName;
		using (Ufs2Volume ufs2Volume = new Ufs2Volume(image))
		{
			volumeName = ufs2Volume.Superblock.VolumeName;
		}
		try
		{
			await ExtractAsync(image, staging, progress, cancellationToken).ConfigureAwait(continueOnCapturedContext: false);
			cancellationToken.ThrowIfCancellationRequested();
			await editStaging(staging, cancellationToken).ConfigureAwait(continueOnCapturedContext: false);
			cancellationToken.ThrowIfCancellationRequested();
			await CreateFromDirectoryAsync(staging, replacement, volumeName, progress, cancellationToken).ConfigureAwait(continueOnCapturedContext: false);
			File.Move(image, backup);
			try
			{
				File.Move(replacement, image);
				Ufs2VerificationResult result = await VerifyAsync(image, progress, cancellationToken).ConfigureAwait(continueOnCapturedContext: false);
				TryDeleteFile(backup);
				return result;
			}
			catch
			{
				if (File.Exists(image))
				{
					File.Delete(image);
				}
				if (File.Exists(backup))
				{
					File.Move(backup, image);
				}
				throw;
			}
		}
		finally
		{
			TryDeleteDirectory(staging);
			TryDeleteFile(replacement);
		}
	}

	public static async Task<Ufs2EditResult> ApplyEditsAsync(string imagePath, IReadOnlyList<Ufs2EditOperation> operations, IProgress<Ufs2Progress>? progress = null, CancellationToken cancellationToken = default(CancellationToken))
	{
		ArgumentNullException.ThrowIfNull(operations, "operations");
		if (operations.Count == 0)
		{
			throw new ArgumentException("At least one FFPKG edit is required.", "operations");
		}
		ValidateEditSources(operations);
		return new Ufs2EditResult(await RebuildWithEditsAsync(imagePath, (string staging, CancellationToken token) => ApplyStagedEditsAsync(staging, operations, progress, token), progress, cancellationToken).ConfigureAwait(continueOnCapturedContext: false), operations.Count);
	}

	public static string NormalizeImagePath(string path)
	{
		ArgumentException.ThrowIfNullOrWhiteSpace(path, "path");
		string[] array = path.Replace('\\', '/').Trim('/').Split('/', StringSplitOptions.RemoveEmptyEntries);
		if (array.Length == 0 || array.Any(delegate(string component)
		{
			bool flag = ((component == "." || component == "..") ? true : false);
			return flag || component.IndexOf('\0') >= 0 || component.Length > 255;
		}))
		{
			throw new ArgumentException("The FFPKG path is empty or unsafe.", "path");
		}
		return string.Join('/', array);
	}

	private static void ValidateEditSources(IReadOnlyList<Ufs2EditOperation> operations)
	{
		foreach (Ufs2EditOperation operation in operations)
		{
			NormalizeImagePath(operation.ImagePath);
			Ufs2EditKind kind = operation.Kind;
			if ((uint)kind <= 1u)
			{
				if (string.IsNullOrWhiteSpace(operation.SourcePath) || !File.Exists(operation.SourcePath))
				{
					throw new FileNotFoundException("The FFPKG edit source file does not exist.", operation.SourcePath);
				}
			}
			else if (operation.Kind == Ufs2EditKind.AddDirectoryTree && (string.IsNullOrWhiteSpace(operation.SourcePath) || !Directory.Exists(operation.SourcePath)))
			{
				throw new DirectoryNotFoundException(operation.SourcePath);
			}
		}
	}

	private static async Task ApplyStagedEditsAsync(string staging, IReadOnlyList<Ufs2EditOperation> operations, IProgress<Ufs2Progress>? progress, CancellationToken cancellationToken)
	{
		for (int index = 0; index < operations.Count; index++)
		{
			cancellationToken.ThrowIfCancellationRequested();
			Ufs2EditOperation ufs2EditOperation = operations[index];
			string text = ResolveOutput(staging, NormalizeImagePath(ufs2EditOperation.ImagePath));
			progress?.Report(new Ufs2Progress($"Applying FFPKG edit {index + 1:N0} of {operations.Count:N0}", index, operations.Count, "operations"));
			switch (ufs2EditOperation.Kind)
			{
			case Ufs2EditKind.ReplaceFile:
				if (!File.Exists(text))
				{
					throw new FileNotFoundException("The file to replace is not in the FFPKG.", ufs2EditOperation.ImagePath);
				}
				await CopyFileAtomicAsync(ufs2EditOperation.SourcePath, text, overwrite: true, cancellationToken).ConfigureAwait(continueOnCapturedContext: false);
				break;
			case Ufs2EditKind.AddFile:
				if (File.Exists(text) || Directory.Exists(text))
				{
					throw new IOException("The FFPKG target already exists: " + ufs2EditOperation.ImagePath);
				}
				Directory.CreateDirectory(Path.GetDirectoryName(text));
				await CopyFileAtomicAsync(ufs2EditOperation.SourcePath, text, overwrite: false, cancellationToken).ConfigureAwait(continueOnCapturedContext: false);
				break;
			case Ufs2EditKind.AddDirectory:
				if (File.Exists(text))
				{
					throw new IOException("A file already occupies: " + ufs2EditOperation.ImagePath);
				}
				Directory.CreateDirectory(text);
				break;
			case Ufs2EditKind.AddDirectoryTree:
				if (File.Exists(text) || Directory.Exists(text))
				{
					throw new IOException("The FFPKG target already exists: " + ufs2EditOperation.ImagePath);
				}
				await CopyDirectoryTreeAsync(ufs2EditOperation.SourcePath, text, cancellationToken).ConfigureAwait(continueOnCapturedContext: false);
				break;
			case Ufs2EditKind.Delete:
				if (File.Exists(text))
				{
					File.Delete(text);
					break;
				}
				if (Directory.Exists(text))
				{
					Directory.Delete(text, recursive: true);
					break;
				}
				throw new FileNotFoundException("The FFPKG entry to delete was not found.", ufs2EditOperation.ImagePath);
			default:
				throw new ArgumentOutOfRangeException("Kind");
			}
		}
	}

	private static async Task CopyFileAtomicAsync(string source, string target, bool overwrite, CancellationToken cancellationToken)
	{
		string temporary = target + "." + Guid.NewGuid().ToString("N") + ".copy";
		Directory.CreateDirectory(Path.GetDirectoryName(target));
		try
		{
			await using (FileStream input = new FileStream(source, FileMode.Open, FileAccess.Read, FileShare.Read, 1048576, FileOptions.Asynchronous | FileOptions.SequentialScan))
			{
				await using FileStream output = new FileStream(temporary, FileMode.CreateNew, FileAccess.Write, FileShare.None, 1048576, FileOptions.Asynchronous | FileOptions.SequentialScan);
				await input.CopyToAsync(output, 1048576, cancellationToken).ConfigureAwait(continueOnCapturedContext: false);
			}
			File.Move(temporary, target, overwrite);
		}
		finally
		{
			TryDeleteFile(temporary);
		}
	}

	private static async Task CopyDirectoryTreeAsync(string source, string target, CancellationToken cancellationToken)
	{
		Directory.CreateDirectory(target);
		EnumerationOptions enumerationOptions = new EnumerationOptions
		{
			RecurseSubdirectories = true,
			IgnoreInaccessible = false,
			AttributesToSkip = FileAttributes.ReparsePoint,
			ReturnSpecialDirectories = false
		};
		foreach (string item in Directory.EnumerateDirectories(source, "*", enumerationOptions))
		{
			cancellationToken.ThrowIfCancellationRequested();
			Directory.CreateDirectory(Path.Combine(target, Path.GetRelativePath(source, item)));
		}
		foreach (string item2 in Directory.EnumerateFiles(source, "*", enumerationOptions))
		{
			cancellationToken.ThrowIfCancellationRequested();
			string target2 = Path.Combine(target, Path.GetRelativePath(source, item2));
			await CopyFileAtomicAsync(item2, target2, overwrite: false, cancellationToken).ConfigureAwait(continueOnCapturedContext: false);
		}
	}

	private static Ufs2VerificationResult Verify(string imagePath, IProgress<Ufs2Progress>? progress, CancellationToken cancellationToken)
	{
		string fullPath = Path.GetFullPath(imagePath);
		using Ufs2Volume ufs2Volume = new Ufs2Volume(fullPath);
		Ufs2VolumeEntry[] array = ufs2Volume.Entries.Where((Ufs2VolumeEntry entry) => !entry.IsDirectory).OrderBy<Ufs2VolumeEntry, string>((Ufs2VolumeEntry entry) => entry.Path, StringComparer.Ordinal).ToArray();
		long num = array.Sum((Ufs2VolumeEntry entry) => entry.Size);
		long num2 = 0L;
		using IncrementalHash incrementalHash = IncrementalHash.CreateHash(HashAlgorithmName.SHA256);
		byte[] array2 = new byte[1048576];
		byte[] array3 = new byte[8];
		Ufs2VolumeEntry[] array4 = array;
		foreach (Ufs2VolumeEntry ufs2VolumeEntry in array4)
		{
			cancellationToken.ThrowIfCancellationRequested();
			incrementalHash.AppendData(Encoding.UTF8.GetBytes(ufs2VolumeEntry.Path));
			incrementalHash.AppendData((ReadOnlySpan<byte>)new byte[1] { 0 });
			BinaryPrimitives.WriteInt64LittleEndian(array3, ufs2VolumeEntry.Size);
			incrementalHash.AppendData(array3);
			using Stream stream = ufs2Volume.OpenFile(ufs2VolumeEntry.Path);
			while (true)
			{
				int num4 = stream.Read(array2, 0, array2.Length);
				if (num4 == 0)
				{
					break;
				}
				incrementalHash.AppendData(array2, 0, num4);
				num2 += num4;
				progress?.Report(new Ufs2Progress("Verifying FFPKG", num2, num));
				cancellationToken.ThrowIfCancellationRequested();
			}
		}
		using Ufs2Image ufs2Image = new Ufs2Image(fullPath, readOnly: true);
		Ufs2Image.FsckResult fsckResult = ufs2Image.FsckUfs();
		int count = fsckResult.Errors.Count;
		int count2 = fsckResult.Warnings.Count;
		if (count > 0)
		{
			throw new InvalidDataException($"UFS2 fsck reported {count:N0} error(s).");
		}
		Ufs2Superblock superblock = ufs2Volume.Superblock;
		return new Ufs2VerificationResult(fullPath, new FileInfo(fullPath).Length, "UFS2", superblock.VolumeName, superblock.BSize, superblock.FSize, array.Length, ufs2Volume.Entries.Count((Ufs2VolumeEntry entry) => entry.IsDirectory) + 1, num, Convert.ToHexString(incrementalHash.GetHashAndReset()).ToLowerInvariant(), count, count2);
	}

	private static async Task VerifySourceMatchesImageAsync(string sourceDirectory, string imagePath, Ufs2VerificationResult imageVerification, IProgress<Ufs2Progress>? progress, CancellationToken cancellationToken)
	{
		string fullPath = Path.GetFullPath(sourceDirectory);
		List<(string, string, long)> list = new List<(string, string, long)>();
		HashSet<string> hashSet = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
		Stack<string> stack = new Stack<string>();
		stack.Push(fullPath);
		while (stack.Count > 0)
		{
			cancellationToken.ThrowIfCancellationRequested();
			foreach (FileSystemInfo item in new DirectoryInfo(stack.Pop()).EnumerateFileSystemInfos("*", SearchOption.TopDirectoryOnly))
			{
				cancellationToken.ThrowIfCancellationRequested();
				if ((item.Attributes & FileAttributes.ReparsePoint) != FileAttributes.None)
				{
					throw new IOException("The source dump contains an unsupported reparse point: " + item.FullName);
				}
				string text = NormalizeManifestPath(Path.GetRelativePath(fullPath, item.FullName));
				if (item is DirectoryInfo directoryInfo)
				{
					if (!hashSet.Add(text))
					{
						throw new IOException("The source dump contains a duplicate directory path: " + text);
					}
					stack.Push(directoryInfo.FullName);
				}
				else if (item is FileInfo fileInfo)
				{
					list.Add((text, fileInfo.FullName, fileInfo.Length));
					if (list.Count > 2000000)
					{
						throw new IOException("The source dump exceeds the supported file-count limit.");
					}
				}
			}
		}
		using (Ufs2Volume ufs2Volume = new Ufs2Volume(imagePath))
		{
			Dictionary<string, Ufs2VolumeEntry> dictionary = ufs2Volume.Entries.Where((Ufs2VolumeEntry entry) => !entry.IsDirectory).ToDictionary<Ufs2VolumeEntry, string>((Ufs2VolumeEntry entry) => entry.Path, StringComparer.OrdinalIgnoreCase);
			HashSet<string> hashSet2 = (from entry in ufs2Volume.Entries
				where entry.IsDirectory
				select entry.Path).ToHashSet<string>(StringComparer.OrdinalIgnoreCase);
			if (dictionary.Count != list.Count)
			{
				throw new InvalidDataException($"Source comparison failed: the dump has {list.Count:N0} files but the FFPKG has {dictionary.Count:N0}.");
			}
			if (!hashSet.SetEquals(hashSet2))
			{
				throw new InvalidDataException("Source comparison failed: the FFPKG directory paths differ from the dump.");
			}
			foreach (var (text2, _, num) in list)
			{
				if (!dictionary.TryGetValue(text2, out var value))
				{
					throw new InvalidDataException("Source comparison failed: the FFPKG is missing " + text2 + ".");
				}
				if (value.Size != num)
				{
					throw new InvalidDataException($"Source comparison failed: {text2} is {num:N0} bytes in the dump and {value.Size:N0} bytes in the FFPKG.");
				}
			}
		}
		list.Sort(((string Path, string FullPath, long Size) left, (string Path, string FullPath, long Size) right) => StringComparer.Ordinal.Compare(left.Path, right.Path));
		long total = list.Sum<(string, string, long)>(((string Path, string FullPath, long Size) file) => file.Size);
		long hashed = 0L;
		byte[] buffer = new byte[1048576];
		byte[] sizeBytes = new byte[8];
		using IncrementalHash manifest = IncrementalHash.CreateHash(HashAlgorithmName.SHA256);
		foreach (var (s, path, value2) in list)
		{
			cancellationToken.ThrowIfCancellationRequested();
			manifest.AppendData(Encoding.UTF8.GetBytes(s));
			manifest.AppendData((ReadOnlySpan<byte>)new byte[1] { 0 });
			BinaryPrimitives.WriteInt64LittleEndian(sizeBytes, value2);
			manifest.AppendData(sizeBytes);
			await using FileStream input = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.Read, 1048576, FileOptions.Asynchronous | FileOptions.SequentialScan);
			while (true)
			{
				int num2 = await input.ReadAsync(buffer, cancellationToken).ConfigureAwait(continueOnCapturedContext: false);
				if (num2 != 0)
				{
					manifest.AppendData(buffer, 0, num2);
					hashed += num2;
					progress?.Report(new Ufs2Progress("Comparing source with FFPKG", hashed, total));
					continue;
				}
				break;
			}
		}
		if (!Convert.ToHexString(manifest.GetHashAndReset()).ToLowerInvariant().Equals(imageVerification.ManifestSha256, StringComparison.Ordinal))
		{
			throw new InvalidDataException("Source comparison failed: at least one FFPKG file differs from the dump.");
		}
		progress?.Report(new Ufs2Progress("Source and FFPKG match", total, total));
	}

	private static string NormalizeManifestPath(string path)
	{
		return path.Replace('\\', '/').Trim('/');
	}

	private static string ResolveOutput(string root, string relativePath)
	{
		string fullPath = Path.GetFullPath(Path.Combine(root, relativePath.Replace('/', Path.DirectorySeparatorChar)));
		string value = root.TrimEnd(Path.DirectorySeparatorChar) + Path.DirectorySeparatorChar;
		if (!fullPath.StartsWith(value, StringComparison.OrdinalIgnoreCase))
		{
			throw new InvalidDataException("A UFS2 extraction path leaves the destination.");
		}
		return fullPath;
	}

	private static string SanitizeVolumeName(string? value)
	{
		return new string((value ?? string.Empty).Where((char character) => character >= ' ' && character <= '~').Take(31).ToArray());
	}

	private static void TryDeleteFile(string path)
	{
		try
		{
			if (File.Exists(path))
			{
				File.Delete(path);
			}
		}
		catch (IOException)
		{
		}
		catch (UnauthorizedAccessException)
		{
		}
	}

	private static void TryDeleteDirectory(string path)
	{
		try
		{
			if (Directory.Exists(path))
			{
				Directory.Delete(path, recursive: true);
			}
		}
		catch (IOException)
		{
		}
		catch (UnauthorizedAccessException)
		{
		}
	}
}
