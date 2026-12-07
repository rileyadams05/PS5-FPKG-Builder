using System;
using System.IO;
using System.Security.Cryptography;
using System.Text;
using System.Text.RegularExpressions;
using LibProsperoPkg.Remake.Gui.ImageReaders.Models;
using LibProsperoPkg.Remake.Gui.ImageReaders.Services;
using LibProsperoPkg.Remake.Gui.Models;

namespace LibProsperoPkg.Remake.Gui.Services;

internal sealed class ImagePreviewMetadataReader
{
	private readonly ExfatReaderService exfatReader = new ExfatReaderService();

	private readonly FfpfsReaderService ffpfsReader = new FfpfsReaderService();

	private readonly FfpkgReaderService ffpkgReader = new FfpkgReaderService();

	public SourceMetadata Read(string imagePath)
	{
		if (!File.Exists(imagePath))
		{
			return SourceMetadata.Missing();
		}
		try
		{
			PkgMetadata pkgMetadata;
			switch (Path.GetExtension(imagePath).ToLowerInvariant())
			{
			case ".exfat":
				pkgMetadata = exfatReader.ReadAsync(imagePath).GetAwaiter().GetResult();
				break;
			case ".ffpfs":
			case ".ffpfsc":
				pkgMetadata = ffpfsReader.ReadAsync(imagePath).GetAwaiter().GetResult();
				break;
			case ".ffpkg":
				pkgMetadata = ffpkgReader.ReadAsync(imagePath).GetAwaiter().GetResult();
				break;
			default:
				pkgMetadata = null;
				break;
			}
			PkgMetadata pkgMetadata2 = pkgMetadata;
			return (pkgMetadata2 == null) ? SourceMetadata.Missing() : ToSourceMetadata(imagePath, pkgMetadata2);
		}
		catch (Exception ex)
		{
			return SourceMetadata.Failed(ex.Message);
		}
	}

	private static SourceMetadata ToSourceMetadata(string imagePath, PkgMetadata metadata)
	{
		string text = BuildPreviewFolder(imagePath);
		Directory.CreateDirectory(text);
		string text2 = Path.Combine(text, "sce_sys");
		Directory.CreateDirectory(text2);
		string text3 = null;
		byte[] iconBytes = metadata.IconBytes;
		if (iconBytes != null && iconBytes.Length > 0)
		{
			text3 = Path.Combine(text2, "icon0.png");
			File.WriteAllBytes(text3, metadata.IconBytes);
		}
		string text4 = null;
		iconBytes = metadata.BackgroundBytes;
		if (iconBytes != null && iconBytes.Length > 0)
		{
			text4 = Path.Combine(text2, "pic0.png");
			File.WriteAllBytes(text4, metadata.BackgroundBytes);
		}
		string contentId = NormalizeDash(metadata.ContentId);
		string text5 = NormalizeDash(metadata.TitleId);
		if (string.IsNullOrWhiteSpace(text5))
		{
			text5 = SafeTitleIdFromFileName(imagePath);
		}
		return new SourceMetadata(ParamJsonExists: true, contentId, text5, NormalizeDash(metadata.GameTitle), NormalizeVersion(metadata.Version), string.IsNullOrWhiteSpace(metadata.Region) ? SourceMetadataReader.DetectRegionFromContentId(contentId) : metadata.Region, text3, text4, null, null);
	}

	private static string BuildPreviewFolder(string imagePath)
	{
		string s = Path.GetFullPath(imagePath).ToUpperInvariant();
		string text = Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(s))).Substring(0, 16);
		string text2 = ExtractionPath.SanitizeFileName(Path.GetFileNameWithoutExtension(imagePath));
		return Path.Combine(Path.GetTempPath(), "ps5-fpkg-builder-preview", text2 + "-" + text);
	}

	private static string? NormalizeDash(string? value)
	{
		if (string.IsNullOrWhiteSpace(value) || value.Trim() == "—" || value.Trim() == "-")
		{
			return null;
		}
		return value.Trim();
	}

	private static string? NormalizeVersion(string? value)
	{
		value = NormalizeDash(value);
		if (value == null)
		{
			return null;
		}
		string[] array = value.Split('.', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
		if (array.Length >= 2 && int.TryParse(array[0], out var result) && int.TryParse(array[1], out var result2))
		{
			if (array.Length >= 3 && int.TryParse(array[2], out var result3))
			{
				return $"{Math.Clamp(result, 0, 99):00}.{Math.Clamp(result2, 0, 999):000}.{Math.Clamp(result3, 0, 999):000}";
			}
			return $"{Math.Clamp(result, 0, 99):00}.{Math.Clamp(result2, 0, 999):000}";
		}
		string text = Regex.Replace(value, "\\D", string.Empty);
		if (text.Length >= 8 && int.TryParse(text.Substring(0, 2), out result) && int.TryParse(text.Substring(2, 3), out result2) && int.TryParse(text.Substring(5, 3), out var result4))
		{
			return $"{Math.Clamp(result, 0, 99):00}.{Math.Clamp(result2, 0, 999):000}.{Math.Clamp(result4, 0, 999):000}";
		}
		if (text.Length >= 5 && int.TryParse(text.Substring(0, 2), out result) && int.TryParse(text.Substring(2, 3), out result2))
		{
			return $"{Math.Clamp(result, 0, 99):00}.{Math.Clamp(result2, 0, 999):000}";
		}
		return null;
	}

	private static string? SafeTitleIdFromFileName(string imagePath)
	{
		Match match = Regex.Match(Path.GetFileNameWithoutExtension(imagePath), "(PPSA|CUSA)[0-9]{5}", RegexOptions.IgnoreCase);
		if (!match.Success)
		{
			return null;
		}
		return match.Value.ToUpperInvariant();
	}
}
