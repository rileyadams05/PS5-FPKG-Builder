using System;
using System.Buffers.Binary;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using LibProsperoPkg.Remake.Gui.Models;

namespace LibProsperoPkg.Remake.Gui.Services;

internal sealed class AmprLz4PackInspector
{
	private static readonly byte[] IndexMagic = "AMPRPAK4"u8.ToArray();

	private static readonly byte[] DataMagic = "AMPRDAT3"u8.ToArray();

	private static readonly byte[] RuntimeMagic = "AMPRCFG1"u8.ToArray();

	private static readonly byte[] CrcMagic = "AMPRCRC1"u8.ToArray();

	private const int IndexHeaderSize = 128;

	private const int DataHeaderSize = 64;

	private const int RuntimeProfileSize = 64;

	private const int CrcHeaderSize = 48;

	private const int FileRecordSize = 48;

	private const int ChunkRecordSize = 12;

	private const int PackRecordSize = 32;

	private const uint ExpectedVersion = 4u;

	private const uint ExpectedDataVersion = 3u;

	private const uint ExpectedRuntimeVersion = 1u;

	private const uint ExpectedCrcVersion = 1u;

	private const uint ExpectedEndianMarker = 16909060u;

	private const uint FileFlagPacked = 1u;

	private const uint FileKnownFlags = 31u;

	private const uint PackKnownFlags = 3u;

	private const int MinBlockShift = 14;

	private const int MaxBlockShift = 20;

	private const int MaxFiles = 2000000;

	private const int MaxChunks = 16000000;

	private const int MaxPacks = 1024;

	private const int ChunkCodecShift = 20;

	private const int ChunkFlagsShift = 22;

	private const uint ChunkCodecMask = 3u;

	private const uint ChunkStoredMask = 1048575u;

	private const uint ChunkFlagsMask = 255u;

	private const uint ChunkDescriptorKnownMask = 1073741823u;

	private const uint ChunkCodecRaw = 0u;

	private const uint ChunkCodecLz4 = 1u;

	private static readonly uint[] Crc32Table = CreateCrc32Table();

	public AmprLz4Info? Inspect(string sourceFolder)
	{
		if (string.IsNullOrWhiteSpace(sourceFolder) || !Directory.Exists(sourceFolder))
		{
			return null;
		}
		string text = Path.Combine(sourceFolder, "ampr_assets.index");
		if (!File.Exists(text))
		{
			return null;
		}
		try
		{
			return InspectManifest(sourceFolder, text);
		}
		catch (Exception ex)
		{
			return new AmprLz4Info(Detected: true, text, 0, 0L, 0, 0, 0, 0, 0L, "", File.Exists(text + ".runtime"), File.Exists(text + ".crc"), File.Exists(Path.Combine(sourceFolder, "ampr_emu.index")), File.Exists(Path.Combine(sourceFolder, "fakelib", "libSceAmpr.sprx")), Array.Empty<string>(), Array.Empty<string>(), ex.Message);
		}
	}

	public static bool LooksLikeManifest(string path)
	{
		if (string.IsNullOrWhiteSpace(path) || !File.Exists(path))
		{
			return false;
		}
		try
		{
			Span<byte> span = stackalloc byte[IndexMagic.Length];
			using FileStream fileStream = File.OpenRead(path);
			return fileStream.Read(span) == span.Length && ((ReadOnlySpan<byte>)span).SequenceEqual((ReadOnlySpan<byte>)IndexMagic);
		}
		catch
		{
			return false;
		}
	}

