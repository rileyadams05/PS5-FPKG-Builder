using System;
using System.Collections.Generic;
using System.IO;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;
using System.Threading.Tasks;
using LibProsperoPkg.Remake.Gui.ImageReaders.Models;

namespace LibProsperoPkg.Remake.Gui.ImageReaders.Services;

public class ExfatReaderService
{
	private record struct DirEntry(string Name, bool IsDir, uint StartCluster, long DataSize, bool NoFatChain);

	private const bool DEBUG_EXTRACT_TITLE = false;

	private static readonly object _debugLock = new object();

	private static readonly byte[] ExfatSignature = Encoding.ASCII.GetBytes("EXFAT   ");

	private static void DebugLog(string message)
	{
	}

	private static byte UpperAscii(byte b)
	{
		return (byte)((b >= 97 && b <= 122) ? (b - 32) : b);
	}

	public async Task<PkgMetadata> ReadAsync(string filePath)
	{
		PkgMetadata meta = new PkgMetadata
		{
			FilePath = filePath,
			FileName = Path.GetFileName(filePath),
			FileSize = new FileInfo(filePath).Length,
			PackageType = "EXFAT",
			ContentId = "—",
			TitleId = FallbackTitleId(filePath)
		};
		await Task.Run(delegate
		{
			using FileStream fs = new FileStream(filePath, FileMode.Open, FileAccess.Read, FileShare.Read, 65536);
			ParseExfatTree(fs, meta);
		});
		meta.PackageDigest = string.Empty;
		return meta;
	}

