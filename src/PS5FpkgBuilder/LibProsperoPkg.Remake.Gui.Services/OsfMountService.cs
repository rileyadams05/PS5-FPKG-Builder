using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Security.Principal;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.Win32;

namespace LibProsperoPkg.Remake.Gui.Services;

internal sealed class OsfMountService
{
	private sealed record ProcessResult(int ExitCode, string Output, string Error);

	public const string DownloadUrl = "https://www.osforensics.com/tools/mount-disk-images.html";

	private static readonly TimeSpan ProcessTimeout = TimeSpan.FromSeconds(45L);

	public static OsfMountStatus GetStatus()
	{
		string text = FindExecutablePath();
		if (text == null)
		{
			return new OsfMountStatus(IsInstalled: false, IsAdministrator: false, IsDriverPackageStaged: false, IsDriverInstalled: false, IsDriverAvailable: false, HasAvailableDriveLetter: false, null, null);
		}
		char? availableDriveLetter = FindAvailableDriveLetter();
		(bool, bool) driverStatus = GetDriverStatus();
		bool isDriverPackageStaged = driverStatus.Item1 || IsDriverPackageStaged();
		return new OsfMountStatus(IsInstalled: true, IsAdministrator(), isDriverPackageStaged, driverStatus.Item1, driverStatus.Item2, availableDriveLetter.HasValue, text, availableDriveLetter);
	}

	public async Task<OsfMountedImage?> TryMountExfatAsync(string imagePath, IProgress<string> progress, CancellationToken cancellationToken)
	{
		string executablePath = FindExecutablePath();
		if (executablePath == null)
		{
			progress.Report("OSFMount não encontrado; usando montagem interna. Download opcional: https://www.osforensics.com/tools/mount-disk-images.html");
			return null;
		}
		if (!IsAdministrator())
		{
			progress.Report("OSFMount encontrado, mas a montagem automática exige executar o app como administrador; usando montagem interna.");
			return null;
		}
		(bool, bool) driverStatus = GetDriverStatus();
		if (!driverStatus.Item1)
		{
			string value = (IsDriverPackageStaged() ? "OSFMount encontrou o pacote osfdisk no Driver Store, mas o adaptador ROOT\\osfdisk não foi criado; usando montagem interna. Crie o adaptador pelo hdwwiz ou devcon." : "OSFMount encontrado, mas o driver osfdisk não foi instalado no Windows; usando montagem interna. Reinstale o OSFMount como administrador e reinicie o Windows.");
			progress.Report(value);
			return null;
		}
		if (!driverStatus.Item2)
		{
			progress.Report("OSFMount encontrado, mas o driver osfdisk está desativado ou não foi instalado; usando montagem interna. Reinstale o OSFMount e reinicie o Windows.");
			return null;
		}
		char? c = FindAvailableDriveLetter();
		if (!c.HasValue)
		{
			progress.Report("OSFMount encontrado, mas não há letra de unidade livre; usando montagem interna.");
			return null;
		}
		char? c2 = c;
		string mountPoint = c2 + ":";
		try
		{
			progress.Report($"OSFMount detectado; montando {Path.GetFileName(imagePath)} em {mountPoint}\\...");
			ProcessResult processResult = await RunAsync(executablePath, new global::_003C_003Ez__ReadOnlyArray<string>(new string[9]
			{
				"-a",
				"-t",
				"file",
				"-f",
				Path.GetFullPath(imagePath),
				"-m",
				mountPoint,
				"-o",
				"ro,logical"
			}), cancellationToken);
			if (processResult.ExitCode != 0)
			{
				progress.Report($"OSFMount não conseguiu montar a imagem (código {processResult.ExitCode}); usando montagem interna. {FormatProcessOutput(processResult)}");
				return null;
			}
			string root = mountPoint + Path.DirectorySeparatorChar;
			await WaitForMountedDriveAsync(root, cancellationToken);
			progress.Report("OSFMount ativo: " + root);
			return new OsfMountedImage(executablePath, mountPoint, root, progress);
		}
		catch (OperationCanceledException)
		{
			await TryDismountAsync(executablePath, mountPoint, progress);
			throw;
		}
		catch (Exception ex2)
		{
			await TryDismountAsync(executablePath, mountPoint, progress);
			progress.Report("OSFMount indisponível; usando montagem interna. Motivo: " + ex2.Message);
			return null;
		}
	}

	private static string? FindExecutablePath()
	{
		List<string> list = new List<string>();
		string folderPath = Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles);
		if (!string.IsNullOrWhiteSpace(folderPath))
		{
			list.Add(Path.Combine(folderPath, "OSFMount", "OSFMount.com"));
			list.Add(Path.Combine(folderPath, "OSFMount", "OSFMount.exe"));
		}
		string folderPath2 = Environment.GetFolderPath(Environment.SpecialFolder.ProgramFilesX86);
		if (!string.IsNullOrWhiteSpace(folderPath2))
		{
			list.Add(Path.Combine(folderPath2, "OSFMount", "OSFMount.com"));
			list.Add(Path.Combine(folderPath2, "OSFMount", "OSFMount.exe"));
		}
		string environmentVariable = Environment.GetEnvironmentVariable("PATH");
		if (!string.IsNullOrWhiteSpace(environmentVariable))
		{
			string[] array = environmentVariable.Split(Path.PathSeparator, StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
			foreach (string path in array)
			{
				list.Add(Path.Combine(path, "OSFMount.com"));
				list.Add(Path.Combine(path, "OSFMount.exe"));
				list.Add(Path.Combine(path, "osfmount.com"));
				list.Add(Path.Combine(path, "osfmount.exe"));
			}
		}
		return list.FirstOrDefault(File.Exists);
	}

