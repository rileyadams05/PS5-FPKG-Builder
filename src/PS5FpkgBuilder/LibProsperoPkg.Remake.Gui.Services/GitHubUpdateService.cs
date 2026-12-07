using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Net.Http;
using System.Net.Http.Headers;
using System.Reflection;
using System.Text;
using System.Text.Json;
using System.Text.Json.Serialization;
using System.Text.RegularExpressions;
using System.Threading;
using System.Threading.Tasks;

namespace LibProsperoPkg.Remake.Gui.Services;

internal sealed class GitHubUpdateService
{
	private sealed class UpdateConfig
	{
		[JsonPropertyName("repository")]
		public string? Repository { get; set; }

		[JsonPropertyName("enabled")]
		public bool Enabled { get; set; }
	}

	private sealed class GitHubRelease
	{
		[JsonPropertyName("tag_name")]
		public string TagName { get; set; } = "";

		[JsonPropertyName("html_url")]
		public string HtmlUrl { get; set; } = "";

		[JsonPropertyName("draft")]
		public bool Draft { get; set; }

		[JsonPropertyName("prerelease")]
		public bool Prerelease { get; set; }

		[JsonPropertyName("assets")]
		public List<GitHubAsset>? Assets { get; set; }
	}

	private sealed class GitHubAsset
	{
		[JsonPropertyName("name")]
		public string Name { get; set; } = "";

		[JsonPropertyName("browser_download_url")]
		public string BrowserDownloadUrl { get; set; } = "";
	}

	// Target GitHub repository for release update checks.
	private const string DefaultRepository = "rileyadams05/PS5-FPKG-Builder";

	private static readonly JsonSerializerOptions JsonOptions = new JsonSerializerOptions
	{
		PropertyNameCaseInsensitive = true
	};

	public static string? ResolveConfiguredRepository()
	{
		try
		{
			string configPath = Path.Combine(AppContext.BaseDirectory, "update-config.json");
			if (File.Exists(configPath))
			{
				UpdateConfig? config = JsonSerializer.Deserialize<UpdateConfig>(File.ReadAllText(configPath), JsonOptions);
				if (config != null)
				{
					if (!config.Enabled)
					{
						return null;
					}
					string? fromFile = SanitizeRepository(config.Repository);
					if (!string.IsNullOrWhiteSpace(fromFile))
					{
						return fromFile;
					}
				}
			}
		}
		catch
		{
			// Ignore malformed config and fall back to compiled default.
		}

		return SanitizeRepository(DefaultRepository);
	}

	private static string? SanitizeRepository(string? raw)
	{
		if (string.IsNullOrWhiteSpace(raw))
		{
			return null;
		}
		string trimmed = raw.Trim().Trim('/');
		if (trimmed.StartsWith("https://github.com/", StringComparison.OrdinalIgnoreCase))
		{
			trimmed = trimmed.Substring("https://github.com/".Length).Trim('/');
		}
		string[] parts = trimmed.Split('/', StringSplitOptions.RemoveEmptyEntries);
		if (parts.Length != 2)
		{
			return null;
		}
		// Never point the auto-updater back at the closed-source upstream binary repo.
		if (string.Equals(parts[0], "Phoenixx1202", StringComparison.OrdinalIgnoreCase))
		{
			return null;
		}
		return parts[0] + "/" + parts[1];
	}

	public async Task<UpdateInfo?> CheckAsync(CancellationToken cancellationToken = default)
	{
		string? repository = ResolveConfiguredRepository();
		if (string.IsNullOrWhiteSpace(repository))
		{
			return null;
		}

		try
		{
			using HttpClient client = CreateHttpClient();
			Version current = GetCurrentVersion();
			string latestUrl = $"https://api.github.com/repos/{repository}/releases/latest";
			string releasesUrl = $"https://api.github.com/repos/{repository}/releases?per_page=20";

			GitHubRelease? release = await GetLatestReleaseAsync(client, latestUrl, cancellationToken);
			if (release == null || !TryParseVersion(release.TagName, out Version version) || version <= current)
			{
				release = await GetHighestPublishedReleaseAsync(client, releasesUrl, cancellationToken);
				if (release == null || !TryParseVersion(release.TagName, out version))
				{
					return null;
				}
			}

			if (version <= current)
			{
				return null;
			}

			GitHubAsset? msiAsset = release.Assets?.FirstOrDefault(a =>
				a.Name.EndsWith(".msi", StringComparison.OrdinalIgnoreCase) ||
				a.BrowserDownloadUrl.EndsWith(".msi", StringComparison.OrdinalIgnoreCase));

			if (msiAsset != null && !string.IsNullOrWhiteSpace(msiAsset.BrowserDownloadUrl))
			{
				string fileName = string.IsNullOrWhiteSpace(msiAsset.Name) ? $"PS5-FPKG-Builder-{version.ToString(3)}.msi" : msiAsset.Name;
				return new UpdateInfo(current.ToString(3), version.ToString(3), msiAsset.BrowserDownloadUrl, fileName, UpdateAssetKind.Msi, release.HtmlUrl);
			}

			GitHubAsset? zipAsset = release.Assets?.FirstOrDefault(a =>
				a.Name.EndsWith(".zip", StringComparison.OrdinalIgnoreCase) ||
				a.BrowserDownloadUrl.EndsWith(".zip", StringComparison.OrdinalIgnoreCase));

			if (zipAsset != null && !string.IsNullOrWhiteSpace(zipAsset.BrowserDownloadUrl))
			{
				string fileName = string.IsNullOrWhiteSpace(zipAsset.Name) ? $"PS5-FPKG-Builder-{version.ToString(3)}.zip" : zipAsset.Name;
				return new UpdateInfo(current.ToString(3), version.ToString(3), zipAsset.BrowserDownloadUrl, fileName, UpdateAssetKind.Zip, release.HtmlUrl);
			}

			if (string.IsNullOrWhiteSpace(release.HtmlUrl))
			{
				return null;
			}

			return new UpdateInfo(current.ToString(3), version.ToString(3), release.HtmlUrl, "", UpdateAssetKind.BrowserFallback, release.HtmlUrl);
		}
		catch
		{
			return null;
		}
	}