	public static void ParseExfatTree(Stream fs, PkgMetadata meta, bool allowPackageTypeOverride = true)
	{
		byte[] array = ReadBytes(fs, 3L, 8);
		for (int i = 0; i < 8; i++)
		{
			if (UpperAscii(array[i]) != ExfatSignature[i])
			{
				if (allowPackageTypeOverride)
				{
					meta.PackageType = "UNKNOWN";
				}
				return;
			}
		}
		byte value = ReadByte(fs, 108L);
		byte value2 = ReadByte(fs, 109L);
		uint num = ReadUInt32LE(fs, 80L);
		uint num2 = ReadUInt32LE(fs, 84L);
		uint heapOff = ReadUInt32LE(fs, 88L);
		uint num3 = ReadUInt32LE(fs, 96L);
		long sectorSize = 1L << Math.Clamp((int)value, 9, 12);
		long clusterSize = sectorSize << Math.Clamp((int)value2, 0, 25);
		long offset = num * sectorSize;
		long num4 = Math.Min(num2 * sectorSize, 67108864L);
		fs.Seek(offset, SeekOrigin.Begin);
		byte[] fat = new byte[num4];
		ReadFully(fs, fat, 0, fat.Length);
		if (num3 < 2)
		{
			return;
		}
		byte[] data;
		try
		{
			data = ReadChain(num3, clusterSize * 4);
		}
		catch
		{
			return;
		}
		List<DirEntry> list = ParseDir(data);
		foreach (DirEntry item in list)
		{
			if (!string.Equals(item.Name, "fakelib", StringComparison.OrdinalIgnoreCase) || !item.IsDir)
			{
				continue;
			}
			if (item.StartCluster < 2)
			{
				break;
			}
			try
			{
				long maxBytes = ((item.DataSize > 0) ? item.DataSize : clusterSize);
				foreach (DirEntry item2 in ParseDir(ReadChain(item.StartCluster, maxBytes, item.NoFatChain)))
				{
					if (!item2.IsDir && string.Equals(item2.Name, "libSceAmpr.sprx", StringComparison.OrdinalIgnoreCase))
					{
						meta.HasAprEmu = true;
						break;
					}
				}
			}
			catch
			{
			}
			break;
		}
		DirEntry dirEntry = default(DirEntry);
		foreach (DirEntry item3 in list)
		{
			if (string.Equals(item3.Name, "sce_sys", StringComparison.OrdinalIgnoreCase) && item3.IsDir)
			{
				dirEntry = item3;
				break;
			}
		}
		if (dirEntry.Name == null || dirEntry.StartCluster < 2)
		{
			return;
		}
		long maxBytes2 = ((dirEntry.DataSize > 0) ? dirEntry.DataSize : clusterSize);
		byte[] data2;
		try
		{
			data2 = ReadChain(dirEntry.StartCluster, maxBytes2, dirEntry.NoFatChain);
		}
		catch
		{
			return;
		}
		List<DirEntry> list2 = ParseDir(data2);
		foreach (DirEntry item4 in list2)
		{
			if (!string.Equals(item4.Name, "param.json", StringComparison.OrdinalIgnoreCase))
			{
				continue;
			}
			if (item4.StartCluster < 2 || item4.DataSize <= 0)
			{
				break;
			}
			try
			{
				using JsonDocument jsonDocument = JsonDocument.Parse(ReadChain(item4.StartCluster, item4.DataSize, item4.NoFatChain));
				JsonElement rootElement = jsonDocument.RootElement;
				if (rootElement.TryGetProperty("contentId", out var value3) && !string.IsNullOrWhiteSpace(value3.GetString()))
				{
					meta.ContentId = value3.GetString();
					meta.Region = PkgMetadata.DetectRegionFromContentId(meta.ContentId);
				}
				if (rootElement.TryGetProperty("titleId", out var value4) && !string.IsNullOrWhiteSpace(value4.GetString()))
				{
					meta.TitleId = value4.GetString();
				}
				string[] array2 = new string[4] { "contentVersion", "masterVersion", "appVersion", "version" };
				foreach (string propertyName in array2)
				{
					if (rootElement.TryGetProperty(propertyName, out var value5) && value5.ValueKind == JsonValueKind.String && !string.IsNullOrWhiteSpace(value5.GetString()))
					{
						meta.Version = value5.GetString().Trim();
						break;
					}
				}
				ExtractGameTitle(rootElement, meta);
			}
			catch
			{
			}
			break;
		}
		foreach (DirEntry item5 in list2)
		{
			if (!string.Equals(item5.Name, "icon0.png", StringComparison.OrdinalIgnoreCase))
			{
				continue;
			}
			if (item5.StartCluster >= 2 && item5.DataSize > 0 && item5.DataSize <= 10485760)
			{
				try
				{
					meta.IconBytes = ReadChain(item5.StartCluster, item5.DataSize, item5.NoFatChain);
				}
				catch
				{
				}
			}
			break;
		}
		foreach (DirEntry item6 in list2)
		{
			if (string.Equals(item6.Name, "pic0.png", StringComparison.OrdinalIgnoreCase) || string.Equals(item6.Name, "pic1.png", StringComparison.OrdinalIgnoreCase) || string.Equals(item6.Name, "background.png", StringComparison.OrdinalIgnoreCase))
			{
				if (item6.StartCluster < 2 || item6.DataSize <= 0 || item6.DataSize > 33554432)
				{
					break;
				}
				try
				{
					meta.BackgroundBytes = ReadChain(item6.StartCluster, item6.DataSize, item6.NoFatChain);
					break;
				}
				catch
				{
					break;
				}
			}
		}
		long ClusterToOffset(uint cluster)
		{
			return heapOff * sectorSize + ((long)cluster - 2L) * clusterSize;
		}
		uint NextCluster(uint cluster)
		{
			long num5 = (long)cluster * 4L;
			if (num5 + 4 <= fat.Length)
			{
				return BitConverter.ToUInt32(fat, (int)num5);
			}
			return uint.MaxValue;
		}
		static List<DirEntry> ParseDir(byte[] array3)
		{
			List<DirEntry> list3 = new List<DirEntry>();
			int num5 = 0;
			while (num5 + 32 <= array3.Length)
			{
				switch (array3[num5])
				{
				default:
					num5 += 32;
					continue;
				case 133:
				{
					int num6 = array3[num5 + 1];
					bool isDir = (BitConverter.ToUInt16(array3, num5 + 4) & 0x10) != 0;
					if (num5 + 64 <= array3.Length && array3[num5 + 32] == 192)
					{
						bool noFatChain = (array3[num5 + 32 + 1] & 2) != 0;
						uint startCluster = BitConverter.ToUInt32(array3, num5 + 52);
						long dataSize = BitConverter.ToInt64(array3, num5 + 56);
						StringBuilder stringBuilder = new StringBuilder();
						for (int k = 1; k < num6; k++)
						{
							int num7 = num5 + 32 + k * 32;
							if (num7 + 32 > array3.Length || array3[num7] != 193)
							{
								break;
							}
							for (int l = 0; l < 30; l += 2)
							{
								ushort num8 = BitConverter.ToUInt16(array3, num7 + 2 + l);
								if (num8 == 0)
								{
									break;
								}
								stringBuilder.Append((char)num8);
							}
						}
						list3.Add(new DirEntry(stringBuilder.ToString(), isDir, startCluster, dataSize, noFatChain));
					}
					num5 += 32 * (1 + num6);
					continue;
				}
				case 0:
					break;
				}
				break;
			}
			return list3;
		}
		byte[] ReadChain(uint start, long num7, bool noFatChain = false)
		{
			List<byte[]> list3 = new List<byte[]>();
			long num5 = 0L;
			for (uint num6 = start; num6 >= 2 && num5 < num7 && (noFatChain || num6 < 4294967288u); num6 = (noFatChain ? (num6 + 1) : NextCluster(num6)))
			{
				long num8 = Math.Min(clusterSize, num7 - num5);
				byte[] array3 = new byte[num8];
				try
				{
					fs.Seek(ClusterToOffset(num6), SeekOrigin.Begin);
					int num9 = fs.Read(array3, 0, (int)num8);
					if (num9 > 0)
					{
						if (num9 < array3.Length)
						{
							Array.Resize(ref array3, num9);
						}
						list3.Add(array3);
						num5 += array3.Length;
						continue;
					}
				}
				catch
				{
				}
				break;
			}
			byte[] array4 = new byte[num5];
			int num10 = 0;
			foreach (byte[] item7 in list3)
			{
				item7.CopyTo(array4, num10);
				num10 += item7.Length;
			}
			return array4;
		}
	}

