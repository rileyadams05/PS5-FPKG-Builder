using System;
using System.Collections.Generic;
using System.IO;
using System.IO.Compression;
using System.IO.MemoryMappedFiles;
using System.Linq;
using System.Text;
using System.Threading;
using LibProsperoPkg.PFS;

namespace LibProsperoPkg.Remake.Gui.Services;

internal sealed class PfsImageExtractor
{
	private readonly record struct PfsInode(ushort Mode, uint Flags, long Size, long SizeCompressed, uint Blocks, int[] Db)
	{
		public bool IsDir => (Mode & 0x4000) != 0;

		public bool IsFile => (Mode & 0x8000) != 0;

		public bool IsCompressed => (Flags & 1) != 0;

		public long StoredSize
		{
			get
			{
				if (!IsCompressed)
				{
					return SizeCompressed;
				}
				return Size;
			}
		}

		public long LogicalSize
		{
			get
			{
				if (!IsCompressed)
				{
					return Size;
				}
				return SizeCompressed;
			}
		}
	}

	private readonly record struct DirEntry(string? Name, int TypeCode, uint InodeNumber);

	private sealed class EmbeddedPfsFileStream : Stream
	{
		private readonly FileStream outer;

		private readonly long baseOffset;

		private readonly long length;

		private readonly bool compressed;

		private readonly int logicalBlockSize;

		private readonly long[] offsets;

		private long position;

		private long cachedBlockIndex = -1L;

		private byte[]? cachedBlock;

		public override bool CanRead => true;

		public override bool CanSeek => true;

		public override bool CanWrite => false;

		public override long Length => length;

		public override long Position
		{
			get
			{
				return position;
			}
			set
			{
				Seek(value, SeekOrigin.Begin);
			}
		}

		public EmbeddedPfsFileStream(FileStream outer, long baseOffset, long logicalSize, bool compressed)
		{
			this.outer = outer;
			this.baseOffset = baseOffset;
			length = Math.Max(0L, logicalSize);
			this.compressed = compressed;
			if (compressed)
			{
				byte[] data = ReadBytes(outer, baseOffset, 48);
				uint num = ReadUInt32LE(data, 0);
				int num2 = ReadInt32LE(data, 12);
				long num3 = ReadInt64LE(data, 24);
				long num4 = ReadInt64LE(data, 40);
				if (num != 1129530960 || num2 != 65536)
				{
					throw new InvalidDataException("PFSC interno inválido.");
				}
				logicalBlockSize = num2;
				long num5 = num4 / num2;
				if (num5 <= 0 || num5 > 2000000)
				{
					throw new InvalidDataException("Quantidade de blocos PFSC inválida.");
				}
				byte[] data2 = ReadBytes(outer, baseOffset + num3, (int)((num5 + 1) * 8));
				offsets = new long[num5 + 1];
				for (int i = 0; i <= num5; i++)
				{
					offsets[i] = ReadInt64LE(data2, i * 8);
				}
			}
			else
			{
				logicalBlockSize = 1048576;
				offsets = Array.Empty<long>();
			}
		}

		public override long Seek(long offset, SeekOrigin origin)
		{
			long num = origin switch
			{
				SeekOrigin.Begin => offset, 
				SeekOrigin.Current => position + offset, 
				SeekOrigin.End => length + offset, 
				_ => throw new ArgumentOutOfRangeException("origin"), 
			};
			if (num < 0)
			{
				throw new IOException("Seek antes do início da stream.");
			}
			position = num;
			return position;
		}

		public override int Read(byte[] buffer, int offset, int count)
		{
			if (position >= length)
			{
				return 0;
			}
			count = (int)Math.Min(count, length - position);
			int num = 0;
			while (count > 0)
			{
				if (!compressed)
				{
					outer.Seek(baseOffset + position, SeekOrigin.Begin);
					int num2 = outer.Read(buffer, offset, count);
					if (num2 <= 0)
					{
						break;
					}
					position += num2;
					offset += num2;
					count -= num2;
					num += num2;
					continue;
				}
				long num3 = position / logicalBlockSize;
				int num4 = (int)(position - num3 * logicalBlockSize);
				byte[] block = GetBlock(num3);
				int num5 = Math.Min(block.Length - num4, count);
				if (num5 <= 0)
				{
					break;
				}
				Array.Copy(block, num4, buffer, offset, num5);
				position += num5;
				offset += num5;
				count -= num5;
				num += num5;
			}
			return num;
		}

