using System;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Runtime.CompilerServices;
using System.Text.RegularExpressions;
using LibProsperoPkg.Remake.Gui.Models;

namespace LibProsperoPkg.Remake.Gui.Services;

internal sealed class BuildRequestValidator
{
	private static readonly Regex ContentIdPattern = new Regex("^[A-Z]{2}[0-9]{4}-[A-Z]{4}[0-9]{5}_00-[A-Z0-9]{16}$", RegexOptions.Compiled | RegexOptions.CultureInvariant);

	public ValidationResult ValidateAndNormalize(BuildRequest request)
	{
		BuildRequest buildRequest = request.Clone();
		buildRequest.SourceFolder = buildRequest.SourceFolder.Trim();
		buildRequest.OutputFolder = buildRequest.OutputFolder.Trim();
		buildRequest.TemporaryDirectory = buildRequest.TemporaryDirectory.Trim();
		buildRequest.ContentId = buildRequest.ContentId.Trim().ToUpperInvariant();
		buildRequest.Title = buildRequest.Title.Trim();
		buildRequest.Version = buildRequest.Version.Trim();
		buildRequest.PublishingToolsLibraryPath = buildRequest.PublishingToolsLibraryPath.Trim();
		if (!Directory.Exists(buildRequest.SourceFolder))
		{
			return ValidationResult.Fail("A pasta fonte não existe.");
		}
		if (string.IsNullOrWhiteSpace(buildRequest.OutputFolder))
		{
			return ValidationResult.Fail("Escolha uma pasta de saída.");
		}
		try
		{
			buildRequest.SourceFolder = Path.TrimEndingDirectorySeparator(Path.GetFullPath(buildRequest.SourceFolder));
			buildRequest.OutputFolder = Path.TrimEndingDirectorySeparator(Path.GetFullPath(buildRequest.OutputFolder));
			buildRequest.TemporaryDirectory = Path.TrimEndingDirectorySeparator(Path.GetFullPath(string.IsNullOrWhiteSpace(buildRequest.TemporaryDirectory) ? Path.GetTempPath() : buildRequest.TemporaryDirectory));
		}
		catch (Exception ex)
		{
			return ValidationResult.Fail("Caminho inválido: " + ex.Message);
		}
		if (IsSameOrInside(buildRequest.OutputFolder, buildRequest.SourceFolder))
		{
			return ValidationResult.Fail("A pasta de saída não pode ficar dentro da pasta fonte.");
		}
		if (IsSameOrInside(buildRequest.TemporaryDirectory, buildRequest.SourceFolder))
		{
			return ValidationResult.Fail("A pasta temporária não pode ficar dentro da pasta fonte.");
		}
		if (!ContentIdPattern.IsMatch(buildRequest.ContentId))
		{
			return ValidationResult.Fail("Content ID deve seguir o formato UP0000-PPSA00000_00-XXXXXXXXXXXXXXXX.");
		}
		if (buildRequest.Passcode.Length != 32 || buildRequest.Passcode.Any((char c) => c > '\u007f'))
		{
			return ValidationResult.Fail("Passcode deve conter exatamente 32 caracteres ASCII.");
		}
		if (!TryNormalizeContentVersion(buildRequest.Version, out string normalized))
		{
			return ValidationResult.Fail("Versão deve seguir o formato NN.NNN.NNN, por exemplo 01.000.000.");
		}
		buildRequest.Version = normalized;
		if (buildRequest.OverrideSdkVersion && (buildRequest.SdkVersionMajor < 1 || buildRequest.SdkVersionMajor > 11))
		{
			return ValidationResult.Fail("SDK deve ficar entre 1.00 e 11.00.");
		}
		if (buildRequest.KrakenCompressionLevel < -4 || buildRequest.KrakenCompressionLevel > 9)
		{
			return ValidationResult.Fail("Nível Kraken deve ficar entre -4 e 9.");
		}
		if (buildRequest.KrakenMaxDegreeOfParallelism < 0 || buildRequest.KrakenMaxDegreeOfParallelism > 256)
		{
			return ValidationResult.Fail("Threads Kraken deve ficar entre 0 e 256.");
		}
		if (buildRequest.PlayGoChunkCount < 1 || buildRequest.PlayGoChunkCount > 64)
		{
			return ValidationResult.Fail("Chunks PlayGo deve ficar entre 1 e 64.");
		}
		string text = NormalizePublishingToolsPath(buildRequest);
		if (text != null)
		{
			return ValidationResult.Fail(text);
		}
		try
		{
			Directory.CreateDirectory(buildRequest.OutputFolder);
			Directory.CreateDirectory(buildRequest.TemporaryDirectory);
		}
		catch (Exception ex2)
		{
			return ValidationResult.Fail("Não foi possível criar pasta de saída ou temporária: " + ex2.Message);
		}
		return ValidationResult.Ok(buildRequest);
	}

	private static string? NormalizePublishingToolsPath(BuildRequest request)
	{
		request.PublishingToolsLibraryPath = "";
		return null;
	}

	private static bool TryNormalizeContentVersion(string value, out string normalized)
	{
		normalized = "";
		string[] array = value.Trim().Split('.');
		int num = array.Length;
		if ((num < 2 || num > 3) ? true : false)
		{
			return false;
		}
		if (!TryVersionPart(array[0], 99, out var parsed) || !TryVersionPart(array[1], 999, out var parsed2))
		{
			return false;
		}
		int parsed3 = 0;
		if (array.Length == 3 && !TryVersionPart(array[2], 999, out parsed3))
		{
			return false;
		}
		IFormatProvider invariantCulture = CultureInfo.InvariantCulture;
		DefaultInterpolatedStringHandler handler = new DefaultInterpolatedStringHandler(2, 3, invariantCulture);
		handler.AppendFormatted(parsed, "00");
		handler.AppendLiteral(".");
		handler.AppendFormatted(parsed2, "000");
		handler.AppendLiteral(".");
		handler.AppendFormatted(parsed3, "000");
		normalized = string.Create(invariantCulture, ref handler);
		return true;
	}

	private static bool TryVersionPart(string value, int maxValue, out int parsed)
	{
		if (int.TryParse(value, NumberStyles.None, CultureInfo.InvariantCulture, out parsed) && parsed >= 0)
		{
			return parsed <= maxValue;
		}
		return false;
	}

	private static bool IsSameOrInside(string candidate, string parent)
	{
		string text = Path.TrimEndingDirectorySeparator(Path.GetFullPath(candidate));
		string text2 = Path.TrimEndingDirectorySeparator(Path.GetFullPath(parent));
		string value = text2 + Path.DirectorySeparatorChar;
		if (!text.Equals(text2, StringComparison.OrdinalIgnoreCase))
		{
			return text.StartsWith(value, StringComparison.OrdinalIgnoreCase);
		}
		return true;
	}
}
