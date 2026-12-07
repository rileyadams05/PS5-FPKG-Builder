using System;
using System.IO;
using System.Linq;
using System.Reflection;

namespace LibProsperoPkg.Remake.Gui.Services;

internal static class EmbeddedResourceExtractor
{
	private static readonly Assembly Assembly = typeof(EmbeddedResourceExtractor).Assembly;

	private static string CacheRoot
	{
		get
		{
			string path = Assembly.GetName().Version?.ToString() ?? "dev";
			return Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "PS5 FPKG Builder", "embedded", path);
		}
	}

	public static string ExtractLibScePubTools()
	{
		string text = Path.Combine(CacheRoot, "libScePubTools.dll");
		ExtractResourceEndingWith(".libScePubTools.dll", text);
		return text;
	}

	public static string ExtractUfs2ToolDirectory()
	{
		string text = Path.Combine(CacheRoot, "UFS2Tool");
		Directory.CreateDirectory(text);
		string[] array = new string[4] { "UFS2Tool.dll", "UFS2Tool.exe", "DokanNet.dll", "UFS2Tool.runtimeconfig.json" };
		foreach (string text2 in array)
		{
			ExtractResourceEndingWith(".UFS2Tool." + text2, Path.Combine(text, text2));
		}
		return text;
	}

	private static void ExtractResourceEndingWith(string suffix, string outputPath)
	{
		string text = Assembly.GetManifestResourceNames().FirstOrDefault((string name) => name.EndsWith(suffix, StringComparison.OrdinalIgnoreCase));
		if (text == null)
		{
			throw new FileNotFoundException("Recurso embutido não encontrado: " + suffix);
		}
		Directory.CreateDirectory(Path.GetDirectoryName(outputPath));
		using Stream stream = Assembly.GetManifestResourceStream(text) ?? throw new FileNotFoundException("Não foi possível abrir recurso embutido: " + text);
		if (File.Exists(outputPath) && new FileInfo(outputPath).Length == stream.Length)
		{
			return;
		}
		using FileStream destination = File.Create(outputPath);
		stream.CopyTo(destination);
	}
}
