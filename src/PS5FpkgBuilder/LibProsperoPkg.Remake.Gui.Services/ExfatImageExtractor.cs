using System;
using System.Buffers.Binary;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Text;
using System.Threading;
using LibProsperoPkg.PFS;

namespace LibProsperoPkg.Remake.Gui.Services;

internal sealed class ExfatImageExtractor
{
	private sealed record ExfatGeometry(int BytesPerSector, int SectorsPerCluster, uint FatOffsetSectors, uint ClusterHeapOffsetSectors, uint ClusterCount, uint RootDirectoryCluster)
	{
		public int ClusterSize => BytesPerSector * SectorsPerCluster;
	}

	private sealed record ExfatEntry(string RelativePath, uint FirstCluster, long Length, bool NoFatChain, bool IsDirectory);

	private const uint FatEndOfChain = uint.MaxValue;

	private const byte EntryFile = 133;

	private const byte EntryStreamExtension = 192;

	private const byte EntryFileName = 193;

	private const byte EndOfDirectory = 0;

	private const byte SecondaryFlagNoFatChain = 2;

	private const ushort AttributeDirectory = 16;

	private static readonly byte[] ExfatSignature = Encoding.ASCII.GetBytes("EXFAT   ");

	public static bool LooksLikeExfat(string imagePath)
	{
		try
		{
			using FileStream stream = File.OpenRead(imagePath);
			return LooksLikeExfat(stream);
		}
		catch
		{
			return false;
		}
	}

	public ExtractionResult Extract(string imagePath, string outputFolder, IProgress<string> progress, CancellationToken cancellationToken)
	{
		using FileStream stream = File.OpenRead(imagePath);
		return Extract(stream, outputFolder, progress, cancellationToken);
	}

	public FSDir BuildVirtualTree(string imagePath, IProgress<string> progress, CancellationToken cancellationToken)
	{
		return BuildVirtualTree(() => File.OpenRead(imagePath), imagePath, progress, cancellationToken);
	}

	public FSDir BuildVirtualTree(Func<Stream> openStream, string sourceLabel, IProgress<string> progress, CancellationToken cancellationToken)
	{
		using Stream stream = openStream();
		ExfatGeometry geometry = ReadGeometry(stream);
		List<ExfatEntry> source = WalkDirectory(stream, geometry, geometry.RootDirectoryCluster, noFatChain: false, 0L, "").OrderBy<ExfatEntry, string>((ExfatEntry entry) => entry.RelativePath, StringComparer.OrdinalIgnoreCase).ToList();
		List<ExfatEntry> list = source.Where((ExfatEntry entry) => !entry.IsDirectory).ToList();
		long bytes = list.Sum((ExfatEntry exfatEntry) => exfatEntry.Length);
		progress.Report($"Montagem virtual exFAT: {list.Count} arquivo(s), {StoragePreflightService.FormatBytes(bytes)}.");
		FSDir fSDir = new FSDir();
		foreach (ExfatEntry item in source.Where((ExfatEntry entry) => entry.IsDirectory))
		{
			cancellationToken.ThrowIfCancellationRequested();
			EnsureDirectory(fSDir, item.RelativePath);
		}
		foreach (ExfatEntry file in list)
		{
			cancellationToken.ThrowIfCancellationRequested();
			AddVirtualFile(fSDir, file.RelativePath, file.Length, delegate(Stream destination)
			{
				using Stream stream2 = openStream();
				foreach (byte[] item2 in ReadFile(stream2, geometry, file))
				{
					cancellationToken.ThrowIfCancellationRequested();
					destination.Write(item2);
				}
			});
		}
		return fSDir;
	}

	public static bool LooksLikeExfat(Stream stream)
	{
		if (!stream.CanSeek)
		{
			return false;
		}
		long position = stream.Position;
		try
		{
			Span<byte> buffer = stackalloc byte[11];
			stream.Position = 0L;
			return stream.Read(buffer) == buffer.Length && ((ReadOnlySpan<byte>)buffer.Slice(3, ExfatSignature.Length)).SequenceEqual((ReadOnlySpan<byte>)ExfatSignature);
		}
		catch
		{
			return false;
		}
		finally
		{
			stream.Position = position;
		}
	}