		private byte[] GetBlock(long index)
		{
			if (cachedBlock != null && cachedBlockIndex == index)
			{
				return cachedBlock;
			}
			if (index < 0 || index + 1 >= offsets.Length)
			{
				throw new IOException("Bloco PFSC fora dos limites.");
			}
			long num = offsets[index];
			long num2 = offsets[index + 1] - num;
			if (num2 < 0 || num2 > int.MaxValue)
			{
				throw new IOException("Offsets PFSC inválidos.");
			}
			byte[] array = ReadBytes(outer, baseOffset + num, (int)num2);
			cachedBlock = DecodeStoredBlock(array, 0, array.Length, logicalBlockSize);
			cachedBlockIndex = index;
			return cachedBlock;
		}

		public override void Flush()
		{
		}

		protected override void Dispose(bool disposing)
		{
			if (disposing)
			{
				outer.Dispose();
			}
			base.Dispose(disposing);
		}

		public override void SetLength(long value)
		{
			throw new NotSupportedException();
		}

		public override void Write(byte[] buffer, int offset, int count)
		{
			throw new NotSupportedException();
		}
	}

	private const long PfsMagic = 20130315L;

	private const uint PfscMagic = 1129530960u;

	private const int PfsModeSigned = 1;

	private const int PfsModeEncrypted = 4;

	private const int InodeModeDir = 16384;

	private const int InodeModeFile = 32768;

	private const int InodeFlagCompressed = 1;

	private const int InodeD32Size = 168;

	private const int MaxDirectBlocks = 12;

	private const int DirentTypeFile = 2;

	private const int PfscHeaderSize = 48;

	private const int PfscLogicalBlockSize = 65536;

	private const long MaxDirPayload = 16777216L;

	public ExtractionResult Extract(string imagePath, string outputFolder, string workFolder, IProgress<string> progress, CancellationToken cancellationToken)
	{
		string text = imagePath;
		if (ProsperoPfsImage.IsEncrypted(imagePath))
		{
			Directory.CreateDirectory(workFolder);
			text = Path.Combine(workFolder, Path.GetFileNameWithoutExtension(imagePath) + ".decrypted.ffpfs");
			progress.Report("PFS criptografado detectado; criando cópia descriptografada com chave padrão da LibProsperoPkg.");
			ProsperoPfsImage.Decrypt(imagePath, text, new ProsperoPfsImageOptions(), progress.Report);
		}
		Directory.CreateDirectory(outputFolder);
		ExtractionResult extractionResult = TryExtractInnerExfat(text, outputFolder, progress, cancellationToken);
		if (extractionResult != null)
		{
			return extractionResult;
		}
		using MemoryMappedFile memoryMappedFile = MemoryMappedFile.CreateFromFile(text, FileMode.Open, null, 0L, MemoryMappedFileAccess.Read);
		using MemoryMappedViewAccessor r = memoryMappedFile.CreateViewAccessor(0L, 0L, MemoryMappedFileAccess.Read);
		List<PfsReader.File> list = new PfsReader(r, 0uL, Array.Empty<byte>(), Array.Empty<byte>(), Array.Empty<byte>()).GetAllFiles().OrderBy<PfsReader.File, string>((PfsReader.File file) => file.FullName, StringComparer.OrdinalIgnoreCase).ToList();
		progress.Report($"Extraindo {list.Count} arquivo(s) do PFS...");
		long num = 0L;
		int num2 = 0;
		List<string> list2 = new List<string>();
		foreach (PfsReader.File item in list)
		{
			cancellationToken.ThrowIfCancellationRequested();
			string text2 = NormalizePfsPath(item.FullName);
			if (!string.IsNullOrWhiteSpace(text2))
			{
				string text3 = ExtractionPath.CombineSafe(outputFolder, text2);
				Directory.CreateDirectory(Path.GetDirectoryName(text3));
				item.Save(text3, decompress: true);
				num += new FileInfo(text3).Length;
				num2++;
				list2.Add(text3);
			}
		}
		if (list2.Count == 1 && ExfatImageExtractor.LooksLikeExfat(list2[0]))
		{
			string text4 = list2[0];
			progress.Report("PFS contém uma imagem exFAT interna; extraindo a segunda camada...");
			ExtractionResult result = new ExfatImageExtractor().Extract(text4, outputFolder, progress, cancellationToken);
			try
			{
				File.Delete(text4);
			}
			catch (Exception ex)
			{
				progress.Report("Aviso: não foi possível remover a imagem exFAT intermediária: " + ex.Message);
			}
			return result;
		}
		return new ExtractionResult(num2, num);
	}

