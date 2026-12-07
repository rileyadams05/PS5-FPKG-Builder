using System;
using System.Diagnostics;
using System.IO;
using System.Reflection;
using System.Text;

namespace LibProsperoPkg.Remake.Gui.Services;

internal sealed class ExtractionLogger : IDisposable
{
	private readonly StreamWriter writer;

	private readonly Stopwatch sw = Stopwatch.StartNew();

	private readonly string logPath;

	public ExtractionLogger(string outputFolder, string packagePath)
	{
		string text = Path.Combine(outputFolder, "extraction_logs");
		Directory.CreateDirectory(text);
		string text2 = DateTime.Now.ToString("yyyyMMdd_HHmmss");
		string fileNameWithoutExtension = Path.GetFileNameWithoutExtension(packagePath);
		logPath = Path.Combine(text, fileNameWithoutExtension + "_" + text2 + ".log");
		writer = new StreamWriter(logPath, append: false, Encoding.UTF8)
		{
			AutoFlush = true
		};
		WriteLine("=== PS5 FPKG Builder - Extraction Log ===");
		WriteLine($"Started: {DateTime.Now:yyyy-MM-dd HH:mm:ss}");
		WriteLine("Package: " + packagePath);
		WriteLine("Output: " + outputFolder);
		WriteLine("App Version: " + GetAppVersion());
		WriteLine($"OS: {Environment.OSVersion}");
		WriteLine($"64-bit: {Environment.Is64BitProcess}");
		WriteLine(new string('-', 60));
	}

	public void WriteLine(string message)
	{
		TimeSpan elapsed = sw.Elapsed;
		writer.WriteLine($"[{elapsed:hh\\:mm\\:ss\\.fff}] {message}");
	}

	public void WriteException(string context, Exception ex)
	{
		WriteLine("!!! EXCEPTION in " + context);
		WriteLine("Type: " + ex.GetType().FullName);
		WriteLine("Message: " + ex.Message);
		if (ex.InnerException != null)
		{
			WriteLine("Inner: " + ex.InnerException.GetType().FullName + ": " + ex.InnerException.Message);
		}
		WriteLine("Stack Trace:");
		string[] array = ex.ToString().Split('\n');
		foreach (string text in array)
		{
			WriteLine("  " + text.Trim());
		}
	}

	public void WritePkgHeaderInfo(string label, object value)
	{
		WriteLine($"  {label}: {value}");
	}

	public void Dispose()
	{
		WriteLine(new string('-', 60));
		WriteLine($"Finished: {DateTime.Now:yyyy-MM-dd HH:mm:ss}");
		WriteLine($"Total: {sw.Elapsed.TotalSeconds:F1}s");
		writer.Dispose();
		Console.WriteLine("Log saved to: " + logPath);
	}

	private static string GetAppVersion()
	{
		try
		{
			return Assembly.GetExecutingAssembly().GetName().Version?.ToString() ?? "unknown";
		}
		catch
		{
			return "unknown";
		}
	}
}
