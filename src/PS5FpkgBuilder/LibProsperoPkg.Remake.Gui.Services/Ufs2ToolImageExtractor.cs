using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Text;
using System.Threading;
using System.Threading.Tasks;

namespace LibProsperoPkg.Remake.Gui.Services;

internal sealed class Ufs2ToolImageExtractor
{
	private sealed record ToolRunResult(int ExitCode, string Output);

	private static string? extractedToolDirectory;

	public bool IsAvailable => File.Exists(ToolPath);

	private static string ToolDirectory
	{
		get
		{
			string text = Path.Combine(AppContext.BaseDirectory, "Tools", "UFS2Tool");
			if (File.Exists(Path.Combine(text, "UFS2Tool.dll")))
			{
				return text;
			}
			return extractedToolDirectory ?? (extractedToolDirectory = EmbeddedResourceExtractor.ExtractUfs2ToolDirectory());
		}
	}

	private static string ToolPath => Path.Combine(ToolDirectory, "UFS2Tool.dll");

	private static string ToolExePath => Path.Combine(ToolDirectory, "UFS2Tool.exe");

	public async Task<ExtractionResult> ExtractAsync(string imagePath, string outputFolder, IProgress<string> progress, CancellationToken cancellationToken)
	{
		if (!IsAvailable)
		{
			throw new FileNotFoundException("UFS2Tool embutido não foi encontrado.", ToolPath);
		}
		Directory.CreateDirectory(outputFolder);
		progress.Report("Extraindo FFPKG/UFS com UFS2Tool embutido...");
		ToolRunResult toolRunResult = await RunToolAsync(imagePath, outputFolder, includeRootArgument: true, progress, cancellationToken);
		if (toolRunResult.ExitCode != 0)
		{
			progress.Report("Primeira tentativa UFS2 falhou; tentando modo alternativo...");
			toolRunResult = await RunToolAsync(imagePath, outputFolder, includeRootArgument: false, progress, cancellationToken);
		}
		if (toolRunResult.ExitCode != 0)
		{
			throw new InvalidOperationException("Não foi possível extrair este FFPKG com o UFS2Tool embutido sem montagem. Saída: " + toolRunResult.Output.Trim());
		}
		List<string> list = Directory.EnumerateFiles(outputFolder, "*", SearchOption.AllDirectories).ToList();
		return new ExtractionResult(list.Count, list.Sum((string path) => new FileInfo(path).Length));
	}

	private static async Task<ToolRunResult> RunToolAsync(string imagePath, string outputFolder, bool includeRootArgument, IProgress<string> progress, CancellationToken cancellationToken)
	{
		string text = (includeRootArgument ? $"extract \"{imagePath}\" \"{outputFolder}\" \"/\"" : $"extract \"{imagePath}\" \"{outputFolder}\"");
		string fileName = "dotnet";
		string arguments = "\"" + ToolPath + "\" " + text;
		using Process process = new Process
		{
			StartInfo = new ProcessStartInfo(fileName, arguments)
			{
				UseShellExecute = false,
				CreateNoWindow = true,
				RedirectStandardOutput = true,
				RedirectStandardError = true,
				WorkingDirectory = ToolDirectory
			},
			EnableRaisingEvents = true
		};
		StringBuilder output = new StringBuilder();
		process.OutputDataReceived += delegate(object _, DataReceivedEventArgs args)
		{
			if (!string.IsNullOrWhiteSpace(args.Data))
			{
				output.AppendLine(args.Data);
				progress.Report(args.Data);
			}
		};
		process.ErrorDataReceived += delegate(object _, DataReceivedEventArgs args)
		{
			if (!string.IsNullOrWhiteSpace(args.Data))
			{
				output.AppendLine(args.Data);
				progress.Report(args.Data);
			}
		};
		try
		{
			process.Start();
		}
		catch (Exception) when (File.Exists(ToolExePath))
		{
			process.StartInfo.FileName = ToolExePath;
			process.StartInfo.Arguments = text;
			process.Start();
		}
		process.BeginOutputReadLine();
		process.BeginErrorReadLine();
		try
		{
			await process.WaitForExitAsync(cancellationToken);
		}
		catch (OperationCanceledException)
		{
			if (!process.HasExited)
			{
				process.Kill(entireProcessTree: true);
			}
			throw;
		}
		return new ToolRunResult(process.ExitCode, output.ToString());
	}
}