	public async Task DownloadAndApplyUpdateAsync(UpdateInfo updateInfo, IProgress<UpdateProgress>? progress = null, CancellationToken cancellationToken = default)
	{
		if (updateInfo.AssetKind == UpdateAssetKind.BrowserFallback)
		{
			Process.Start(new ProcessStartInfo(updateInfo.DownloadUrl)
			{
				UseShellExecute = true
			});
			return;
		}

		string tempRoot = Path.Combine(Path.GetTempPath(), "PS5-FPKG-Builder-Update", updateInfo.NewVersion + "-" + Guid.NewGuid().ToString("N")[..8]);
		Directory.CreateDirectory(tempRoot);
		string downloadedFile = Path.Combine(tempRoot, updateInfo.AssetFileName);

		progress?.Report(new UpdateProgress("downloading", 0));

		using (HttpClient client = CreateHttpClient())
		{
			using HttpResponseMessage response = await client.GetAsync(updateInfo.DownloadUrl, HttpCompletionOption.ResponseHeadersRead, cancellationToken);
			response.EnsureSuccessStatusCode();

			long? totalBytes = response.Content.Headers.ContentLength;
			await using Stream sourceStream = await response.Content.ReadAsStreamAsync(cancellationToken);
			await using FileStream destinationStream = File.Create(downloadedFile);

			byte[] buffer = new byte[81920];
			long copied = 0;
			int bytesRead;
			while ((bytesRead = await sourceStream.ReadAsync(buffer.AsMemory(0, buffer.Length), cancellationToken)) > 0)
			{
				await destinationStream.WriteAsync(buffer.AsMemory(0, bytesRead), cancellationToken);
				copied += bytesRead;
				if (totalBytes.HasValue && totalBytes.Value > 0)
				{
					double pct = Math.Clamp((double)copied * 100.0 / totalBytes.Value, 0.0, 100.0);
					progress?.Report(new UpdateProgress("downloading", pct));
				}
				else
				{
					progress?.Report(new UpdateProgress("downloading", null));
				}
			}
		}

		if (updateInfo.AssetKind == UpdateAssetKind.Msi)
		{
			progress?.Report(new UpdateProgress("installing", null));
			// Pass AUTOUPDATE=1 so the MSI preserves the user's saved language preference in AppData.
			Process.Start(new ProcessStartInfo
			{
				FileName = "msiexec.exe",
				Arguments = $"/i \"{downloadedFile}\" AUTOUPDATE=1",
				UseShellExecute = true
			});
			return;
		}

		// ZIP update: extract to temp folder and launch a clean swap-and-restart helper script.
		progress?.Report(new UpdateProgress("extracting", null));
		string extractDir = Path.Combine(tempRoot, "extracted");
		ZipFile.ExtractToDirectory(downloadedFile, extractDir, overwriteFiles: true);

		string payloadDir = ResolveZipPayloadDirectory(extractDir);
		string installDir = AppContext.BaseDirectory.TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar);
		string exePath = Environment.ProcessPath ?? Path.Combine(installDir, "PS5 FPKG Builder.exe");
		int currentPid = Environment.ProcessId;

		string scriptPath = Path.Combine(tempRoot, "apply-update.ps1");
		string scriptContent = BuildSwapScript(currentPid, payloadDir, installDir, exePath, tempRoot);
		await File.WriteAllTextAsync(scriptPath, scriptContent, Encoding.UTF8, cancellationToken);

