using System;
using System.IO;
using System.Text;
using System.Text.Json;
using LibProsperoPkg.Remake.Gui.Models;

namespace LibProsperoPkg.Remake.Gui.Services;

internal sealed class SourceMetadataReader
{
	private readonly AmprLz4PackInspector amprLz4Inspector = new AmprLz4PackInspector();

	public SourceMetadata Read(string sourceFolder)
	{
		if (!Directory.Exists(sourceFolder))
		{
			return SourceMetadata.Missing();
		}
		AmprLz4Info amprLz = amprLz4Inspector.Inspect(sourceFolder);
		string path = Path.Combine(sourceFolder, "sce_sys", "param.json");
		if (!File.Exists(path))
		{
			return new SourceMetadata(ParamJsonExists: false, null, null, null, null, "", null, null, amprLz, null);
		}
		try
		{
			using JsonDocument jsonDocument = JsonDocument.Parse(File.ReadAllText(path, Encoding.UTF8));
			JsonElement rootElement = jsonDocument.RootElement;
			JsonElement value;
			string contentId = (rootElement.TryGetProperty("contentId", out value) ? value.GetString() : null);
			JsonElement value2;
			string titleId = (rootElement.TryGetProperty("titleId", out value2) ? value2.GetString() : TitleIdFromContentId(contentId));
			string version = null;
			JsonElement value4;
			if (rootElement.TryGetProperty("contentVersion", out var value3))
			{
				version = NormalizeContentVersion(value3.GetString());
			}
			else if (rootElement.TryGetProperty("masterVersion", out value4))
			{
				version = NormalizeContentVersion(value4.GetString());
			}
			return new SourceMetadata(ParamJsonExists: true, contentId, titleId, ReadLocalizedTitle(rootElement), version, DetectRegionFromContentId(contentId), FirstExisting(sourceFolder, "icon0.png", "pic1.png"), FirstExisting(sourceFolder, "pic0.png", "background.png"), amprLz, null);
		}
		catch (Exception ex)
		{
			return SourceMetadata.Failed(ex.Message);
		}
	}

	private static string? ReadLocalizedTitle(JsonElement root)
	{
		if (!root.TryGetProperty("localizedParameters", out var value) || value.ValueKind != JsonValueKind.Object)
		{
			return null;
		}
		JsonElement value2;
		string text = (value.TryGetProperty("defaultLanguage", out value2) ? value2.GetString() : null);
		if (text != null && value.TryGetProperty(text, out var value3) && value3.TryGetProperty("titleName", out var value4))
		{
			return value4.GetString();
		}
		foreach (JsonProperty item in value.EnumerateObject())
		{
			if (item.Value.ValueKind == JsonValueKind.Object && item.Value.TryGetProperty("titleName", out var value5))
			{
				return value5.GetString();
			}
		}
		return null;
	}

	private static string? NormalizeContentVersion(string? version)
	{
		if (string.IsNullOrWhiteSpace(version))
		{
			return null;
		}
		string[] array = version.Split('.', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
		int num = array.Length;
		bool flag = ((num < 2 || num > 3) ? true : false);
		if (flag || !int.TryParse(array[0], out var result) || !int.TryParse(array[1], out var result2))
		{
			return null;
		}
		if (array.Length == 3 && int.TryParse(array[2], out var result3))
		{
			return $"{Math.Clamp(result, 0, 99):00}.{Math.Clamp(result2, 0, 999):000}.{Math.Clamp(result3, 0, 999):000}";
		}
		return $"{Math.Clamp(result, 0, 99):00}.{Math.Clamp(result2, 0, 999):000}";
	}

	private static string? FirstExisting(string sourceFolder, params string[] names)
	{
		foreach (string path in names)
		{
			string text = Path.Combine(sourceFolder, "sce_sys", path);
			if (File.Exists(text))
			{
				return text;
			}
		}
		return null;
	}

	private static string? TitleIdFromContentId(string? contentId)
	{
		if (string.IsNullOrWhiteSpace(contentId) || contentId.Length < 16)
		{
			return null;
		}
		return contentId.Substring(7, 9).ToUpperInvariant();
	}

	public static string DetectRegionFromContentId(string? contentId)
	{
		if (string.IsNullOrWhiteSpace(contentId) || contentId.Length < 2)
		{
			return "";
		}
		switch (contentId.Substring(0, 2).ToUpperInvariant())
		{
		case "UP":
			return "USA";
		case "EP":
			return "EUR";
		case "JP":
			return "JPN";
		case "HP":
		case "AP":
			return "ASIA";
		case "KP":
			return "KOR";
		default:
			return "";
		}
	}
}
