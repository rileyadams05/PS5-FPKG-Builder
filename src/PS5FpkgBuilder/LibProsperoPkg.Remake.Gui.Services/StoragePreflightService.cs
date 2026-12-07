using System;
using System.Collections.Generic;
using System.IO;
using System.Threading;
using System.Threading.Tasks;
using LibProsperoPkg.Remake.Gui.Models;

namespace LibProsperoPkg.Remake.Gui.Services;

internal sealed class StoragePreflightService
{
	private sealed record StorageRequirement(string Path, string Label, long RequiredBytes);

	private sealed class VolumeRequirement(string root)
	{
		public string Root { get; } = root;

		public long RequiredBytes { get; set; }

		public List<string> Details { get; } = new List<string>();
	}

	private const long GiB = 1073741824L;

	private const long MinimumBuffer = 2147483648L;

	public Task<StoragePreflightResult> CheckFolderBuildAsync(BuildRequest request, StoragePreflightText text, IProgress<string> progress, CancellationToken cancellationToken)
	{
		return Task.Run(delegate
		{
			progress.Report(text.CheckingBuildSpace);
			long bytes = CalculateDirectorySize(request.SourceFolder, cancellationToken);
			progress.Report(string.Format(text.SourceSize, FormatBytes(bytes)));
			return Validate(new List<StorageRequirement>
			{
				new StorageRequirement(request.OutputFolder, text.OutputFolderLabel, Estimate(bytes, 1.2, 1073741824L)),
				new StorageRequirement(request.TemporaryDirectory, text.TemporaryFolderLabel, Estimate(bytes, 1.35, 2147483648L))
			}, text);
		}, cancellationToken);
	}

	public Task<StoragePreflightResult> CheckImageBuildAsync(string inputPath, string outputFolder, string workFolder, StoragePreflightText text, IProgress<string> progress, CancellationToken cancellationToken)
	{
		return Task.Run(delegate
		{
			outputFolder = (string.IsNullOrWhiteSpace(outputFolder) ? Path.Combine(Path.GetDirectoryName(inputPath) ?? Environment.GetFolderPath(Environment.SpecialFolder.DesktopDirectory), Path.GetFileNameWithoutExtension(inputPath) + "-pkg") : outputFolder);
			workFolder = (string.IsNullOrWhiteSpace(workFolder) ? Path.GetTempPath() : workFolder);
			progress.Report(text.CheckingExtractionSpace);
			long length = new FileInfo(inputPath).Length;
			progress.Report(string.Format(text.ImageSize, FormatBytes(length)));
			double multiplier = Path.GetExtension(inputPath).ToLowerInvariant() switch
			{
				".ffpfsc" => 3.3, 
				".ffpkg" => 2.6, 
				".ffpfs" => 2.7, 
				_ => 2.35, 
			};
			return Validate(new List<StorageRequirement>
			{
				new StorageRequirement(outputFolder, text.OutputFolderLabel, Estimate(length, 1.25, 1073741824L)),
				new StorageRequirement(workFolder, text.TemporaryFolderLabel, Estimate(length, multiplier, 2147483648L))
			}, text);
		}, cancellationToken);
	}

	private static StoragePreflightResult Validate(IEnumerable<StorageRequirement> requirements, StoragePreflightText text)
	{
		Dictionary<string, VolumeRequirement> dictionary = new Dictionary<string, VolumeRequirement>(StringComparer.OrdinalIgnoreCase);
		foreach (StorageRequirement requirement in requirements)
		{
			string fullPath = Path.GetFullPath(requirement.Path);
			string pathRoot = Path.GetPathRoot(fullPath);
			if (string.IsNullOrWhiteSpace(pathRoot))
			{
				return StoragePreflightResult.Fail(string.Format(text.CannotIdentifyDrive, fullPath));
			}
			if (!dictionary.TryGetValue(pathRoot, out var value))
			{
				value = (dictionary[pathRoot] = new VolumeRequirement(pathRoot));
			}
			value.RequiredBytes += requirement.RequiredBytes;
			value.Details.Add(string.Format(text.RequirementDetail, requirement.Label, FormatBytes(requirement.RequiredBytes), fullPath));
		}
		List<string> list = new List<string>();
		foreach (VolumeRequirement value2 in dictionary.Values)
		{
			DriveInfo driveInfo;
			try
			{
				driveInfo = new DriveInfo(value2.Root);
			}
			catch (Exception ex)
			{
				return StoragePreflightResult.Fail(string.Format(text.CannotReadFreeSpace, value2.Root, ex.Message));
			}
			if (!driveInfo.IsReady)
			{
				return StoragePreflightResult.Fail(string.Format(text.DriveNotReady, value2.Root));
			}
			long availableFreeSpace = driveInfo.AvailableFreeSpace;
			if (availableFreeSpace < value2.RequiredBytes)
			{
				list.Add(string.Format(text.VolumeInsufficient, value2.Root, FormatBytes(availableFreeSpace), FormatBytes(value2.RequiredBytes)) + Environment.NewLine + string.Join(Environment.NewLine, value2.Details));
			}
		}
		if (list.Count == 0)
		{
			return StoragePreflightResult.Ok();
		}
		return StoragePreflightResult.Fail(text.InsufficientSpaceIntro + Environment.NewLine + Environment.NewLine + string.Join(Environment.NewLine + Environment.NewLine, list) + Environment.NewLine + Environment.NewLine + text.InsufficientSpaceHint);
	}

	private static long CalculateDirectorySize(string sourceFolder, CancellationToken cancellationToken)
	{
		EnumerationOptions enumerationOptions = new EnumerationOptions
		{
			IgnoreInaccessible = true,
			RecurseSubdirectories = true,
			ReturnSpecialDirectories = false
		};
		long num = 0L;
		foreach (string item in Directory.EnumerateFiles(sourceFolder, "*", enumerationOptions))
		{
			cancellationToken.ThrowIfCancellationRequested();
			try
			{
				num += new FileInfo(item).Length;
			}
			catch (IOException)
			{
			}
			catch (UnauthorizedAccessException)
			{
			}
		}
		return num;
	}

	private static long Estimate(long bytes, double multiplier, long buffer)
	{
		double num = (double)bytes * multiplier + (double)buffer;
		if (num >= 9.223372036854776E+18)
		{
			return long.MaxValue;
		}
		return (long)Math.Ceiling(num);
	}

	public static string FormatBytes(long bytes)
	{
		string[] array = new string[5] { "B", "KB", "MB", "GB", "TB" };
		double num = Math.Max(0L, bytes);
		int num2 = 0;
		while (num >= 1024.0 && num2 < array.Length - 1)
		{
			num /= 1024.0;
			num2++;
		}
		if (num2 == 0)
		{
			return $"{num:0} {array[num2]}";
		}
		return $"{num:0.##} {array[num2]}";
	}
}
