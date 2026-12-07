using System;
using System.Collections.Generic;
using System.IO;
using System.Text.Json;
using System.Text.Json.Serialization;
using Microsoft.Win32;

namespace LibProsperoPkg.Remake.Gui.Services;

internal static class AppSettingsService
{
	private sealed class UserSettings
	{
		[JsonPropertyName("language")]
		public string? Language { get; set; }

		[JsonPropertyName("lastInstallerNonce")]
		public string? LastInstallerNonce { get; set; }
	}

	private const string DefaultLanguage = "en";
	private const string RegistrySubKey = @"SOFTWARE\PS5 FPKG Builder";
	private const string RegistryLanguageValue = "DefaultLanguage";
	private const string RegistryNonceValue = "InstallNonce";

	private static readonly HashSet<string> SupportedLanguages = new HashSet<string>(StringComparer.OrdinalIgnoreCase)
	{
		"en",
		"pt",
		"es",
		"ru"
	};

	private static readonly JsonSerializerOptions JsonOptions = new JsonSerializerOptions
	{
		WriteIndented = true,
		PropertyNameCaseInsensitive = true
	};

	public static string SettingsFilePath => Path.Combine(
		Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
		"PS5 FPKG Builder",
		"settings.json");

	public static string LoadInitialLanguage()
	{
		UserSettings? userSettings = TryReadUserSettings();
		(string? installerLang, string? installerNonce) = TryReadInstallerLanguage();

		// If the MSI installer was run interactively and wrote a new InstallNonce,
		// adopt the language selected in the MSI wizard and record the nonce so
		// future in-app changes persist cleanly on subsequent launches.
		if (!string.IsNullOrWhiteSpace(installerLang)
			&& !string.IsNullOrWhiteSpace(installerNonce)
			&& !string.Equals(userSettings?.LastInstallerNonce, installerNonce, StringComparison.Ordinal))
		{
			string normalizedInstallerLang = NormalizeLanguage(installerLang);
			TryWriteUserSettings(new UserSettings
			{
				Language = normalizedInstallerLang,
				LastInstallerNonce = installerNonce
			});
			return normalizedInstallerLang;
		}

		if (!string.IsNullOrWhiteSpace(userSettings?.Language))
		{
			return NormalizeLanguage(userSettings.Language);
		}

		if (!string.IsNullOrWhiteSpace(installerLang))
		{
			string normalizedInstallerLang = NormalizeLanguage(installerLang);
			TryWriteUserSettings(new UserSettings
			{
				Language = normalizedInstallerLang,
				LastInstallerNonce = installerNonce
			});
			return normalizedInstallerLang;
		}

		return DefaultLanguage;
	}

	public static void SaveLanguage(string? languageCode)
	{
		string normalized = NormalizeLanguage(languageCode);
		UserSettings existing = TryReadUserSettings() ?? new UserSettings();
		(_, string? installerNonce) = TryReadInstallerLanguage();

		existing.Language = normalized;
		if (!string.IsNullOrWhiteSpace(installerNonce))
		{
			existing.LastInstallerNonce = installerNonce;
		}

		TryWriteUserSettings(existing);
	}

	public static string NormalizeLanguage(string? languageCode)
	{
		if (string.IsNullOrWhiteSpace(languageCode))
		{
			return DefaultLanguage;
		}

		string trimmed = languageCode.Trim().ToLowerInvariant();
		if (trimmed.StartsWith("pt", StringComparison.Ordinal))
		{
			return "pt";
		}
		if (trimmed.StartsWith("es", StringComparison.Ordinal))
		{
			return "es";
		}
		if (trimmed.StartsWith("ru", StringComparison.Ordinal))
		{
			return "ru";
		}
		if (trimmed.StartsWith("en", StringComparison.Ordinal))
		{
			return "en";
		}

		return SupportedLanguages.Contains(trimmed) ? trimmed : DefaultLanguage;
	}

	private static UserSettings? TryReadUserSettings()
	{
		try
		{
			string path = SettingsFilePath;
			if (!File.Exists(path))
			{
				return null;
			}
			string json = File.ReadAllText(path);
			return JsonSerializer.Deserialize<UserSettings>(json, JsonOptions);
		}
		catch
		{
			return null;
		}
	}

	private static void TryWriteUserSettings(UserSettings settings)
	{
		try
		{
			string path = SettingsFilePath;
			string? dir = Path.GetDirectoryName(path);
			if (!string.IsNullOrEmpty(dir))
			{
				Directory.CreateDirectory(dir);
			}
			string json = JsonSerializer.Serialize(settings, JsonOptions);
			File.WriteAllText(path, json);
		}
		catch
		{
			// Best-effort persistence; never crash the UI if AppData is read-only.
		}
	}

	private static (string? Language, string? Nonce) TryReadInstallerLanguage()
	{
		// Check HKCU first, then HKLM (64-bit view, then default view)
		(string? lang, string? nonce) = ReadRegistryPair(RegistryHive.CurrentUser, RegistryView.Default);
		if (!string.IsNullOrWhiteSpace(lang))
		{
			return (lang, nonce);
		}

		(lang, nonce) = ReadRegistryPair(RegistryHive.LocalMachine, RegistryView.Registry64);
		if (!string.IsNullOrWhiteSpace(lang))
		{
			return (lang, nonce);
		}

		return ReadRegistryPair(RegistryHive.LocalMachine, RegistryView.Registry32);
	}

	private static (string? Language, string? Nonce) ReadRegistryPair(RegistryHive hive, RegistryView view)
	{
		try
		{
			using RegistryKey baseKey = RegistryKey.OpenBaseKey(hive, view);
			using RegistryKey? subKey = baseKey.OpenSubKey(RegistrySubKey, writable: false);
			if (subKey == null)
			{
				return (null, null);
			}
			string? lang = subKey.GetValue(RegistryLanguageValue) as string;
			string? nonce = subKey.GetValue(RegistryNonceValue) as string;
			return (lang, nonce);
		}
		catch
		{
			return (null, null);
		}
	}
}
