using System;
using System.Buffers.Binary;
using System.Globalization;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Text.Json;
using System.Xml.Linq;
using LibProsperoPkg.PKG;
using LibProsperoPkg.Remake.Gui.Models;

namespace LibProsperoPkg.Remake.Gui.Services;

internal sealed class PackageMetadataReader
{
	public PackageReadResult Read(string packagePath)
	{
		if (!File.Exists(packagePath))
		{
			throw new FileNotFoundException("O PKG selecionado não existe.", packagePath);
		}
		using FileStream stream = File.Open(packagePath, FileMode.Open, FileAccess.Read, FileShare.Read);
		ProsperoPkg prosperoPkg = ProsperoPkgReader.Read(stream);
		long baseOffset = ((prosperoPkg.Fih == null) ? 0 : checked((long)prosperoPkg.Fih.EmbeddedCntOffset));
		ProsperoPkgHeader header = prosperoPkg.Header;
		FileInfo fileInfo = new FileInfo(packagePath);
		string text = header?.ContentId ?? "";
		string text2 = TitleIdFromContentId(text);
		string text3 = null;
		string text4 = null;
		string text5 = null;
		string value = null;
		string value2 = null;
		string value3 = null;
		string text6 = "-";
		string text7 = "-";
		byte[] array = ReadEntryBytes(stream, prosperoPkg, baseOffset, ProsperoEntryId.ParamJson, "param.json");
		if (array != null)
		{
			using JsonDocument jsonDocument = JsonDocument.Parse(array);
			JsonElement rootElement = jsonDocument.RootElement;
			text = ReadString(rootElement, "contentId") ?? text;
			text2 = ReadString(rootElement, "titleId") ?? TitleIdFromContentId(text);
			text3 = ReadLocalizedTitle(rootElement);
			text4 = ReadString(rootElement, "contentVersion");
			text5 = ReadString(rootElement, "masterVersion");
			value = ReadString(rootElement, "conceptId");
			value2 = ReadString(rootElement, "applicationDrmType");
			value3 = ReadJsonValue(rootElement, "applicationCategoryType");
			text6 = FormatSystemVersion(ReadString(rootElement, "requiredSystemSoftwareVersion"));
			text7 = FormatSystemVersion(ReadString(rootElement, "sdkVersion"));
		}
		XDocument xDocument = ReadPfsImageXml(stream);
		if (xDocument != null)
		{
			text = FirstText(xDocument, "content-id") ?? FirstText(xDocument, "contentId") ?? text;
			if (text2 == null)
			{
				text2 = TitleIdFromContentId(text);
			}
			if (text3 == null)
			{
				text3 = FirstText(xDocument, "titleName");
			}
			if (text4 == null)
			{
				text4 = FirstText(xDocument, "content-version");
			}
			text6 = PreferVersion(text6, FirstText(xDocument, "requiredSystemSoftwareVersion"));
			text7 = PreferVersion(text7, FirstText(xDocument, "sdkVersion"));
		}
		string value4 = NormalizeContentVersion(text4) ?? NormalizeContentVersion(text5);
		int value5 = prosperoPkg.Entries.Count((ProsperoPkgEntry entry) => !entry.Encrypted);
		return new PackageReadResult(packagePath, PackageKind(prosperoPkg.Type), Dash(text), Dash(text2), Dash(text3), Dash(value4), Dash(text4), Dash(text5), Dash(SourceMetadataReader.DetectRegionFromContentId(text)), PackageType(header?.ContentType), Dash(value), Dash(value2), Dash(value3), text6, text7, $"{fileInfo.Length:N0} bytes", $"{prosperoPkg.Entries.Count:N0} entradas / {value5:N0} legíveis", ReadEntryBytes(stream, prosperoPkg, baseOffset, ProsperoEntryId.Icon0Png, "icon0.png"), ReadEntryBytes(stream, prosperoPkg, baseOffset, ProsperoEntryId.Pic0Png, "pic0.png"));
	}

	private static byte[]? ReadEntryBytes(Stream stream, ProsperoPkg package, long baseOffset, ProsperoEntryId id, params string[] names)
	{
		ProsperoPkgEntry prosperoPkgEntry = package.Entries.FirstOrDefault((ProsperoPkgEntry item) => item.Id == id && !item.Encrypted) ?? package.Entries.FirstOrDefault((ProsperoPkgEntry item) => !item.Encrypted && names.Any((string name) => IsEntryName(item, name)));
		if (prosperoPkgEntry == null || prosperoPkgEntry.Encrypted || prosperoPkgEntry.DataSize == 0)
		{
			return null;
		}
		long num = checked(baseOffset + prosperoPkgEntry.DataOffset);
		if (num < 0 || num + prosperoPkgEntry.DataSize > stream.Length)
		{
			return null;
		}
		byte[] array = new byte[prosperoPkgEntry.DataSize];
		stream.Position = num;
		stream.ReadExactly(array);
		return array;
	}

	private static bool IsEntryName(ProsperoPkgEntry entry, string name)
	{
		if (!string.Equals(entry.Name, name, StringComparison.OrdinalIgnoreCase))
		{
			return string.Equals(Path.GetFileName(entry.Name ?? ""), name, StringComparison.OrdinalIgnoreCase);
		}
		return true;
	}