		progress?.Report(new UpdateProgress("restarting", 100));
		Process.Start(new ProcessStartInfo
		{
			FileName = "powershell.exe",
			Arguments = $"-NoProfile -ExecutionPolicy Bypass -WindowStyle Hidden -File \"{scriptPath}\"",
			UseShellExecute = false,
			CreateNoWindow = true
		});
	}

	private static string ResolveZipPayloadDirectory(string extractDir)
	{
		if (File.Exists(Path.Combine(extractDir, "PS5 FPKG Builder.exe")))
		{
			return extractDir;
		}

		string[] subDirs = Directory.GetDirectories(extractDir);
		if (subDirs.Length == 1 && File.Exists(Path.Combine(subDirs[0], "PS5 FPKG Builder.exe")))
		{
			return subDirs[0];
		}

		string? foundExe = Directory.EnumerateFiles(extractDir, "PS5 FPKG Builder.exe", SearchOption.AllDirectories).FirstOrDefault();
		if (!string.IsNullOrEmpty(foundExe))
		{
			return Path.GetDirectoryName(foundExe) ?? extractDir;
		}

		return extractDir;
	}

	private static string BuildSwapScript(int pid, string payloadDir, string installDir, string exePath, string tempRoot)
	{
		string Escape(string s) => s.Replace("'", "''");
		return $@"
$ErrorActionPreference = 'Stop'
$targetPid = {pid}
for ($i = 0; $i -lt 60; $i++) {{
    if (-not (Get-Process -Id $targetPid -ErrorAction SilentlyContinue)) {{ break }}
    Start-Sleep -Milliseconds 500
}}
$source = '{Escape(payloadDir)}'
$dest = '{Escape(installDir)}'
$existingConfig = Join-Path $dest 'update-config.json'
$savedConfig = $null
if (Test-Path $existingConfig) {{
    $savedConfig = Get-Content -Path $existingConfig -Raw -ErrorAction SilentlyContinue
}}
Copy-Item -Path (Join-Path $source '*') -Destination $dest -Recurse -Force
if ($null -ne $savedConfig) {{
    Set-Content -Path $existingConfig -Value $savedConfig -Encoding UTF8 -ErrorAction SilentlyContinue
}}
Start-Process -FilePath '{Escape(exePath)}'
Start-Sleep -Seconds 2
Remove-Item -Path '{Escape(tempRoot)}' -Recurse -Force -ErrorAction SilentlyContinue
";
	}

	private static HttpClient CreateHttpClient()
	{
		HttpClient client = new HttpClient
		{
			Timeout = TimeSpan.FromMinutes(10)
		};
		client.DefaultRequestHeaders.UserAgent.Add(new ProductInfoHeaderValue("PS5-FPKG-Builder", CurrentVersionText()));
		client.DefaultRequestHeaders.Accept.Add(new MediaTypeWithQualityHeaderValue("application/vnd.github+json"));
		return client;
	}

	private static string CurrentVersionText()
	{
		return GetCurrentVersion().ToString(3);
	}

	private static Version GetCurrentVersion()
	{
		Assembly executingAssembly = Assembly.GetExecutingAssembly();
		if (TryParseVersion(executingAssembly.GetCustomAttribute<AssemblyInformationalVersionAttribute>()?.InformationalVersion, out Version version))
		{
			return version;
		}
		return executingAssembly.GetName().Version ?? new Version(1, 0, 0);
	}

	private static async Task<GitHubRelease?> GetLatestReleaseAsync(HttpClient client, string url, CancellationToken cancellationToken)
	{
		using HttpResponseMessage response = await client.GetAsync(url, cancellationToken);
		if (!response.IsSuccessStatusCode)
		{
			return null;
		}
		await using Stream stream = await response.Content.ReadAsStreamAsync(cancellationToken);
		return await JsonSerializer.DeserializeAsync<GitHubRelease>(stream, JsonOptions, cancellationToken);
	}

	private static async Task<GitHubRelease?> GetHighestPublishedReleaseAsync(HttpClient client, string url, CancellationToken cancellationToken)
	{
		using HttpResponseMessage response = await client.GetAsync(url, cancellationToken);
		if (!response.IsSuccessStatusCode)
		{
			return null;
		}
		await using Stream stream = await response.Content.ReadAsStreamAsync(cancellationToken);
		List<GitHubRelease>? releases = await JsonSerializer.DeserializeAsync<List<GitHubRelease>>(stream, JsonOptions, cancellationToken);
		return releases?
			.Where(r => !r.Draft && !r.Prerelease && TryParseVersion(r.TagName, out _))
			.OrderByDescending(r => ParseVersionOrZero(r.TagName))
			.FirstOrDefault();
	}

	private static bool TryParseVersion(string? value, out Version version)
	{
		version = new Version(0, 0, 0);
		if (string.IsNullOrWhiteSpace(value))
		{
			return false;
		}
		Match match = Regex.Match(value, @"\d+(?:\.\d+){1,3}", RegexOptions.CultureInvariant);
		if (!match.Success)
		{
			return false;
		}
		string[] parts = match.Value.Split('.');
		string normalized = parts.Length == 2
			? string.Format(CultureInfo.InvariantCulture, "{0}.{1}.0", parts[0], parts[1])
			: match.Value;
		if (!Version.TryParse(normalized, out Version? parsed) || parsed == null)
		{
			return false;
		}
		version = parsed;
		return true;
	}

	private static Version ParseVersionOrZero(string value)
	{
		return TryParseVersion(value, out Version version) ? version : new Version(0, 0, 0);
	}
}