	private static char? FindAvailableDriveLetter()
	{
		HashSet<char> hashSet = (from drive in DriveInfo.GetDrives()
			select char.ToUpperInvariant(drive.Name[0])).ToHashSet();
		for (char c = 'Z'; c >= 'D'; c = (char)(c - 1))
		{
			if (!hashSet.Contains(c) && !Directory.Exists(c + ":\\"))
			{
				return c;
			}
		}
		return null;
	}

	private static bool IsAdministrator()
	{
		try
		{
			using WindowsIdentity ntIdentity = WindowsIdentity.GetCurrent();
			return new WindowsPrincipal(ntIdentity).IsInRole(WindowsBuiltInRole.Administrator);
		}
		catch
		{
			return false;
		}
	}

	private static (bool IsInstalled, bool IsAvailable) GetDriverStatus()
	{
		try
		{
			using RegistryKey registryKey = Registry.LocalMachine.OpenSubKey("SYSTEM\\CurrentControlSet\\Services\\osfdisk");
			if (registryKey == null)
			{
				return (IsInstalled: false, IsAvailable: false);
			}
			return (IsInstalled: true, IsAvailable: !(registryKey.GetValue("Start") is int num) || num != 4);
		}
		catch
		{
			return (IsInstalled: false, IsAvailable: false);
		}
	}

	private static bool IsDriverPackageStaged()
	{
		try
		{
			string folderPath = Environment.GetFolderPath(Environment.SpecialFolder.Windows);
			if (string.IsNullOrWhiteSpace(folderPath))
			{
				return false;
			}
			string path = Path.Combine(folderPath, "INF");
			if (!Directory.Exists(path))
			{
				return false;
			}
			foreach (string item in Directory.EnumerateFiles(path, "oem*.inf"))
			{
				try
				{
					string text = File.ReadAllText(item);
					if (text.Contains("root\\osfdisk", StringComparison.OrdinalIgnoreCase) || text.Contains("OSFDisk Virtual Adapter", StringComparison.OrdinalIgnoreCase))
					{
						return true;
					}
				}
				catch
				{
				}
			}
		}
		catch
		{
		}
		return false;
	}

	private static async Task WaitForMountedDriveAsync(string root, CancellationToken cancellationToken)
	{
		Stopwatch timer = Stopwatch.StartNew();
		while (timer.Elapsed < TimeSpan.FromSeconds(15L))
		{
			cancellationToken.ThrowIfCancellationRequested();
			if (Directory.Exists(root))
			{
				try
				{
					Directory.EnumerateFileSystemEntries(root).Take(1).ToList();
					return;
				}
				catch (IOException)
				{
				}
				catch (UnauthorizedAccessException)
				{
					return;
				}
			}
			await Task.Delay(250, cancellationToken);
		}
		throw new IOException("a unidade montada não ficou pronta a tempo.");
	}

	private static async Task<ProcessResult> RunAsync(string executablePath, IReadOnlyList<string> arguments, CancellationToken cancellationToken)
	{
		using Process process = new Process();
		process.StartInfo = new ProcessStartInfo(executablePath)
		{
			UseShellExecute = false,
			CreateNoWindow = true,
			RedirectStandardOutput = true,
			RedirectStandardError = true
		};
		foreach (string argument in arguments)
		{
			process.StartInfo.ArgumentList.Add(argument);
		}
		process.Start();
		Task<string> outputTask = process.StandardOutput.ReadToEndAsync(cancellationToken);
		Task<string> errorTask = process.StandardError.ReadToEndAsync(cancellationToken);
		Task waitTask = process.WaitForExitAsync(cancellationToken);
		if (await Task.WhenAny(waitTask, Task.Delay(ProcessTimeout, cancellationToken)) != waitTask)
		{
			TryKill(process);
			cancellationToken.ThrowIfCancellationRequested();
			throw new TimeoutException("OSFMount demorou demais para responder.");
		}
		await waitTask;
		int exitCode = process.ExitCode;
		return new ProcessResult(exitCode, await outputTask, await errorTask);
	}

	internal static async Task TryDismountAsync(string executablePath, string mountPoint, IProgress<string> progress)
	{
		_ = 1;
		try
		{
			if ((await RunAsync(executablePath, new global::_003C_003Ez__ReadOnlyArray<string>(new string[3] { "-d", "-m", mountPoint }), CancellationToken.None)).ExitCode == 0)
			{
				progress.Report("OSFMount desmontado: " + mountPoint);
				return;
			}
			ProcessResult processResult = await RunAsync(executablePath, new global::_003C_003Ez__ReadOnlyArray<string>(new string[3] { "-D", "-m", mountPoint }), CancellationToken.None);
			if (processResult.ExitCode == 0)
			{
				progress.Report("OSFMount desmontado: " + mountPoint);
			}
			else
			{
				progress.Report("Aviso: OSFMount não desmontou " + mountPoint + ". " + FormatProcessOutput(processResult));
			}
		}
		catch (Exception ex)
		{
			progress.Report("Aviso: não foi possível desmontar " + mountPoint + ": " + ex.Message);
		}
	}

	private static void TryKill(Process process)
	{
		try
		{
			if (!process.HasExited)
			{
				process.Kill(entireProcessTree: true);
			}
		}
		catch
		{
		}
	}

	private static string FormatProcessOutput(ProcessResult result)
	{
		string text = (result.Error + " " + result.Output).Replace(Environment.NewLine, " ").Trim();
		if (!string.IsNullOrWhiteSpace(text))
		{
			return text;
		}
		return "";
	}
}