	private static string FallbackTitleId(string filePath)
	{
		string fileNameWithoutExtension = Path.GetFileNameWithoutExtension(filePath);
		Match match = Regex.Match(fileNameWithoutExtension, "(PPSA|CUSA|PUSA|PCSE|PCSB|PCAS|PCJS|BCUS|BCES|BLAS|BLJM|BCAS|BCJS|NPUB|NPEB|NPJB|NPAS|SLES|SLPS)\\d+", RegexOptions.IgnoreCase);
		if (!match.Success)
		{
			return fileNameWithoutExtension;
		}
		return match.Value.ToUpperInvariant();
	}

	public static void ExtractGameTitle(JsonElement root, PkgMetadata meta)
	{
		DebugLog("=== ExtractGameTitle INICIO ===");
		DebugLog("  TitleId=" + meta.TitleId + " FileName=" + meta.FileName);
		List<string> list = new List<string>();
		foreach (JsonProperty item in root.EnumerateObject())
		{
			list.Add($"{item.Name}({item.Value.ValueKind})");
		}
		DebugLog("  Chaves raiz: [" + string.Join(", ", list) + "]");
		string[] array = new string[4] { "title", "titleName", "localizedTitle", "name" };
		foreach (string text in array)
		{
			DebugLog("  Tentando raiz." + text + "...");
			if (root.TryGetProperty(text, out var value))
			{
				DebugLog($"    Encontrado! ValueKind={value.ValueKind}");
				if (value.ValueKind == JsonValueKind.String && !string.IsNullOrWhiteSpace(value.GetString()))
				{
					meta.GameTitle = value.GetString().Trim();
					DebugLog($"  >>> SUCESSO (raiz.{text}): '{meta.GameTitle}' <<<");
					return;
				}
				if (value.ValueKind == JsonValueKind.Object)
				{
					DebugLog("    É objeto (não string), pulando...");
				}
			}
			else
			{
				DebugLog("    Não encontrado.");
			}
		}
		DebugLog("  Nada no raiz, procurando em chaves de locale...");
		foreach (JsonProperty item2 in root.EnumerateObject())
		{
			bool flag = IsLanguageKey(item2.Name);
			DebugLog($"  Chave '{item2.Name}' -> IsLanguage={flag} ValueKind={item2.Value.ValueKind}");
			if (flag)
			{
				if (item2.Value.ValueKind != JsonValueKind.Object)
				{
					DebugLog("    Não é objeto, pulando.");
				}
				else if (TryExtractFromLocaleObject(item2.Value, item2.Name, meta))
				{
					return;
				}
			}
		}
		DebugLog("  Nada em chaves de locale diretas, tentando 'localizedParameters'...");
		if (root.TryGetProperty("localizedParameters", out var value2) && value2.ValueKind == JsonValueKind.Object)
		{
			DebugLog("  'localizedParameters' é objeto, iterando...");
			foreach (JsonProperty item3 in value2.EnumerateObject())
			{
				bool flag2 = IsLanguageKey(item3.Name);
				DebugLog($"    localizedParameters.'{item3.Name}' -> IsLanguage={flag2} ValueKind={item3.Value.ValueKind}");
				if (flag2 && item3.Value.ValueKind == JsonValueKind.Object && TryExtractFromLocaleObject(item3.Value, "localizedParameters." + item3.Name, meta))
				{
					return;
				}
			}
		}
		DebugLog("  >>> FALHOU: título não encontrado em lugar nenhum. <<<");
	}