	public ExtractionResult Extract(Stream stream, string outputFolder, IProgress<string> progress, CancellationToken cancellationToken)
	{
		ExfatGeometry exfatGeometry = ReadGeometry(stream);
		List<ExfatEntry> list = (from entry in WalkDirectory(stream, exfatGeometry, exfatGeometry.RootDirectoryCluster, noFatChain: false, 0L, "")
			where !entry.IsDirectory
			select entry).OrderBy<ExfatEntry, string>((ExfatEntry entry) => entry.RelativePath, StringComparer.OrdinalIgnoreCase).ToList();
		Directory.CreateDirectory(outputFolder);
		long num = list.Sum((ExfatEntry file) => file.Length);
		progress.Report($"Extraindo {list.Count} arquivo(s) do exFAT ({StoragePreflightService.FormatBytes(num)})...");
		long num2 = 0L;
		Stopwatch stopwatch = Stopwatch.StartNew();
		foreach (ExfatEntry item in list)
		{
			cancellationToken.ThrowIfCancellationRequested();
			string path = ExtractionPath.CombineSafe(outputFolder, item.RelativePath);
			Directory.CreateDirectory(Path.GetDirectoryName(path));
			using FileStream fileStream = File.Create(path);
			foreach (byte[] item2 in ReadFile(stream, exfatGeometry, item))
			{
				cancellationToken.ThrowIfCancellationRequested();
				fileStream.Write(item2);
				num2 += item2.Length;
				if (stopwatch.ElapsedMilliseconds >= 1000)
				{
					progress.Report("Extraindo exFAT: " + FormatProgress(num2, num));
					stopwatch.Restart();
				}
			}
		}
		progress.Report("Extração exFAT concluída: " + FormatProgress(num2, num));
		return new ExtractionResult(list.Count, num2);
	}

	private static string FormatProgress(long bytesWritten, long totalBytes)
	{
		if (totalBytes <= 0)
		{
			return StoragePreflightService.FormatBytes(bytesWritten);
		}
		double value = Math.Clamp((double)bytesWritten * 100.0 / (double)totalBytes, 0.0, 100.0);
		return $"{StoragePreflightService.FormatBytes(bytesWritten)} / {StoragePreflightService.FormatBytes(totalBytes)} ({value:0.0}%)";
	}

	private static ExfatGeometry ReadGeometry(Stream stream)
	{
		Span<byte> buffer = stackalloc byte[512];
		stream.Position = 0L;
		if (stream.Read(buffer) < buffer.Length)
		{
			throw new InvalidDataException("Imagem pequena demais para conter um setor de boot exFAT.");
		}
		if (!((ReadOnlySpan<byte>)buffer.Slice(3, ExfatSignature.Length)).SequenceEqual((ReadOnlySpan<byte>)ExfatSignature))
		{
			throw new InvalidDataException("Assinatura exFAT não encontrada.");
		}
		if (BinaryPrimitives.ReadUInt16LittleEndian(buffer.Slice(510, 2)) != 43605)
		{
			throw new InvalidDataException("Assinatura de boot exFAT inválida.");
		}
		byte b = buffer[108];
		if ((b < 9 || b > 12) ? true : false)
		{
			throw new InvalidDataException($"Tamanho de setor exFAT não suportado: shift {b}.");
		}
		return new ExfatGeometry(1 << (int)b, 1 << (int)buffer[109], BinaryPrimitives.ReadUInt32LittleEndian(buffer.Slice(80, 4)), BinaryPrimitives.ReadUInt32LittleEndian(buffer.Slice(88, 4)), BinaryPrimitives.ReadUInt32LittleEndian(buffer.Slice(92, 4)), BinaryPrimitives.ReadUInt32LittleEndian(buffer.Slice(96, 4)));
	}

