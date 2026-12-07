using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;

namespace LibProsperoPkg.Remake.Gui.Services;

internal static class ExtractionPath
{
	public static string CombineSafe(string root, string relativePath)
	{
		string[] array = relativePath.Replace('\\', '/').Split('/', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
		List<string> list = new List<string>();
		string[] array2 = array;
		foreach (string text in array2)
		{
			if ((!(text == ".") && !(text == "..")) || 1 == 0)
			{
				list.Add(SanitizeFileName(text));
			}
		}
		string path = list.Aggregate(root, Path.Combine);
		string text2 = Path.TrimEndingDirectorySeparator(Path.GetFullPath(root));
		string fullPath = Path.GetFullPath(path);
		if (!fullPath.Equals(text2, StringComparison.OrdinalIgnoreCase) && !fullPath.StartsWith(text2 + Path.DirectorySeparatorChar, StringComparison.OrdinalIgnoreCase))
		{
			throw new InvalidOperationException("Caminho extraído fora da pasta de destino.");
		}
		return fullPath;
	}

	public static string SanitizeFileName(string value)
	{
		char[] invalidFileNameChars = Path.GetInvalidFileNameChars();
		StringBuilder stringBuilder = new StringBuilder(value.Length);
		foreach (char c in value)
		{
			stringBuilder.Append(invalidFileNameChars.Contains(c) ? '_' : c);
		}
		string text = stringBuilder.ToString().Trim();
		if (!string.IsNullOrWhiteSpace(text))
		{
			return text;
		}
		return "_";
	}
}