	public FSDir? TryBuildVirtualTree(string imagePath, IProgress<string> progress, CancellationToken cancellationToken)
	{
		if (ProsperoPfsImage.IsEncrypted(imagePath))
		{
			progress.Report("PFS criptografado detectado; usando extração temporária como fallback.");
			return null;
		}
		FSDir fSDir = TryBuildInnerExfatVirtualTree(imagePath, progress, cancellationToken);
		if (fSDir != null)
		{
			return fSDir;
		}
		try
		{
			using MemoryMappedFile memoryMappedFile = MemoryMappedFile.CreateFromFile(imagePath, FileMode.Open, null, 0L, MemoryMappedFileAccess.Read);
			using MemoryMappedViewAccessor r = memoryMappedFile.CreateViewAccessor(0L, 0L, MemoryMappedFileAccess.Read);
			var list = (from file2 in new PfsReader(r, 0uL, Array.Empty<byte>(), Array.Empty<byte>(), Array.Empty<byte>()).GetAllFiles()
				select new
				{
					RelativePath = NormalizePfsPath(file2.FullName),
					LogicalSize = (file2.flags.HasFlag(InodeFlags.compressed) ? file2.compressed_size : file2.size)
				} into anon
				where !string.IsNullOrWhiteSpace(anon.RelativePath)
				select anon).OrderBy(anon => anon.RelativePath, StringComparer.OrdinalIgnoreCase).ToList();
			progress.Report($"Montagem virtual PFS: {list.Count} arquivo(s), {StoragePreflightService.FormatBytes(list.Sum(anon => anon.LogicalSize))}.");
			FSDir fSDir2 = new FSDir();
			foreach (var file in list)
			{
				cancellationToken.ThrowIfCancellationRequested();
				AddVirtualFile(fSDir2, file.RelativePath, file.LogicalSize, delegate(Stream destination)
				{
					using MemoryMappedFile memoryMappedFile2 = MemoryMappedFile.CreateFromFile(imagePath, FileMode.Open, null, 0L, MemoryMappedFileAccess.Read);
					using MemoryMappedViewAccessor r2 = memoryMappedFile2.CreateViewAccessor(0L, 0L, MemoryMappedFileAccess.Read);
					(new PfsReader(r2, 0uL, Array.Empty<byte>(), Array.Empty<byte>(), Array.Empty<byte>()).GetFile(file.RelativePath) ?? throw new FileNotFoundException("Arquivo PFS virtual não encontrado: " + file.RelativePath)).CopyTo(destination, decompress: true);
				});
			}
			return fSDir2;
		}
		catch (Exception ex)
		{
			progress.Report("Montagem virtual PFS indisponível; usando extração temporária. Motivo: " + ex.Message);
			return null;
		}
	}

	private static ExtractionResult? TryExtractInnerExfat(string imagePath, string outputFolder, IProgress<string> progress, CancellationToken cancellationToken)
	{
		try
		{
			using FileStream fileStream = new FileStream(imagePath, FileMode.Open, FileAccess.Read, FileShare.Read, 65536);
			if (fileStream.Length < 1024)
			{
				return null;
			}
			byte[] data = ReadBytes(fileStream, 0L, 1024);
			long num = ReadInt64LE(data, 8);
			ushort num2 = ReadUInt16LE(data, 28);
			uint num3 = ReadUInt32LE(data, 32);
			long num4 = ReadInt64LE(data, 48);
			long num5 = ReadInt64LE(data, 64);
			if (num != 20130315 || num3 < 4096 || num3 > 1048576 || (num3 & (num3 - 1)) != 0 || num4 <= 0 || num4 > 10000000 || num5 <= 0 || num5 > 1000000)
			{
				return null;
			}
			if ((num2 & 1) != 0 || (num2 & 4) != 0)
			{
				return null;
			}
			PfsInode[] inodes = ReadInodeTable(fileStream, num3, num4, num5);
			if (inodes.Length == 0)
			{
				return null;
			}
			long offset = (1 + num5) * num3;
			DirEntry dirEntry = ParseDirents(ReadBytes(fileStream, offset, (int)Math.Min(num3, 16777216L))).FirstOrDefault((DirEntry entry) => string.Equals(entry.Name, "uroot", StringComparison.Ordinal));
			if (dirEntry.Name == null || dirEntry.InodeNumber >= inodes.Length || !inodes[dirEntry.InodeNumber].IsDir)
			{
				return null;
			}
			List<DirEntry> list = (from entry in ParseDirents(ReadDirPayload(fileStream, inodes[dirEntry.InodeNumber], num3))
				where entry.TypeCode == 2 && entry.InodeNumber < inodes.Length
				select entry).ToList();
			if (list.Count != 1)
			{
				return null;
			}
			PfsInode pfsInode = inodes[list[0].InodeNumber];
			if (!pfsInode.IsFile || pfsInode.Db[0] < 0 || pfsInode.LogicalSize <= 0)
			{
				return null;
			}
			using EmbeddedPfsFileStream stream = new EmbeddedPfsFileStream(fileStream, pfsInode.Db[0] * num3, pfsInode.LogicalSize, pfsInode.IsCompressed);
			if (!ExfatImageExtractor.LooksLikeExfat(stream))
			{
				return null;
			}
			progress.Report("PFS contém uma imagem exFAT interna; extraindo em modo deep sem arquivo intermediário...");
			return new ExfatImageExtractor().Extract(stream, outputFolder, progress, cancellationToken);
		}
		catch
		{
			return null;
		}
	}