	private static XDocument? ReadPfsImageXml(Stream stream)
	{
		try
		{
			byte[] array = ReadTrailingZip(stream);
			if (array == null)
			{
				return null;
			}
			using MemoryStream stream2 = new MemoryStream(array, writable: false);
			using ZipArchive zipArchive = new ZipArchive(stream2, ZipArchiveMode.Read, leaveOpen: false);
			ZipArchiveEntry zipArchiveEntry = zipArchive.Entries.FirstOrDefault((ZipArchiveEntry item) => string.Equals(item.FullName, "common/etc/pfsimage.xml", StringComparison.OrdinalIgnoreCase));
			if (zipArchiveEntry == null)
			{
				return null;
			}
			using Stream stream3 = zipArchiveEntry.Open();
			return XDocument.Load(stream3);
		}
		catch
		{
			return null;
		}
		finally
		{
			stream.Position = 0L;
		}
	}

	private static byte[]? ReadTrailingZip(Stream stream)
	{
		if (!stream.CanSeek || stream.Length < 22)
		{
			return null;
		}
		int num = (int)Math.Min(stream.Length, 66000L);
		byte[] array = new byte[num];
		stream.Position = stream.Length - num;
		stream.ReadExactly(array);
		for (int num2 = array.Length - 22; num2 >= 0; num2--)
		{
			if (BinaryPrimitives.ReadUInt32LittleEndian(array.AsSpan(num2, 4)) == 101010256)
			{
				ushort num3 = BinaryPrimitives.ReadUInt16LittleEndian(array.AsSpan(num2 + 20, 2));
				if (num2 + 22 + num3 == array.Length)
				{
					uint num4 = BinaryPrimitives.ReadUInt32LittleEndian(array.AsSpan(num2 + 12, 4));
					uint num5 = BinaryPrimitives.ReadUInt32LittleEndian(array.AsSpan(num2 + 16, 4));
					long num6 = stream.Length - num + num2 - num4 - num5;
					if (num6 < 0 || num6 >= stream.Length)
					{
						return null;
					}
					byte[] array2 = new byte[checked((int)(stream.Length - num6))];
					stream.Position = num6;
					stream.ReadExactly(array2);
					return array2;
				}
			}
		}
		return null;
	}

	private static string? ReadLocalizedTitle(JsonElement root)
	{
		if (!root.TryGetProperty("localizedParameters", out var value) || value.ValueKind != JsonValueKind.Object)
		{
			return null;
		}
		string text = ReadString(value, "defaultLanguage");
		if (text != null && value.TryGetProperty(text, out var value2) && value2.ValueKind == JsonValueKind.Object && value2.TryGetProperty("titleName", out var value3))
		{
			return value3.GetString();
		}
		foreach (JsonProperty item in value.EnumerateObject())
		{
			if (item.Value.ValueKind == JsonValueKind.Object && item.Value.TryGetProperty("titleName", out var value4))
			{
				return value4.GetString();
			}
		}
		return null;
	}

	private static string? ReadString(JsonElement root, string propertyName)
	{
		if (!root.TryGetProperty(propertyName, out var value))
		{
			return null;
		}
		return value.GetString();
	}

	private static string? ReadJsonValue(JsonElement root, string propertyName)
	{
		if (!root.TryGetProperty(propertyName, out var value))
		{
			return null;
		}
		if (value.ValueKind != JsonValueKind.String)
		{
			return value.GetRawText();
		}
		return value.GetString();
	}

	private static string? FirstText(XDocument document, string localName)
	{
		return document.Descendants().FirstOrDefault((XElement element) => string.Equals(element.Name.LocalName, localName, StringComparison.OrdinalIgnoreCase))?.Value;
	}

	private static string PreferVersion(string current, string? fallback)
	{
		if (!(current == "-") || string.IsNullOrWhiteSpace(fallback))
		{
			return current;
		}
		return FormatSystemVersion(fallback);
	}

	private static string? NormalizeContentVersion(string? version)
	{
		if (string.IsNullOrWhiteSpace(version))
		{
			return null;
		}
		string[] array = version.Split('.');
		if (array.Length < 2 || !int.TryParse(array[0], out var result) || !int.TryParse(array[1], out var result2))
		{
			return null;
		}
		return $"{Math.Clamp(result, 0, 99):00}.{Math.Clamp(result2, 0, 99):00}";
	}

	private static string FormatSystemVersion(string? hexVersion)
	{
		if (string.IsNullOrWhiteSpace(hexVersion))
		{
			return "-";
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

	private static string? TitleIdFromContentId(string? contentId)
	{
		if (!string.IsNullOrWhiteSpace(contentId) && contentId.Length >= 16)
		{
			return contentId.Substring(7, 9).ToUpperInvariant();
		}
		return null;
	}

	private static string PackageKind(ProsperoPkgType type)
	{
		return type switch
		{
			ProsperoPkgType.Meta => "CNT metadata", 
			ProsperoPkgType.FullRetail => "FIH retail", 
			ProsperoPkgType.FullDebug => "FIH debug", 
			_ => type.ToString(), 
		};
	}

	private static string PackageType(uint? contentType)
	{
		return contentType switch
		{
			32u => "Application (APP)", 
			33u => "Additional content (AC)", 
			34u => "Additional content no data (AL)", 
			null => "-", 
			_ => $"0x{contentType.Value:X8}", 
		};
	}

	private static string Dash(string? value)
	{
		if (!string.IsNullOrWhiteSpace(value))
		{
			return value;
		}
		return "-";
	}
}
