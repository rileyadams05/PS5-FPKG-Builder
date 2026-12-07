using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;
using System.Threading.Tasks;
using LibProsperoPkg.Remake.Gui.ImageReaders.Models;
using UFS2Tool;

namespace LibProsperoPkg.Remake.Gui.ImageReaders.Services;

public class FfpkgReaderService
{
	private static readonly byte[] Magic = new byte[4] { 25, 1, 84, 25 };

	private const long MagicOffset = 65516L;

	private const long DirOffset = 229376L;

	private const int ScanLimit = 1048576;

	private const long MaxPreviewPngScanBytes = 805306368L;

	private const int MaxIconSize = 3145728;

	private const int MaxBackgroundSize = 33554432;

	private static readonly Regex TitlePattern = new Regex("(PPSA|CUSA|PUSA|PCSE|PCSB|PCAS|PCJS|BCUS|BCES|BLAS|BLJM|BCAS|BCJS|NPUB|NPEB|NPJB|NPAS)[0-9]{4,6}", RegexOptions.IgnoreCase | RegexOptions.Compiled);

	public async Task<PkgMetadata> ReadAsync(string filePath)
	{
		try
		{
			return await ReadUfs2Async(filePath);
		}
		catch
		{
			return await ReadByScanAsync(filePath);
		}
	}

	private static async Task<PkgMetadata> ReadUfs2Async(string filePath)
	{
		PkgMetadata meta = new PkgMetadata
		{
			FilePath = filePath,
			FileName = Path.GetFileName(filePath),
			FileSize = new FileInfo(filePath).Length,
			PackageType = "FFPKG",
			ContentId = "—",
			TitleId = FallbackTitleId(filePath)
		};
		await Task.Run(delegate
		{
			using Ufs2Volume ufs2Volume = new Ufs2Volume(filePath);
			Ufs2VolumeEntry ufs2VolumeEntry = (from entry in ufs2Volume.Entries
				where !entry.IsDirectory && (entry.Path.Equals("sce_sys/param.json", StringComparison.OrdinalIgnoreCase) || entry.Path.EndsWith("/sce_sys/param.json", StringComparison.OrdinalIgnoreCase))
				orderby entry.Path.Length
				select entry).ThenBy<Ufs2VolumeEntry, string>((Ufs2VolumeEntry entry) => entry.Path, StringComparer.OrdinalIgnoreCase).FirstOrDefault();
			if (ufs2VolumeEntry == null)
			{
				throw new InvalidDataException("FFPKG sem sce_sys/param.json.");
			}
			string text;
			if (ufs2VolumeEntry.Path.Length != "sce_sys/param.json".Length)
			{
				string path = ufs2VolumeEntry.Path;
				int num = "sce_sys/param.json".Length + 1;
				text = path.Substring(0, path.Length - num);
			}
			else
			{
				text = string.Empty;
			}
			string root = text;
			ApplyParamJson(ufs2Volume.ReadAllText(ufs2VolumeEntry.Path), meta);
			meta.IconBytes = TryReadBytes(ufs2Volume, CombinePath(root, "sce_sys/icon0.png"), 3145728);
			meta.BackgroundBytes = TryReadBytes(ufs2Volume, CombinePath(root, "sce_sys/pic0.png"), 33554432) ?? TryReadBytes(ufs2Volume, CombinePath(root, "sce_sys/pic1.png"), 33554432) ?? TryReadBytes(ufs2Volume, CombinePath(root, "sce_sys/background.png"), 33554432);
			meta.HasAprEmu = ufs2Volume.Find(CombinePath(root, "fakelib/libSceAmpr.sprx")) != null || ufs2Volume.Entries.Any((Ufs2VolumeEntry entry) => !entry.IsDirectory && entry.Path.EndsWith("/fakelib/libSceAmpr.sprx", StringComparison.OrdinalIgnoreCase));
			if (string.IsNullOrWhiteSpace(meta.ContentId) || meta.ContentId == "—")
			{
				meta.ContentId = meta.TitleId;
			}
		});
		meta.PackageDigest = string.Empty;
		return meta;
	}

