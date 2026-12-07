using System;
using System.Collections.Generic;
using System.IO;
using System.IO.Compression;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;
using System.Threading.Tasks;
using LibProsperoPkg.Remake.Gui.ImageReaders.Models;

namespace LibProsperoPkg.Remake.Gui.ImageReaders.Services;

public class FfpfsReaderService
{
	private record struct PfsInode(ushort Mode, uint Flags, long Size, long SizeCompressed, uint Blocks, int[] Db)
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

	private record struct DirEntry(string? Name, int TypeCode, uint InodeNumber);

	private sealed class EmbeddedFileStream : Stream
	{
		private readonly FileStream _outer;

		private readonly long _base;

		private readonly long _length;

		private readonly bool _compressed;

		private readonly int _logicalBlockSize;

		private readonly long[] _offsets;

		private long _position;

		private long _cachedBlockIndex = -1L;

		private byte[]? _cachedBlock;

		public override bool CanRead => true;

		public override bool CanSeek => true;

		public override bool CanWrite => false;

		public override long Length => _length;

		public override long Position
		{
			get
			{
				return _position;
			}
			set
			{
				Seek(value, SeekOrigin.Begin);
			}
		}

		public EmbeddedFileStream(FileStream outer, long baseOffset, long logicalSize, bool compressed)
		{
			_outer = outer;
			_base = baseOffset;
			_length = Math.Max(0L, logicalSize);
			_compressed = compressed;
			if (compressed)
			{
				byte[] b = ReadBytes(_outer, _base, 48);
				uint num = ReadUInt32LE(b, 0);
				int num2 = ReadInt32LE(b, 12);
				long num3 = ReadInt64LE(b, 24);
				long num4 = ReadInt64LE(b, 40);
				if (num != 1129530960 || num2 <= 0)
				{
					throw new InvalidDataException("PFSC magic inválido no arquivo embutido");
				}
				_logicalBlockSize = num2;
				long num5 = num4 / num2;
				if (num5 <= 0 || num5 > 2000000)
				{
					throw new InvalidDataException("PFSC block count inválido no arquivo embutido");
				}
				byte[] b2 = ReadBytes(_outer, _base + num3, (int)((num5 + 1) * 8));
				_offsets = new long[num5 + 1];
				for (int i = 0; i <= num5; i++)
				{
					_offsets[i] = ReadInt64LE(b2, i * 8);
				}
			}
			else
			{
				_logicalBlockSize = 1048576;
				_offsets = Array.Empty<long>();
			}
		}

		public override long Seek(long offset, SeekOrigin origin)
		{
			long num = origin switch
			{
				SeekOrigin.Begin => offset, 
				SeekOrigin.Current => _position + offset, 
				SeekOrigin.End => _length + offset, 
				_ => throw new ArgumentOutOfRangeException("origin"), 
			};
			if (num < 0)
			{
				throw new IOException("seek antes do início do stream");
			}
			_position = num;
			return _position;
		}

		public override int Read(byte[] buffer, int offset, int count)
		{
			if (_position >= _length)
			{
				return 0;
			}
			count = (int)Math.Min(count, _length - _position);
			int num = 0;
			while (count > 0)
			{
				if (!_compressed)
				{
					_outer.Seek(_base + _position, SeekOrigin.Begin);
					int num2 = _outer.Read(buffer, offset, count);
					if (num2 <= 0)
					{
						break;
					}
					_position += num2;
					offset += num2;
					count -= num2;
					num += num2;
					continue;
				}
				long num3 = _position / _logicalBlockSize;
				int num4 = (int)(_position - num3 * _logicalBlockSize);
				byte[] block = GetBlock(num3);
				int num5 = Math.Min(block.Length - num4, count);
				if (num5 <= 0)
				{
					break;
				}
				Array.Copy(block, num4, buffer, offset, num5);
				_position += num5;
				offset += num5;
				count -= num5;
				num += num5;
			}
			return num;
		}