	private static AmprLz4Info InspectManifest(string sourceFolder, string indexPath)
	{
		using FileStream fileStream = File.Open(indexPath, FileMode.Open, FileAccess.Read, FileShare.ReadWrite);
		if (fileStream.Length < 128)
		{
			throw new InvalidDataException("Manifesto AMPR/LZ4 truncado.");
		}
		byte[] array = ReadExact(fileStream, 128);
		if (!((ReadOnlySpan<byte>)array.AsSpan(0, IndexMagic.Length)).SequenceEqual((ReadOnlySpan<byte>)IndexMagic))
		{
			throw new InvalidDataException("Manifesto AMPR/LZ4 inválido.");
		}
		uint num = ReadUInt32(array, 8);
		uint num2 = ReadUInt32(array, 12);
		uint num3 = ReadUInt32(array, 16);
		uint num4 = ReadUInt32(array, 20);
		byte[] array2 = array.AsSpan(24, 16).ToArray();
		string buildId = Convert.ToHexString(array2).ToLowerInvariant();
		uint num5 = ReadUInt32(array, 112);
		uint num6 = ReadUInt32(array, 116);
		ulong num7 = ReadUInt64(array, 120);
		if (num != 4 || num2 != 128 || num4 != 16909060 || num3 != 0 || num7 != 0L)
		{
			throw new InvalidDataException("Versão AMPR/LZ4 não suportada.");
		}
		byte[] array3 = array.ToArray();
		BinaryPrimitives.WriteUInt32LittleEndian(array3.AsSpan(116, 4), 0u);
		if (ComputeCrc32(array3) != num6)
		{
			throw new InvalidDataException("CRC do header AMPR/LZ4 inválido.");
		}
		if (ComputeStreamCrc32(fileStream, 128L, fileStream.Length - 128) != num5)
		{
			throw new InvalidDataException("CRC do payload AMPR/LZ4 inválido.");
		}
		int num8;
		int num9;
		int num10;
		long num15;
		long num16;
		long num17;
		long num18;
		int num23;
		long num24;
		byte[] array4;
		checked
		{
			num8 = (int)ReadUInt64(array, 40);
			num9 = (int)ReadUInt64(array, 48);
			num10 = (int)ReadUInt32(array, 56);
			uint num11 = ReadUInt32(array, 60);
			uint num12 = ReadUInt32(array, 64);
			uint num13 = ReadUInt32(array, 68);
			long num14 = (long)ReadUInt64(array, 72);
			num15 = (long)ReadUInt64(array, 80);
			num16 = (long)ReadUInt64(array, 88);
			num17 = (long)ReadUInt64(array, 96);
			num18 = (long)ReadUInt64(array, 104);
			if (num8 > 2000000 || num9 > 16000000 || num10 > 1024)
			{
				throw new InvalidDataException("Manifesto AMPR/LZ4 excede os limites de runtime.");
			}
			if (num11 != 48 || num12 != 12 || num13 != 32)
			{
				throw new InvalidDataException("Layout do manifesto AMPR/LZ4 não suportado.");
			}
			int num19 = 128;
			long num20 = num19 + unchecked((long)num8) * 48L;
			long num21 = num20 + unchecked((long)num9) * 12L;
			long num22 = num21 + unchecked((long)num10) * 32L;
			if (num14 != num19 || num15 != num20 || num16 != num21 || num17 != num22 || unchecked(num17 + num18) != fileStream.Length)
			{
				throw new InvalidDataException("Layout das seções AMPR/LZ4 inválido.");
			}
			ValidateRange(fileStream.Length, num14, unchecked((long)num8) * 48L, "arquivos AMPR/LZ4");
			ValidateRange(fileStream.Length, num15, unchecked((long)num9) * 12L, "chunks AMPR/LZ4");
			ValidateRange(fileStream.Length, num16, unchecked((long)num10) * 32L, "volumes AMPR/LZ4");
			ValidateRange(fileStream.Length, num17, num18, "strings AMPR/LZ4");
			num23 = 0;
			num24 = 0L;
			array4 = new byte[48];
			fileStream.Position = num14;
		}
		for (int i = 0; i < num8; i++)
		{
			ReadExactInto(fileStream, array4);
			uint num25 = ReadUInt32(array4, 24);
			uint num26 = ReadUInt32(array4, 28);
			uint num27 = ReadUInt32(array4, 40);
			byte b = array4[44];
			if (ReadUInt16(array4, 46) != 0 || (num27 & 0xFFFFFFE0u) != 0)
			{
				throw new InvalidDataException("Registro de arquivo AMPR/LZ4 inválido.");
			}
			if ((num27 & 1) == 0)
			{
				if (num25 != 0 || num26 != 0 || b != 0 || num27 != 0)
				{
					throw new InvalidDataException("Arquivo loose AMPR/LZ4 referencia chunks.");
				}
				continue;
			}
			if ((b < 14 || b > 20) ? true : false)
			{
				throw new InvalidDataException("Block size AMPR/LZ4 inválido.");
			}
			if ((long)num25 + (long)num26 > num9)
			{
				throw new InvalidDataException("Faixa de chunks AMPR/LZ4 inválida.");
			}
			num23++;
			num24 = checked(num24 + (long)ReadUInt64(array4, 8));
		}
		int num28 = 0;
		int num29 = 0;
		byte[] array5 = new byte[12];
		fileStream.Position = num15;
		for (int j = 0; j < num9; j++)
		{
			ReadExactInto(fileStream, array5);
			if ((int)(ReadUInt64(array5, 0) >> 48) >= num10)
			{
				throw new InvalidDataException("Chunk AMPR/LZ4 referencia volume inválido.");
			}
			uint num30 = ReadUInt32(array5, 8);
			if ((num30 & 0xC0000000u) != 0)
			{
				throw new InvalidDataException("Descriptor de chunk AMPR/LZ4 contém bits reservados.");
			}
			switch ((num30 >> 20) & 3)
			{
			case 1u:
				num28++;
				break;
			case 0u:
				num29++;
				break;
			default:
				throw new InvalidDataException("Codec de chunk AMPR/LZ4 não suportado.");
			}
		}
		List<string> list = new List<string>();
		List<string> warnings = new List<string>();
		long num31 = 0L;
		byte[] array6 = new byte[32];
		fileStream.Position = num16;
		for (int k = 0; k < num10; k++)
		{
			ReadExactInto(fileStream, array6);
			long position = fileStream.Position;
			long num32;
			long num33;
			uint nameOffset;
			uint nameLength;
			uint num34;
			uint num35;
			checked
			{
				num32 = (long)ReadUInt64(array6, 0);
				num33 = (long)ReadUInt64(array6, 8);
				nameOffset = ReadUInt32(array6, 16);
				nameLength = ReadUInt32(array6, 20);
				num34 = ReadUInt32(array6, 24);
				num35 = ReadUInt32(array6, 28);
				if ((num34 & 0xFFFFFFFCu) != 0 || num33 < 64 || num32 > num33 || !IsValidIoPageSize(num35))
				{
					throw new InvalidDataException("Registro de volume AMPR/LZ4 inválido.");
				}
			}
			long num36 = num33 - num32;
			if (num36 < 64 || num36 % num35 != 0L || num33 % num35 != 0L)
			{
				throw new InvalidDataException("Offset de payload AMPR/LZ4 inválido.");
			}
			string text = ReadStringAt(fileStream, num17, num18, nameOffset, nameLength);
			fileStream.Position = position;
			string text2 = Path.Combine(sourceFolder, text.Replace('/', Path.DirectorySeparatorChar));
			if (!File.Exists(text2))
			{
				list.Add(text);
				continue;
			}
			FileInfo fileInfo = new FileInfo(text2);
			num31 = checked(num31 + fileInfo.Length);
			try
			{
				ValidateDataVolume(text2, k, array2, num34, num36, num32, num33);
			}
			catch (Exception ex)
			{
				list.Add(text + " (" + ex.Message + ")");
			}
		}
		string error;
		bool runtimeProfileExists = ValidateRuntimeProfile(indexPath + ".runtime", array2, warnings, out error);
		if (!string.IsNullOrWhiteSpace(error))
		{
			throw new InvalidDataException(error);
		}
		bool crcSidecarExists = ValidateCrcSidecar(indexPath + ".crc", array2, num9, warnings);
		return new AmprLz4Info(Detected: true, indexPath, num23, num24, num9, num28, num29, num10, num31, buildId, runtimeProfileExists, crcSidecarExists, File.Exists(Path.Combine(sourceFolder, "ampr_emu.index")), File.Exists(Path.Combine(sourceFolder, "fakelib", "libSceAmpr.sprx")), list, warnings, null);
	}