	private static bool TryExtractFromLocaleObject(JsonElement localeObj, string path, PkgMetadata meta)
	{
		List<string> list = new List<string>();
		foreach (JsonProperty item in localeObj.EnumerateObject())
		{
			list.Add($"{item.Name}({item.Value.ValueKind})");
		}
		DebugLog($"    Sub-chaves de '{path}': [{string.Join(", ", list)}]");
		string[] array = new string[3] { "titleName", "title", "name" };
		foreach (string text in array)
		{
			DebugLog($"    Tentando '{path}'.{text}...");
			if (localeObj.TryGetProperty(text, out var value) && value.ValueKind == JsonValueKind.String && !string.IsNullOrWhiteSpace(value.GetString()))
			{
				meta.GameTitle = value.GetString().Trim();
				DebugLog($"  >>> SUCESSO ('{path}'.{text}): '{meta.GameTitle}' <<<");
				return true;
			}
		}
		DebugLog("    Nada em '" + path + "'.");
		return false;
	}

	private static bool IsLanguageKey(string key)
	{
		int length = key.Length;
		if ((length < 2 || length > 5) ? true : false)
		{
			return false;
		}
		if (key != null)
		{
			length = key.Length;
			if (length != 2)
			{
				if (length == 5)
				{
					switch (key[3])
					{
					case 'U':
						break;
					case 'G':
						goto IL_0239;
					case 'B':
						goto IL_024e;
					case 'P':
						goto IL_0263;
					case 'E':
						goto IL_0288;
					case 'M':
						goto IL_029d;
					case 'F':
						goto IL_02b2;
					case 'D':
						goto IL_02c7;
					case 'I':
						goto IL_02dc;
					case 'J':
						goto IL_02eb;
					case 'K':
						goto IL_02fa;
					case 'C':
						goto IL_0309;
					case 'T':
						goto IL_0318;
					case 'R':
						goto IL_0334;
					case 'S':
						goto IL_0343;
					case 'N':
						goto IL_0352;
					default:
						goto IL_0363;
					}
					if (key == "en-US")
					{
						goto IL_035f;
					}
				}
			}
			else
			{
				switch (key[0])
				{
				case 'e':
					break;
				case 'p':
					goto IL_012d;
				case 'f':
					goto IL_0152;
				case 'd':
					goto IL_0167;
				case 'i':
					goto IL_017c;
				case 'j':
					goto IL_0191;
				case 'k':
					goto IL_01a6;
				case 'z':
					goto IL_01bb;
				case 'r':
					goto IL_01d0;
				case 'a':
					goto IL_01e5;
				case 'n':
					goto IL_01fa;
				case 't':
					goto IL_020f;
				default:
					goto IL_0363;
				}
				if (key == "en" || key == "es")
				{
					goto IL_035f;
				}
			}
		}
		goto IL_0363;
		IL_02eb:
		if (key == "ja-JP")
		{
			goto IL_035f;
		}
		goto IL_0363;
		IL_02fa:
		if (key == "ko-KR")
		{
			goto IL_035f;
		}
		goto IL_0363;
		IL_02dc:
		if (key == "it-IT")
		{
			goto IL_035f;
		}
		goto IL_0363;
		IL_0239:
		if (key == "en-GB")
		{
			goto IL_035f;
		}
		goto IL_0363;
		IL_0352:
		if (key == "nl-NL")
		{
			goto IL_035f;
		}
		goto IL_0363;
		IL_0263:
		if (key == "pt-PT" || key == "pl-PL")
		{
			goto IL_035f;
		}
		goto IL_0363;
		IL_0334:
		if (key == "ru-RU")
		{
			goto IL_035f;
		}
		goto IL_0363;
		IL_01e5:
		if (key == "ar")
		{
			goto IL_035f;
		}
		goto IL_0363;
		IL_0167:
		if (key == "de")
		{
			goto IL_035f;
		}
		goto IL_0363;
		IL_035f:
		return true;
		IL_0363:
		return false;
		IL_0152:
		if (key == "fr")
		{
			goto IL_035f;
		}
		goto IL_0363;
		IL_017c:
		if (key == "it")
		{
			goto IL_035f;
		}
		goto IL_0363;
		IL_0191:
		if (key == "ja")
		{
			goto IL_035f;
		}
		goto IL_0363;
		IL_01a6:
		if (key == "ko")
		{
			goto IL_035f;
		}
		goto IL_0363;
		IL_01fa:
		if (key == "nl")
		{
			goto IL_035f;
		}
		goto IL_0363;
		IL_012d:
		if (key == "pt" || key == "pl")
		{
			goto IL_035f;
		}
		goto IL_0363;
		IL_029d:
		if (key == "es-MX")
		{
			goto IL_035f;
		}
		goto IL_0363;
		IL_01d0:
		if (key == "ru")
		{
			goto IL_035f;
		}
		goto IL_0363;
		IL_020f:
		if (key == "tr")
		{
			goto IL_035f;
		}
		goto IL_0363;
		IL_01bb:
		if (key == "zh")
		{
			goto IL_035f;
		}
		goto IL_0363;
		IL_0318:
		if (key == "zh-TW" || key == "tr-TR")
		{
			goto IL_035f;
		}
		goto IL_0363;
		IL_0343:
		if (key == "ar-SA")
		{
			goto IL_035f;
		}
		goto IL_0363;
		IL_024e:
		if (key == "pt-BR")
		{
			goto IL_035f;
		}
		goto IL_0363;
		IL_0309:
		if (key == "zh-CN")
		{
			goto IL_035f;
		}
		goto IL_0363;
		IL_02c7:
		if (key == "de-DE")
		{
			goto IL_035f;
		}
		goto IL_0363;
		IL_0288:
		if (key == "es-ES")
		{
			goto IL_035f;
		}
		goto IL_0363;
		IL_02b2:
		if (key == "fr-FR")
		{
			goto IL_035f;
		}
		goto IL_0363;
	}

	private static byte ReadByte(Stream fs, long offset)
	{
		fs.Seek(offset, SeekOrigin.Begin);
		int num = fs.ReadByte();
		if (num >= 0)
		{
			return (byte)num;
		}
		return 0;
	}

	private static byte[] ReadBytes(Stream fs, long offset, int count)
	{
		fs.Seek(offset, SeekOrigin.Begin);
		byte[] array = new byte[count];
		int num = ReadFully(fs, array, 0, count);
		if (num < count)
		{
			Array.Resize(ref array, num);
		}
		return array;
	}

	private static uint ReadUInt32LE(Stream fs, long offset)
	{
		byte[] array = ReadBytes(fs, offset, 4);
		if (array.Length >= 4)
		{
			return BitConverter.ToUInt32(array, 0);
		}
		return 0u;
	}

	private static int ReadFully(Stream fs, byte[] buffer, int offset, int count)
	{
		int i;
		int num;
		for (i = 0; i < count; i += num)
		{
			num = fs.Read(buffer, offset + i, count - i);
			if (num <= 0)
			{
				break;
			}
		}
		return i;
	}
}