	private static FSDir? TryBuildInnerExfatVirtualTree(string imagePath, IProgress<string> progress, CancellationToken cancellationToken)
	{
		try
		{
			using FileStream fileStream = new FileStream(imagePath, FileMode.Open, FileAccess.Read, FileShare.Read, 65536);
			if (fileStream.Length < 1024)
			{
				return null;
			}
			byte[] data = ReadBytes(fileStream, 0L, 1024);
			long num = ReadInt64LE(data, 8);
			ushort num2 = ReadUInt16LE(data, 28);
			uint num3 = ReadUInt32LE(data, 32);
			long num4 = ReadInt64LE(data, 48);
			long num5 = ReadInt64LE(data, 64);
			if (num != 20130315 || num3 < 4096 || num3 > 1048576 || (num3 & (num3 - 1)) != 0 || num4 <= 0 || num4 > 10000000 || num5 <= 0 || num5 > 1000000)
			{
				return null;
			}
			if ((num2 & 1) != 0 || (num2 & 4) != 0)
			{
				return null;
			}
			PfsInode[] inodes = ReadInodeTable(fileStream, num3, num4, num5);
			if (inodes.Length == 0)
			{
				return null;
			}
			long offset = (1 + num5) * num3;
			DirEntry dirEntry = ParseDirents(ReadBytes(fileStream, offset, (int)Math.Min(num3, 16777216L))).FirstOrDefault((DirEntry entry) => string.Equals(entry.Name, "uroot", StringComparison.Ordinal));
			if (dirEntry.Name == null || dirEntry.InodeNumber >= inodes.Length || !inodes[dirEntry.InodeNumber].IsDir)
			{
				return null;
			}
			List<DirEntry> list = (from entry in ParseDirents(ReadDirPayload(fileStream, inodes[dirEntry.InodeNumber], num3))
				where entry.TypeCode == 2 && entry.InodeNumber < inodes.Length
				select entry).ToList();
			if (list.Count != 1)
			{
				return null;
			}
			PfsInode inner = inodes[list[0].InodeNumber];
			if (!inner.IsFile || inner.Db[0] < 0 || inner.LogicalSize <= 0)
			{
				return null;
			}
			long baseOffset = inner.Db[0] * num3;
			using EmbeddedPfsFileStream stream = new EmbeddedPfsFileStream(fileStream, baseOffset, inner.LogicalSize, inner.IsCompressed);
			if (!ExfatImageExtractor.LooksLikeExfat(stream))
			{
				return null;
			}
			progress.Report("PFS contém uma imagem exFAT interna; montando virtualmente sem extrair.");
			return new ExfatImageExtractor().BuildVirtualTree(() => new EmbeddedPfsFileStream(new FileStream(imagePath, FileMode.Open, FileAccess.Read, FileShare.Read, 65536), baseOffset, inner.LogicalSize, inner.IsCompressed), imagePath + "::exfat", progress, cancellationToken);
		}
		catch
		{
			return null;
		}
	}

	private static string NormalizePfsPath(string path)
	{
		string text = path.Replace('\\', '/').Trim('/');
		if (text.StartsWith("uroot/", StringComparison.OrdinalIgnoreCase))
		{
			text = text.Substring(6);
		}
		return text;
	}