	private static bool IsValidIoPageSize(uint value)
	{
		if (value >= 4096 && value <= 1048576 && (value & (value - 1)) == 0)
		{
			return value % 64 == 0;
		}
		return false;
	}

	private static void ValidateDataVolume(string path, int expectedPackId, byte[] expectedBuildId, uint expectedFlags, long expectedPayloadOffset, long expectedPayloadBytes, long expectedFileSize)
	{
		checked
		{
			using FileStream fileStream = File.Open(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite);
			if (fileStream.Length != expectedFileSize)
			{
				throw new InvalidDataException("tamanho do volume não confere");
			}
			byte[] array = ReadExact(fileStream, 64);
			if (!((ReadOnlySpan<byte>)array.AsSpan(0, DataMagic.Length)).SequenceEqual((ReadOnlySpan<byte>)DataMagic))
			{
				throw new InvalidDataException("AMPRDAT3 inválido");
			}
			uint num = ReadUInt32(array, 8);
			uint num2 = ReadUInt32(array, 12);
			uint num3 = ReadUInt32(array, 16);
			uint num4 = ReadUInt32(array, 20);
			Span<byte> span = array.AsSpan(24, 16);
			long num5 = (long)ReadUInt64(array, 40);
			long num6 = (long)ReadUInt64(array, 48);
			uint num7 = ReadUInt32(array, 56);
			uint num8 = ReadUInt32(array, 60);
			if (num != 3 || num2 != 64 || num8 != 0)
			{
				throw new InvalidDataException("header AMPRDAT3 não suportado");
			}
			byte[] array2 = array.ToArray();
			BinaryPrimitives.WriteUInt32LittleEndian(array2.AsSpan(56, 4), 0u);
			if (ComputeCrc32(array2) != num7)
			{
				throw new InvalidDataException("CRC do header AMPRDAT3 inválido");
			}
			if (num3 != expectedPackId)
			{
				throw new InvalidDataException("pack_id não confere");
			}
			if (!((ReadOnlySpan<byte>)span).SequenceEqual((ReadOnlySpan<byte>)expectedBuildId))
			{
				throw new InvalidDataException("build ID não confere");
			}
			if (num4 != expectedFlags)
			{
				throw new InvalidDataException("flags do volume não conferem");
			}
			if (num5 != expectedPayloadOffset || num6 != expectedPayloadBytes)
			{
				throw new InvalidDataException("payload do volume não confere");
			}
		}
	}