		private byte[] GetBlock(long idx)
		{
			if (_cachedBlock != null && _cachedBlockIndex == idx)
			{
				return _cachedBlock;
			}
			if (idx < 0 || idx + 1 >= _offsets.Length)
			{
				throw new IOException("bloco PFSC fora dos limites");
			}
			long offset = _base + _offsets[idx];
			long num = _offsets[idx + 1] - _offsets[idx];
			if (num < 0 || num > int.MaxValue)
			{
				throw new IOException("offsets PFSC inválidos");
			}
			byte[] array = ReadBytes(_outer, offset, (int)num);
			byte[] result = (_cachedBlock = DecodeStoredBlock(array, 0, array.Length, _logicalBlockSize));
			_cachedBlockIndex = idx;
			return result;
		}

		public override void Flush()
		{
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

	private const int DirentTypeDirectory = 3;

	private const int PfscHeaderSize = 48;

	private const int PfscLogicalBlockSize = 65536;

	private const long MaxDirPayload = 16777216L;

	private const long MaxFilePayload = 67108864L;

	private const int MaxIconSize = 10485760;

	private static readonly Regex TitlePattern = new Regex("(PPSA|CUSA|PUSA|PCSE|PCSB|PCAS|PCJS|BCUS|BCES|BLAS|BLJM|BCAS|BCJS|NPUB|NPEB|NPJB|NPAS)[0-9]{4,6}", RegexOptions.IgnoreCase | RegexOptions.Compiled);

	public async Task<PkgMetadata> ReadAsync(string filePath)
	{
		PkgMetadata pkgMetadata = new PkgMetadata();
		pkgMetadata.FilePath = filePath;
		pkgMetadata.FileName = Path.GetFileName(filePath);
		pkgMetadata.FileSize = new FileInfo(filePath).Length;
		string packageType = ((!(Path.GetExtension(filePath).ToLowerInvariant() == ".ffpfsc")) ? "FFPFS" : "FFPFSC");
		pkgMetadata.PackageType = packageType;
		PkgMetadata meta = pkgMetadata;
		await Task.Run(delegate
		{
			using FileStream fileStream = new FileStream(filePath, FileMode.Open, FileAccess.Read, FileShare.Read, 65536);
			if (fileStream.Length < 1024)
			{
				meta.PackageType = "UNKNOWN";
				meta.TitleId = FallbackTitleId(filePath);
				meta.ContentId = "—";
			}
			else
			{
				byte[] b = ReadBytes(fileStream, 0L, 1024);
				long num = ReadInt64LE(b, 8);
				ushort num2 = ReadUInt16LE(b, 28);
				uint num3 = ReadUInt32LE(b, 32);
				long num4 = ReadInt64LE(b, 48);
				long num5 = ReadInt64LE(b, 56);
				long num6 = ReadInt64LE(b, 64);
				bool num7 = num == 20130315;
				bool flag = num3 >= 4096 && num3 <= 1048576 && (num3 & (num3 - 1)) == 0;
				bool flag2 = num4 > 0 && num4 < 10000000 && num6 > 0 && num6 < 1000000;
				if (!num7 || !flag || !flag2)
				{
					meta.PackageType = "UNKNOWN";
					meta.TitleId = FallbackTitleId(filePath);
					meta.ContentId = "—";
				}
				else
				{
					ulong num8 = (ulong)(num5 * num3);
					meta.PackageType = ((num8 != 0 && num8 != (ulong)meta.FileSize) ? $"{meta.PackageType}  ({num4} inodes · {(double)num8 / 1048576.0:F0} MB lógicos)" : $"{meta.PackageType}  ({num4} inodes)");
					string fileNameWithoutExtension = Path.GetFileNameWithoutExtension(filePath);
					Match match = TitlePattern.Match(fileNameWithoutExtension);
					meta.TitleId = (match.Success ? match.Value.ToUpperInvariant() : fileNameWithoutExtension);
					meta.ContentId = meta.TitleId;
					bool flag3 = (num2 & 1) != 0;
					bool flag4 = (num2 & 4) != 0;
					if (!(flag3 || flag4))
					{
						try
						{
							PfsInode[] array = ReadInodeTable(fileStream, num3, num4, num6);
							if (array.Length != 0)
							{
								long offset = (1 + num6) * num3;
								List<DirEntry> list = ParseDirents(ReadBytes(fileStream, offset, (int)Math.Min(num3, 16777216L)));
								uint? num9 = null;
								foreach (DirEntry item in list)
								{
									if (string.Equals(item.Name, "uroot", StringComparison.Ordinal))
									{
										num9 = item.InodeNumber;
										break;
									}
								}
								if (num9.HasValue)
								{
									uint valueOrDefault = num9.GetValueOrDefault();
									if (valueOrDefault < array.Length && array[valueOrDefault].IsDir)
									{
										List<DirEntry> list2 = ParseDirents(ReadDirPayload(fileStream, array[valueOrDefault], num3));
										uint? num10 = null;
										foreach (DirEntry item2 in list2)
										{
											if (item2.TypeCode == 3 && string.Equals(item2.Name, "sce_sys", StringComparison.OrdinalIgnoreCase))
											{
												num10 = item2.InodeNumber;
												break;
											}
										}
										if (num10.HasValue)
										{
											uint valueOrDefault2 = num10.GetValueOrDefault();
											if (valueOrDefault2 < array.Length && array[valueOrDefault2].IsDir)
											{
												DetectAprEmuFromUroot(fileStream, array, list2, num3, meta);
												ExtractGameMetadataFromPfsDir(fileStream, array, array[valueOrDefault2], num3, meta);
												return;
											}
										}
										DirEntry dirEntry = default(DirEntry);
										foreach (DirEntry item3 in list2)
										{
											if (item3.TypeCode == 2)
											{
												dirEntry = item3;
												break;
											}
										}
										if (dirEntry.Name != null && dirEntry.InodeNumber < array.Length)
										{
											PfsInode pfsInode = array[dirEntry.InodeNumber];
											if (pfsInode.IsFile && pfsInode.Db[0] >= 0 && pfsInode.LogicalSize > 0)
											{
												using (EmbeddedFileStream fs = new EmbeddedFileStream(fileStream, pfsInode.Db[0] * num3, pfsInode.LogicalSize, pfsInode.IsCompressed))
												{
													ExfatReaderService.ParseExfatTree(fs, meta, allowPackageTypeOverride: false);
													return;
												}
											}
										}
									}
								}
							}
							return;
						}
						catch
						{
							return;
						}
					}
				}
			}
		});
		meta.PackageDigest = string.Empty;
		return meta;
	}

	private static void DetectAprEmuFromUroot(FileStream fs, PfsInode[] inodes, List<DirEntry> urootEntries, uint blockSize, PkgMetadata meta)
	{
		foreach (DirEntry urootEntry in urootEntries)
		{
			if (urootEntry.TypeCode != 3 || !string.Equals(urootEntry.Name, "fakelib", StringComparison.OrdinalIgnoreCase))
			{
				continue;
			}
			if (urootEntry.InodeNumber >= inodes.Length || !inodes[urootEntry.InodeNumber].IsDir)
			{
				break;
			}
			try
			{
				foreach (DirEntry item in ParseDirents(ReadDirPayload(fs, inodes[urootEntry.InodeNumber], blockSize)))
				{
					if (item.TypeCode == 2 && string.Equals(item.Name, "libSceAmpr.sprx", StringComparison.OrdinalIgnoreCase))
					{
						meta.HasAprEmu = true;
						break;
					}
				}
				break;
			}
			catch
			{
				break;
			}
		}
	}

	private static void ExtractGameMetadataFromPfsDir(FileStream fs, PfsInode[] inodes, PfsInode sceSysDir, uint blockSize, PkgMetadata meta)
	{
		List<DirEntry> list = ParseDirents(ReadDirPayload(fs, sceSysDir, blockSize));
		foreach (DirEntry item in list)
		{
			if (item.TypeCode != 2 || !string.Equals(item.Name, "param.json", StringComparison.OrdinalIgnoreCase))
			{
				continue;
			}
			if (item.InodeNumber >= inodes.Length || !inodes[item.InodeNumber].IsFile)
			{
				break;
			}
			try
			{
				using JsonDocument jsonDocument = JsonDocument.Parse(ReadFilePayload(fs, inodes[item.InodeNumber], blockSize));
				JsonElement rootElement = jsonDocument.RootElement;
				if (rootElement.TryGetProperty("contentId", out var value) && !string.IsNullOrWhiteSpace(value.GetString()))
				{
					meta.ContentId = value.GetString();
				}
				if (rootElement.TryGetProperty("titleId", out var value2) && !string.IsNullOrWhiteSpace(value2.GetString()))
				{
					meta.TitleId = value2.GetString();
				}
				string[] array = new string[4] { "contentVersion", "masterVersion", "appVersion", "version" };
				foreach (string propertyName in array)
				{
					if (rootElement.TryGetProperty(propertyName, out var value3) && value3.ValueKind == JsonValueKind.String && !string.IsNullOrWhiteSpace(value3.GetString()))
					{
						meta.Version = value3.GetString().Trim();
						break;
					}
				}
				ExfatReaderService.ExtractGameTitle(rootElement, meta);
			}
			catch
			{
			}
			break;
		}
		foreach (DirEntry item2 in list)
		{
			if (item2.TypeCode != 2 || !string.Equals(item2.Name, "icon0.png", StringComparison.OrdinalIgnoreCase))
			{
				continue;
			}
			if (item2.InodeNumber >= inodes.Length || !inodes[item2.InodeNumber].IsFile)
			{
				break;
			}
			PfsInode file = inodes[item2.InodeNumber];
			if (file.LogicalSize > 0 && file.LogicalSize <= 10485760)
			{
				try
				{
					meta.IconBytes = ReadFilePayload(fs, file, blockSize);
				}
				catch
				{
				}
			}
			break;
		}
		foreach (DirEntry item3 in list)
		{
			if (item3.TypeCode == 2 && (string.Equals(item3.Name, "pic0.png", StringComparison.OrdinalIgnoreCase) || string.Equals(item3.Name, "pic1.png", StringComparison.OrdinalIgnoreCase) || string.Equals(item3.Name, "background.png", StringComparison.OrdinalIgnoreCase)))
			{
				if (item3.InodeNumber >= inodes.Length || !inodes[item3.InodeNumber].IsFile)
				{
					break;
				}
				PfsInode file2 = inodes[item3.InodeNumber];
				if (file2.LogicalSize <= 0 || file2.LogicalSize > 33554432)
				{
					break;
				}
				try
				{
					meta.BackgroundBytes = ReadFilePayload(fs, file2, blockSize);
					break;
				}
				catch
				{
					break;
				}
			}
		}
	}

	private static PfsInode[] ReadInodeTable(FileStream fs, uint blockSize, long dinodeCount, long dinodeBlockCount)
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
			long offset = (1 + num3) * blockSize;
			byte[] array2 = ReadBytes(fs, offset, (int)blockSize);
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
				ushort mode = ReadUInt16LE(array2, num4);
				uint flags = ReadUInt32LE(array2, num4 + 4);
				long size = ReadInt64LE(array2, num4 + 8);
				long sizeCompressed = ReadInt64LE(array2, num4 + 16);
				uint blocks = ReadUInt32LE(array2, num4 + 96);
				int[] array3 = new int[12];
				for (int j = 0; j < 12; j++)
				{
					array3[j] = ReadInt32LE(array2, num4 + 100 + j * 4);
				}
				array[num2] = new PfsInode(mode, flags, size, sizeCompressed, blocks, array3);
				num2++;
			}
		}
		return array;
	}

	private static byte[] ReadDirPayload(FileStream fs, PfsInode dir, uint blockSize)
	{
		long num = Math.Min(dir.StoredSize, 16777216L);
		if (num <= 0 || dir.Db[0] < 0)
		{
			return Array.Empty<byte>();
		}
		return ReadBytes(fs, dir.Db[0] * blockSize, (int)num);
	}

	private static byte[] ReadFilePayload(FileStream fs, PfsInode file, uint blockSize)
	{
		long num = Math.Min(file.StoredSize, 67108864L);
		if (num <= 0 || file.Db[0] < 0)
		{
			return Array.Empty<byte>();
		}
		byte[] array = ReadBytes(fs, file.Db[0] * blockSize, (int)num);
		if (!file.IsCompressed)
		{
			return array;
		}
		return DecodePfsc(array, file.LogicalSize);
	}

	private static byte[] DecodePfsc(byte[] payload, long logicalSize)
	{
		if (payload.Length < 48)
		{
			throw new InvalidDataException("PFSC payload muito pequeno");
		}
		uint num = ReadUInt32LE(payload, 0);
		int num2 = ReadInt32LE(payload, 12);
		long num3 = ReadInt64LE(payload, 24);
		long num4 = ReadInt64LE(payload, 40);
		if (num != 1129530960)
		{
			throw new InvalidDataException("PFSC magic inválido");
		}
		if (num2 != 65536)
		{
			throw new InvalidDataException("PFSC block size inesperado");
		}
		long num5 = num4 / num2;
		if (num5 <= 0 || num5 > 200000)
		{
			throw new InvalidDataException("PFSC block count inválido");
		}
		int num6 = (int)((num5 + 1) * 8);
		if (num3 < 0 || num3 + num6 > payload.Length)
		{
			throw new InvalidDataException("PFSC tabela de offsets fora dos limites");
		}
		long[] array = new long[num5 + 1];
		for (int i = 0; i <= num5; i++)
		{
			array[i] = ReadInt64LE(payload, (int)num3 + i * 8);
		}
		byte[] array2 = new byte[Math.Min(logicalSize, num4)];
		long num7 = 0L;
		for (long num8 = 0L; num8 < num5; num8++)
		{
			if (num7 >= array2.Length)
			{
				break;
			}
			long num9 = array[num8];
			long num10 = array[num8 + 1];
			if (num9 < 0 || num10 < num9 || num10 > payload.Length)
			{
				break;
			}
			int storedLen = (int)(num10 - num9);
			byte[] array3;
			try
			{
				array3 = DecodeStoredBlock(payload, (int)num9, storedLen, num2);
			}
			catch
			{
				break;
			}
			int num11 = (int)Math.Min(array3.Length, array2.Length - num7);
			Array.Copy(array3, 0L, array2, num7, num11);
			num7 += num11;
		}
		return array2;
	}

	private static byte[] DecodeStoredBlock(byte[] source, int start, int storedLen, int logicalBlockSize)
	{
		if (storedLen == logicalBlockSize)
		{
			byte[] array = new byte[logicalBlockSize];
			Array.Copy(source, start, array, 0, logicalBlockSize);
			return array;
		}
		if (storedLen < logicalBlockSize && storedLen > 0)
		{
			using (MemoryStream stream = new MemoryStream(source, start, storedLen))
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
		throw new InvalidDataException("bloco PFSC com tamanho inválido");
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
			if (text != "." && text != "..")
			{
				list.Add(new DirEntry(text, num2, num));
			}
		}
		return list;
	}

	private static string FallbackTitleId(string filePath)
	{
		string fileNameWithoutExtension = Path.GetFileNameWithoutExtension(filePath);
		Match match = TitlePattern.Match(fileNameWithoutExtension);
		if (!match.Success)
		{
			return fileNameWithoutExtension;
		}
		return match.Value.ToUpperInvariant();
	}

	private static byte[] ReadBytes(FileStream fs, long offset, int count)
	{
		if (count <= 0)
		{
			return Array.Empty<byte>();
		}
		fs.Seek(offset, SeekOrigin.Begin);
		byte[] array = new byte[count];
		int i;
		int num;
		for (i = 0; i < count; i += num)
		{
			num = fs.Read(array, i, count - i);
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

	private static ushort ReadUInt16LE(byte[] b, int offset)
	{
		if (offset + 2 <= b.Length)
		{
			return (ushort)(b[offset] | (b[offset + 1] << 8));
		}
		return 0;
	}

	private static int ReadInt32LE(byte[] b, int offset)
	{
		if (offset + 4 <= b.Length)
		{
			return BitConverter.ToInt32(b, offset);
		}
		return 0;
	}

	private static uint ReadUInt32LE(byte[] b, int offset)
	{
		if (offset + 4 <= b.Length)
		{
			return BitConverter.ToUInt32(b, offset);
		}
		return 0u;
	}

	private static long ReadInt64LE(byte[] b, int offset)
	{
		if (offset + 8 <= b.Length)
		{
			return BitConverter.ToInt64(b, offset);
		}
		return 0L;
	}

	private static async Task<string> ComputeSha256Async(string filePath)
	{
		using SHA256 sha = SHA256.Create();
		string result;
		await using (FileStream fs = new FileStream(filePath, FileMode.Open, FileAccess.Read, FileShare.Read, 1048576))
		{
			result = Convert.ToHexString(await sha.ComputeHashAsync(fs));
		}
		return result;
	}
}