	private static IReadOnlyList<ExfatEntry> WalkDirectory(Stream stream, ExfatGeometry geometry, uint firstCluster, bool noFatChain, long length, string relativeDirectory)
	{
		List<ExfatEntry> list = new List<ExfatEntry>();
		List<byte[]> list2 = ReadDirectoryEntries(stream, geometry, firstCluster, noFatChain, length);
		int num = 0;
		while (num < list2.Count)
		{
			byte[] array = list2[num];
			if (array[0] != 133)
			{
				num++;
				continue;
			}
			byte b = array[1];
			ushort num2 = BinaryPrimitives.ReadUInt16LittleEndian(array.AsSpan(4, 2));
			byte[][] array2 = list2.Skip(num + 1).Take(b).ToArray();
			num += 1 + b;
			if (array2.Length == 0 || array2[0][0] != 192)
			{
				continue;
			}
			byte[] obj = array2[0];
			byte b2 = obj[1];
			byte b3 = obj[3];
			uint firstCluster2 = BinaryPrimitives.ReadUInt32LittleEndian(obj.AsSpan(20, 4));
			long length2 = (long)BinaryPrimitives.ReadUInt64LittleEndian(obj.AsSpan(24, 8));
			bool noFatChain2 = (b2 & 2) != 0;
			List<byte> list3 = new List<byte>(b * 30);
			foreach (byte[] item2 in array2.Skip(1))
			{
				if (item2[0] == 193)
				{
					list3.AddRange(item2.Skip(2).Take(30));
				}
			}
			string text = Encoding.Unicode.GetString(list3.ToArray());
			if (text.Length > b3)
			{
				text = text.Substring(0, b3);
			}
			bool flag = (num2 & 0x10) != 0;
			string text2 = (string.IsNullOrWhiteSpace(relativeDirectory) ? text : (relativeDirectory + "/" + text));
			ExfatEntry item = new ExfatEntry(text2, firstCluster2, length2, noFatChain2, flag);
			list.Add(item);
			if (flag)
			{
				list.AddRange(WalkDirectory(stream, geometry, firstCluster2, noFatChain2, length2, text2));
			}
		}
		return list;
	}

	private static List<byte[]> ReadDirectoryEntries(Stream stream, ExfatGeometry geometry, uint firstCluster, bool noFatChain, long length)
	{
		List<byte[]> list = new List<byte[]>();
		foreach (uint item in IterateClusters(stream, geometry, firstCluster, noFatChain, length))
		{
			stream.Position = ClusterByteOffset(geometry, item);
			byte[] array = new byte[geometry.ClusterSize];
			int num = stream.Read(array, 0, array.Length);
			for (int i = 0; i + 32 <= num; i += 32)
			{
				byte[] array2 = array.Skip(i).Take(32).ToArray();
				if (array2[0] == 0)
				{
					return list;
				}
				list.Add(array2);
			}
		}
		return list;
	}

	private static IEnumerable<byte[]> ReadFile(Stream stream, ExfatGeometry geometry, ExfatEntry entry)
	{
		long remaining = entry.Length;
		foreach (uint item in IterateClusters(stream, geometry, entry.FirstCluster, entry.NoFatChain, entry.Length))
		{
			if (remaining > 0)
			{
				stream.Position = ClusterByteOffset(geometry, item);
				byte[] array = new byte[(int)Math.Min(geometry.ClusterSize, remaining)];
				int num = stream.Read(array, 0, array.Length);
				if (num <= 0)
				{
					throw new EndOfStreamException("Arquivo exFAT truncado: " + entry.RelativePath);
				}
				remaining -= num;
				if (num == array.Length)
				{
					yield return array;
				}
				else
				{
					yield return array.Take(num).ToArray();
				}
				continue;
			}
			yield break;
		}
		if (remaining > 0)
		{
			throw new EndOfStreamException("Arquivo exFAT truncado: " + entry.RelativePath);
		}
	}

	private static IEnumerable<uint> IterateClusters(Stream stream, ExfatGeometry geometry, uint firstCluster, bool noFatChain, long length)
	{
		if (firstCluster < 2)
		{
			yield break;
		}
		if (noFatChain)
		{
			if (length > 0)
			{
				long count = (length + geometry.ClusterSize - 1) / geometry.ClusterSize;
				for (uint i = 0u; i < count; i++)
				{
					yield return firstCluster + i;
				}
			}
			yield break;
		}
		long remaining = ((length > 0) ? ((length + geometry.ClusterSize - 1) / geometry.ClusterSize) : (-1));
		uint cluster = firstCluster;
		int seen = 0;
		while (cluster >= 2 && cluster < uint.MaxValue)
		{
			yield return cluster;
			seen++;
			if (remaining > 0 && seen >= remaining)
			{
				break;
			}
			if (seen > geometry.ClusterCount + 2)
			{
				throw new InvalidDataException("Cadeia de clusters exFAT excedeu o tamanho do volume.");
			}
			stream.Position = geometry.FatOffsetSectors * geometry.BytesPerSector + (long)cluster * 4L;
			byte[] array = new byte[4];
			if (stream.Read(array, 0, array.Length) != array.Length)
			{
				throw new EndOfStreamException("FAT exFAT truncada.");
			}
			cluster = BinaryPrimitives.ReadUInt32LittleEndian(array);
		}
	}

	private static long ClusterByteOffset(ExfatGeometry geometry, uint cluster)
	{
		return (geometry.ClusterHeapOffsetSectors + ((long)cluster - 2L) * geometry.SectorsPerCluster) * geometry.BytesPerSector;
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