	private static bool ValidateRuntimeProfile(string path, byte[] expectedBuildId, List<string> warnings, out string? error)
	{
		error = null;
		if (!File.Exists(path))
		{
			warnings.Add("ampr_assets.index.runtime ausente; o runtime usará defaults compilados.");
			return false;
		}
		try
		{
			byte[] array = File.ReadAllBytes(path);
			if (array.Length != 64)
			{
				error = "Runtime AMPR/LZ4 inválido: tamanho de ampr_assets.index.runtime não confere.";
				return true;
			}
			if (!((ReadOnlySpan<byte>)array.AsSpan(0, RuntimeMagic.Length)).SequenceEqual((ReadOnlySpan<byte>)RuntimeMagic))
			{
				error = "Runtime AMPR/LZ4 inválido: magic AMPRCFG1 ausente.";
				return true;
			}
			uint num = ReadUInt32(array, 8);
			uint num2 = ReadUInt32(array, 12);
			Span<byte> span = array.AsSpan(16, 16);
			ulong num3 = ReadUInt64(array, 32);
			ulong num4 = ReadUInt64(array, 40);
			uint num5 = ReadUInt32(array, 48);
			uint num6 = ReadUInt32(array, 52);
			uint num7 = ReadUInt32(array, 56);
			uint num8 = ReadUInt32(array, 60);
			byte[] array2 = array.ToArray();
			BinaryPrimitives.WriteUInt32LittleEndian(array2.AsSpan(56, 4), 0u);
			if (num != 1 || num2 != 64 || !((ReadOnlySpan<byte>)span).SequenceEqual((ReadOnlySpan<byte>)expectedBuildId) || num8 != 0 || ComputeCrc32(array2) != num7)
			{
				error = "Runtime AMPR/LZ4 inválido: header, build ID ou CRC não confere.";
				return true;
			}
			bool flag = ((num5 < 1 || num5 > 16) ? true : false);
			if (flag || num6 >= num5 || num3 % 16384 != 0L || num4 % 16384 != 0L)
			{
				error = "Runtime AMPR/LZ4 inválido: caches ou workers fora dos limites.";
				return true;
			}
			return true;
		}
		catch (Exception ex)
		{
			error = "Runtime AMPR/LZ4 inválido: " + ex.Message;
			return true;
		}
	}