	private async Task<PkgMetadata> ReadByScanAsync(string filePath)
	{
		PkgMetadata meta = new PkgMetadata
		{
			FilePath = filePath,
			FileName = Path.GetFileName(filePath),
			FileSize = new FileInfo(filePath).Length,
			PackageType = "FFPKG"
		};
		await Task.Run(delegate
		{
			using FileStream fs = new FileStream(filePath, FileMode.Open, FileAccess.Read, FileShare.Read);
			if (!CheckMagic(fs))
			{
				meta.PackageType = "UNKNOWN";
				meta.TitleId = Path.GetFileNameWithoutExtension(filePath);
				meta.ContentId = "—";
			}
			else
			{
				string text = ScanDirectory(fs);
				if (text == null)
				{
					text = ScanRawBytes(fs);
				}
				if (text == null)
				{
					string fileNameWithoutExtension = Path.GetFileNameWithoutExtension(filePath);
					Match match = TitlePattern.Match(fileNameWithoutExtension);
					text = (match.Success ? match.Value.ToUpperInvariant() : fileNameWithoutExtension);
				}
				meta.TitleId = text;
				meta.ContentId = text;
				meta.IconBytes = ExtractIcon(fs);
				meta.BackgroundBytes = ExtractBackground(fs);
				meta.HasAprEmu = ScanForAprEmu(fs);
			}
		});
		meta.PackageDigest = string.Empty;
		return meta;
	}