	private static PfsInode[] ReadInodeTable(FileStream stream, uint blockSize, long dinodeCount, long dinodeBlockCount)
	{
		int num = (int)(blockSize / 168);
		if (num <= 0)
		{
			return Array.Empty<PfsInode>();
		}
		PfsInode[] array = new PfsInode[dinodeCount];
		long num2 = 0L;
		for (long num3 = 0L; num3 < dinodeBlockCount; num3++)
		{
			if (num2 >= dinodeCount)
			{
				break;
			}
			byte[] array2 = ReadBytes(stream, (1 + num3) * blockSize, (int)blockSize);
			for (int i = 0; i < num; i++)
			{
				if (num2 >= dinodeCount)
				{
					break;
				}
				int num4 = i * 168;
				if (num4 + 168 > array2.Length)
				{
					break;
				}
				int[] array3 = new int[12];
				for (int j = 0; j < 12; j++)
				{
					array3[j] = ReadInt32LE(array2, num4 + 100 + j * 4);
				}
				array[num2++] = new PfsInode(ReadUInt16LE(array2, num4), ReadUInt32LE(array2, num4 + 4), ReadInt64LE(array2, num4 + 8), ReadInt64LE(array2, num4 + 16), ReadUInt32LE(array2, num4 + 96), array3);
			}
		}
		return array;
	}

	private static byte[] ReadDirPayload(FileStream stream, PfsInode dir, uint blockSize)
	{
		long num = Math.Min(dir.StoredSize, 16777216L);
		if (num > 0 && dir.Db[0] >= 0)
		{
			return ReadBytes(stream, dir.Db[0] * blockSize, (int)num);
		}
		return Array.Empty<byte>();
	}

	private static List<DirEntry> ParseDirents(byte[] data)
	{
		List<DirEntry> list = new List<DirEntry>();
		int num4;
		for (int i = 0; i + 16 <= data.Length; i += num4)
		{
			uint num = ReadUInt32LE(data, i);
			int num2 = ReadInt32LE(data, i + 4);
			int num3 = ReadInt32LE(data, i + 8);
			num4 = ReadInt32LE(data, i + 12);
			if ((num == 0 && num2 == 0 && num3 == 0 && num4 == 0) || num4 < 17 || num4 % 8 != 0 || num3 < 0 || num3 > num4 - 16 || i + num4 > data.Length)
			{
				break;
			}
			string text = Encoding.ASCII.GetString(data, i + 16, num3);
			if (!(text == ".") && !(text == ".."))
			{
				list.Add(new DirEntry(text, num2, num));
			}
		}
		return list;
	}

	private static byte[] ReadBytes(FileStream stream, long offset, int count)
	{
		if (count <= 0)
		{
			return Array.Empty<byte>();
		}
		stream.Seek(offset, SeekOrigin.Begin);
		byte[] array = new byte[count];
		int i;
		int num;
		for (i = 0; i < count; i += num)
		{
			num = stream.Read(array, i, count - i);
			if (num <= 0)
			{
				break;
			}
		}
		if (i < count)
		{
			Array.Resize(ref array, i);
		}
		return array;
	}

	private static ushort ReadUInt16LE(byte[] data, int offset)
	{
		if (offset + 2 <= data.Length)
		{
			return BitConverter.ToUInt16(data, offset);
		}
		return 0;
	}

	private static int ReadInt32LE(byte[] data, int offset)
	{
		if (offset + 4 <= data.Length)
		{
			return BitConverter.ToInt32(data, offset);
		}
		return 0;
	}

	private static uint ReadUInt32LE(byte[] data, int offset)
	{
		if (offset + 4 <= data.Length)
		{
			return BitConverter.ToUInt32(data, offset);
		}
		return 0u;
	}

	private static long ReadInt64LE(byte[] data, int offset)
	{
		if (offset + 8 <= data.Length)
		{
			return BitConverter.ToInt64(data, offset);
		}
		return 0L;
	}

	private static byte[] DecodeStoredBlock(byte[] source, int start, int storedLength, int logicalBlockSize)
	{
		if (storedLength == logicalBlockSize)
		{
			byte[] array = new byte[logicalBlockSize];
			Array.Copy(source, start, array, 0, logicalBlockSize);
			return array;
		}
		if (storedLength < logicalBlockSize && storedLength > 0)
		{
			using (MemoryStream stream = new MemoryStream(source, start, storedLength))
			{
				using ZLibStream zLibStream = new ZLibStream(stream, CompressionMode.Decompress);
				using MemoryStream memoryStream = new MemoryStream(logicalBlockSize);
				zLibStream.CopyTo(memoryStream);
				byte[] array2 = memoryStream.ToArray();
				if (array2.Length != logicalBlockSize)
				{
					Array.Resize(ref array2, logicalBlockSize);
				}
				return array2;
			}
		}
		throw new InvalidDataException("Bloco PFSC com tamanho inválido.");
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