	private static bool ValidateCrcSidecar(string path, byte[] expectedBuildId, int expectedChunkCount, List<string> warnings)
	{
		if (!File.Exists(path))
		{
			warnings.Add("ampr_assets.index.crc ausente; verify/unpack offline não ficará disponível.");
			return false;
		}
		try
		{
			using FileStream fileStream = File.Open(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite);
			if (fileStream.Length < 48)
			{
				warnings.Add("ampr_assets.index.crc truncado.");
				return true;
			}
			byte[] array = ReadExact(fileStream, 48);
			long num = fileStream.Length - 48;
			if (!((ReadOnlySpan<byte>)array.AsSpan(0, CrcMagic.Length)).SequenceEqual((ReadOnlySpan<byte>)CrcMagic))
			{
				warnings.Add("ampr_assets.index.crc inválido: magic AMPRCRC1 ausente.");
				return true;
			}
			uint num2 = ReadUInt32(array, 8);
			uint num3 = ReadUInt32(array, 12);
			Span<byte> span = array.AsSpan(16, 16);
			int num4 = checked((int)ReadUInt64(array, 32));
			uint num5 = ReadUInt32(array, 40);
			uint num6 = ReadUInt32(array, 44);
			byte[] array2 = array.ToArray();
			BinaryPrimitives.WriteUInt32LittleEndian(array2.AsSpan(44, 4), 0u);
			if (num2 != 1 || num3 != 48 || !((ReadOnlySpan<byte>)span).SequenceEqual((ReadOnlySpan<byte>)expectedBuildId) || num4 != expectedChunkCount || ComputeCrc32(array2) != num6)
			{
				warnings.Add("ampr_assets.index.crc inválido: header, build ID ou chunk count não confere.");
				return true;
			}
			if (num != (long)expectedChunkCount * 4L)
			{
				warnings.Add("ampr_assets.index.crc inválido: tamanho do payload não confere.");
				return true;
			}
			if (ComputeStreamCrc32(fileStream, 48L, num) != num5)
			{
				warnings.Add("ampr_assets.index.crc inválido: CRC do payload não confere.");
			}
			return true;
		}
		catch (Exception ex)
		{
			warnings.Add("ampr_assets.index.crc inválido: " + ex.Message);
			return true;
		}
	}

	private static string ReadStringAt(FileStream stream, long stringsOffset, long stringsSize, uint nameOffset, uint nameLength)
	{
		long position = checked(stringsOffset + nameOffset);
		if (nameOffset > stringsSize || nameLength >= stringsSize - nameOffset)
		{
			throw new InvalidDataException("Nome de volume AMPR/LZ4 fora dos limites.");
		}
		byte[] array = new byte[checked((int)nameLength + 1)];
		stream.Position = position;
		ReadExactInto(stream, array);
		if (array[^1] != 0)
		{
			throw new InvalidDataException("Nome de volume AMPR/LZ4 sem terminador NUL.");
		}
		return Encoding.UTF8.GetString(array, 0, array.Length - 1);
	}

	private static byte[] ReadExact(Stream stream, int count)
	{
		byte[] array = new byte[count];
		ReadExactInto(stream, array);
		return array;
	}

	private static void ReadExactInto(Stream stream, byte[] buffer)
	{
		stream.ReadExactly(buffer);
	}

	private static uint ComputeStreamCrc32(Stream stream, long offset, long count)
	{
		stream.Position = offset;
		byte[] array = new byte[1048576];
		uint num = uint.MaxValue;
		long num2 = count;
		while (num2 > 0)
		{
			int num3 = stream.Read(array, 0, (int)Math.Min(array.Length, num2));
			if (num3 == 0)
			{
				throw new EndOfStreamException();
			}
			num = UpdateCrc32(num, array.AsSpan(0, num3));
			num2 -= num3;
		}
		return ~num;
	}

	private static uint ComputeCrc32(ReadOnlySpan<byte> data)
	{
		return ~UpdateCrc32(uint.MaxValue, data);
	}

	private static uint UpdateCrc32(uint crc, ReadOnlySpan<byte> data)
	{
		ReadOnlySpan<byte> readOnlySpan = data;
		for (int i = 0; i < readOnlySpan.Length; i++)
		{
			byte b = readOnlySpan[i];
			crc = Crc32Table[(crc ^ b) & 0xFF] ^ (crc >> 8);
		}
		return crc;
	}

	private static uint[] CreateCrc32Table()
	{
		uint[] array = new uint[256];
		for (uint num = 0u; num < array.Length; num++)
		{
			uint num2 = num;
			for (int i = 0; i < 8; i++)
			{
				num2 = (((num2 & 1) != 0) ? (0xEDB88320u ^ (num2 >> 1)) : (num2 >> 1));
			}
			array[num] = num2;
		}
		return array;
	}

	private static ushort ReadUInt16(byte[] data, int offset)
	{
		return BinaryPrimitives.ReadUInt16LittleEndian(data.AsSpan(offset, 2));
	}

	private static uint ReadUInt32(byte[] data, int offset)
	{
		return BinaryPrimitives.ReadUInt32LittleEndian(data.AsSpan(offset, 4));
	}

	private static ulong ReadUInt64(byte[] data, int offset)
	{
		return BinaryPrimitives.ReadUInt64LittleEndian(data.AsSpan(offset, 8));
	}

	private static void ValidateRange(long fileLength, long offset, long size, string name)
	{
		if (offset < 0 || size < 0 || offset > fileLength || size > fileLength - offset)
		{
			throw new InvalidDataException("Seção de " + name + " fora dos limites.");
		}
	}
}