	private static void ApplyParamJson(string rawJson, PkgMetadata meta)
	{
		using JsonDocument jsonDocument = JsonDocument.Parse(rawJson);
		JsonElement rootElement = jsonDocument.RootElement;
		if (rootElement.TryGetProperty("contentId", out var value) && value.ValueKind == JsonValueKind.String && !string.IsNullOrWhiteSpace(value.GetString()))
		{
			meta.ContentId = value.GetString().Trim();
			meta.Region = PkgMetadata.DetectRegionFromContentId(meta.ContentId);
		}
		if (rootElement.TryGetProperty("titleId", out var value2) && value2.ValueKind == JsonValueKind.String && !string.IsNullOrWhiteSpace(value2.GetString()))
		{
			meta.TitleId = value2.GetString().Trim();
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
		if (rootElement.TryGetProperty("requiredSystemSoftwareVersion", out var value4) && value4.ValueKind == JsonValueKind.String)
		{
			meta.Firmware = FormatSystemVersion(value4.GetString());
		}
		if (rootElement.TryGetProperty("sdkVersion", out var value5) && value5.ValueKind == JsonValueKind.String)
		{
			meta.Standard = FormatSystemVersion(value5.GetString());
		}
		ExfatReaderService.ExtractGameTitle(rootElement, meta);
	}

	private static byte[]? TryReadBytes(Ufs2Volume volume, string path, int maximumBytes)
	{
		try
		{
			Ufs2VolumeEntry ufs2VolumeEntry = volume.Find(path);
			if (ufs2VolumeEntry == null || ufs2VolumeEntry.IsDirectory || ufs2VolumeEntry.Size <= 0 || ufs2VolumeEntry.Size > maximumBytes)
			{
				return null;
			}
			return volume.ReadAllBytes(path, maximumBytes);
		}
		catch
		{
			return null;
		}
	}

	private static string CombinePath(string root, string relativePath)
	{
		root = root.Replace('\\', '/').Trim('/');
		relativePath = relativePath.Replace('\\', '/').Trim('/');
		if (!string.IsNullOrWhiteSpace(root))
		{
			return root + "/" + relativePath;
		}
		return relativePath;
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

	private static string FormatSystemVersion(string? hexVersion)
	{
		if (string.IsNullOrWhiteSpace(hexVersion))
		{
			return string.Empty;
		}
		if (!ulong.TryParse(hexVersion.StartsWith("0x", StringComparison.OrdinalIgnoreCase) ? hexVersion.Substring(2) : hexVersion, NumberStyles.HexNumber, CultureInfo.InvariantCulture, out var result))
		{
			return hexVersion;
		}
		int value = VersionByteToInt((byte)((result >> 56) & 0xFF));
		int value2 = VersionByteToInt((byte)((result >> 48) & 0xFF));
		return $"{value}.{value2:00}";
	}

	private static int VersionByteToInt(byte value)
	{
		int num = value >> 4;
		int num2 = value & 0xF;
		if (num > 9 || num2 > 9)
		{
			return value;
		}
		return num * 10 + num2;
	}

	private static bool ScanForAprEmu(FileStream fs)
	{
		try
		{
			int num = (int)Math.Min(8388608L, fs.Length);
			if (num <= 0)
			{
				return false;
			}
			ReadOnlySpan<byte> haystack = ReadBytes(fs, 0L, num);
			string[] array = new string[2] { "libSceAmpr.sprx", "libSceAmpr.SPRX" };
			foreach (string s in array)
			{
				ReadOnlySpan<byte> needle = Encoding.ASCII.GetBytes(s);
				if (IndexOf(haystack, needle) >= 0)
				{
					return true;
				}
			}
		}
		catch
		{
		}
		return false;
	}

	private static int IndexOf(ReadOnlySpan<byte> haystack, ReadOnlySpan<byte> needle)
	{
		if (needle.Length == 0 || needle.Length > haystack.Length)
		{
			return -1;
		}
		for (int i = 0; i <= haystack.Length - needle.Length; i++)
		{
			if (haystack.Slice(i, needle.Length).SequenceEqual(needle))
			{
				return i;
			}
		}
		return -1;
	}

	private static bool CheckMagic(FileStream fs)
	{
		if (fs.Length < 65520)
		{
			return false;
		}
		byte[] array = ReadBytes(fs, 65516L, 4);
		if (array[0] == Magic[0] && array[1] == Magic[1] && array[2] == Magic[2])
		{
			return array[3] == Magic[3];
		}
		return false;
	}

	private static string? ScanDirectory(FileStream fs)
	{
		if (fs.Length <= 229376)
		{
			return null;
		}
		try
		{
			byte[] array = ReadBytes(fs, 229376L, (int)Math.Min(4096L, fs.Length - 229376));
			ushort num;
			for (int i = 0; i + 8 <= array.Length; i += num)
			{
				num = (ushort)(array[i + 4] | (array[i + 5] << 8));
				byte b = array[i + 7];
				if (num < 8 || i + 8 + b > array.Length || num == 0)
				{
					break;
				}
				if (b > 0)
				{
					string input = Encoding.ASCII.GetString(array, i + 8, b);
					Match match = TitlePattern.Match(input);
					if (match.Success)
					{
						return match.Value.ToUpperInvariant();
					}
				}
			}
		}
		catch
		{
		}
		return null;
	}

	private static string? ScanRawBytes(FileStream fs)
	{
		try
		{
			int num = (int)Math.Min(1048576L, fs.Length);
			byte[] array = ReadBytes(fs, 0L, num);
			StringBuilder stringBuilder = new StringBuilder(num);
			byte[] array2 = array;
			foreach (byte b in array2)
			{
				stringBuilder.Append((char)((b >= 32 && b <= 126) ? b : 32));
			}
			Match match = TitlePattern.Match(stringBuilder.ToString());
			return match.Success ? match.Value.ToUpperInvariant() : null;
		}
		catch
		{
			return null;
		}
	}

	private static byte[]? ExtractIcon(FileStream fs)
	{
		byte[] iendMarker = new byte[8] { 73, 69, 78, 68, 174, 66, 96, 130 };
		long num = 229376L;
		long num2 = Math.Min(fs.Length, 805535744L);
		byte[] array = new byte[262144];
		int num3;
		for (; num < num2; num += num3 - 16)
		{
			fs.Seek(num, SeekOrigin.Begin);
			num3 = fs.Read(array, 0, (int)Math.Min(262144L, num2 - num));
			if (num3 < 8)
			{
				break;
			}
			for (int i = 0; i <= num3 - 8; i++)
			{
				if (array[i] != 137 || array[i + 1] != 80 || array[i + 2] != 78 || array[i + 3] != 71 || array[i + 4] != 13 || array[i + 5] != 10 || array[i + 6] != 26 || array[i + 7] != 10)
				{
					continue;
				}
				long start = num + i;
				if (i + 24 > num3 || array[i + 8] != 0 || array[i + 9] != 0 || array[i + 10] != 0 || array[i + 11] != 13 || array[i + 12] != 73 || array[i + 13] != 72 || array[i + 14] != 68 || array[i + 15] != 82)
				{
					continue;
				}
				uint num4 = (uint)((array[i + 16] << 24) | (array[i + 17] << 16) | (array[i + 18] << 8) | array[i + 19]);
				uint num5 = (uint)((array[i + 20] << 24) | (array[i + 21] << 16) | (array[i + 22] << 8) | array[i + 23]);
				if (num4 >= 64 && num4 <= 1024 && num5 >= 64 && num5 <= 1024)
				{
					byte[] array2 = ReadPngBytes(fs, start, iendMarker, 3145728);
					if (array2 != null)
					{
						return array2;
					}
				}
			}
		}
		return null;
	}

	private static byte[]? ExtractBackground(FileStream fs)
	{
		byte[] iendMarker = new byte[8] { 73, 69, 78, 68, 174, 66, 96, 130 };
		long num = 229376L;
		long num2 = Math.Min(fs.Length, 805535744L);
		byte[] array = new byte[262144];
		List<(long, uint, uint, double)> list = new List<(long, uint, uint, double)>();
		int num3;
		for (; num < num2; num += num3 - 16)
		{
			fs.Seek(num, SeekOrigin.Begin);
			num3 = fs.Read(array, 0, (int)Math.Min(262144L, num2 - num));
			if (num3 < 8)
			{
				break;
			}
			for (int i = 0; i <= num3 - 24; i++)
			{
				if (array[i] != 137 || array[i + 1] != 80 || array[i + 2] != 78 || array[i + 3] != 71 || array[i + 4] != 13 || array[i + 5] != 10 || array[i + 6] != 26 || array[i + 7] != 10)
				{
					continue;
				}
				long num4 = num + i;
				if (array[i + 8] != 0 || array[i + 9] != 0 || array[i + 10] != 0 || array[i + 11] != 13 || array[i + 12] != 73 || array[i + 13] != 72 || array[i + 14] != 68 || array[i + 15] != 82)
				{
					continue;
				}
				uint num5 = (uint)((array[i + 16] << 24) | (array[i + 17] << 16) | (array[i + 18] << 8) | array[i + 19]);
				uint num6 = (uint)((array[i + 20] << 24) | (array[i + 21] << 16) | (array[i + 22] << 8) | array[i + 23]);
				double num7 = ((num6 == 0) ? 0.0 : ((double)num5 / (double)num6));
				if (!IsBackgroundCandidate(num5, num6, num7))
				{
					continue;
				}
				double num8 = Math.Abs(num7 - 1.7777777777777777);
				double num9 = Math.Log(Math.Max(1.0, (double)num5 * (double)num6));
				list.Add((num4, num5, num6, num9 - num8 * 10.0));
				if (IsStrongBackgroundCandidate(num5, num6, num7))
				{
					byte[] array2 = ReadPngBytes(fs, num4, iendMarker, 33554432);
					if (array2 != null)
					{
						return array2;
					}
				}
			}
		}
		foreach (var item in list.OrderByDescending<(long, uint, uint, double), double>(((long Offset, uint Width, uint Height, double Score) c) => c.Score))
		{
			byte[] array3 = ReadPngBytes(fs, item.Item1, iendMarker, 33554432);
			if (array3 != null)
			{
				return array3;
			}
		}
		return null;
	}

	private static bool IsBackgroundCandidate(uint width, uint height, double ratio)
	{
		if (width >= 960 && height >= 540 && ratio >= 1.7)
		{
			return ratio <= 1.86;
		}
		return false;
	}

	private static bool IsStrongBackgroundCandidate(uint width, uint height, double ratio)
	{
		if (width >= 1280 && height >= 720 && ratio >= 1.74)
		{
			return ratio <= 1.82;
		}
		return false;
	}

	private static byte[]? ReadPngBytes(FileStream fs, long start, byte[] iendMarker, int maxSize)
	{
		long num = Math.Min(maxSize, fs.Length - start);
		if (num < 8)
		{
			return null;
		}
		byte[] array = new byte[(int)num];
		fs.Seek(start, SeekOrigin.Begin);
		int num2 = fs.Read(array, 0, array.Length);
		for (int i = 0; i <= num2 - 8; i++)
		{
			if (array[i] == iendMarker[0] && array[i + 1] == iendMarker[1] && array[i + 2] == iendMarker[2] && array[i + 3] == iendMarker[3] && array[i + 4] == iendMarker[4] && array[i + 5] == iendMarker[5] && array[i + 6] == iendMarker[6] && array[i + 7] == iendMarker[7])
			{
				int num3 = i + 8;
				byte[] array2 = new byte[num3];
				Array.Copy(array, array2, num3);
				return array2;
			}
		}
		if (num2 > 0)
		{
			byte[] array3 = new byte[num2];
			Array.Copy(array, array3, num2);
			return array3;
		}
		return null;
	}

	private static byte[] ReadBytes(FileStream fs, long offset, int count)
	{
		fs.Seek(offset, SeekOrigin.Begin);
		byte[] array = new byte[count];
		int num = fs.Read(array, 0, count);
		if (num < count)
		{
			Array.Resize(ref array, num);
		}
		return array;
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
