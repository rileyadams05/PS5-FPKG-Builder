using System;
using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;
using System.Windows;
using LibProsperoPkg.Remake.Gui.Services;

namespace LibProsperoPkg.Remake.Gui.UI;

public partial class UpdateDialog : Window
{
	private readonly UpdateInfo updateInfo;
	private readonly string languageCode;
	private CancellationTokenSource? cancellation;
	private bool isUpdating;

	private static readonly Dictionary<string, Dictionary<string, string>> Strings = new Dictionary<string, Dictionary<string, string>>
	{
		["en"] = new Dictionary<string, string>
		{
			["Title"] = "Update Available",
			["Header"] = "Update available",
			["Line1"] = "A new version of PS5 FPKG Builder is available.",
			["Line2"] = "Click Update Now to download and install while keeping your language settings.",
			["Current"] = "Current version: ",
			["New"] = "New version: ",
			["Download"] = "Update Now",
			["Later"] = "Later",
			["Cancel"] = "Cancel",
			["Downloading"] = "Downloading update ({0:0}%)...",
			["DownloadingUnknown"] = "Downloading update...",
			["Installing"] = "Launching installer...",
			["Extracting"] = "Extracting update package...",
			["Restarting"] = "Applying update and restarting...",
			["Failed"] = "Update failed: {0}"
		},
		["pt"] = new Dictionary<string, string>
		{
			["Title"] = "Atualização Disponível",
			["Header"] = "Atualização disponível",
			["Line1"] = "Uma nova versão do PS5 FPKG Builder está disponível.",
			["Line2"] = "Clique em Atualizar agora para baixar e instalar mantendo suas configurações de idioma.",
			["Current"] = "Versão atual: ",
			["New"] = "Nova versão: ",
			["Download"] = "Atualizar agora",
			["Later"] = "Depois",
			["Cancel"] = "Cancelar",
			["Downloading"] = "Baixando atualização ({0:0}%)...",
			["DownloadingUnknown"] = "Baixando atualização...",
			["Installing"] = "Iniciando instalador...",
			["Extracting"] = "Extraindo pacote de atualização...",
			["Restarting"] = "Aplicando atualização e reiniciando...",
			["Failed"] = "Falha na atualização: {0}"
		},
		["es"] = new Dictionary<string, string>
		{
			["Title"] = "Actualización Disponible",
			["Header"] = "Actualización disponible",
			["Line1"] = "Hay una nueva versión de PS5 FPKG Builder disponible.",
			["Line2"] = "Haga clic en Actualizar ahora para descargar e instalar conservando su idioma.",
			["Current"] = "Versión actual: ",
			["New"] = "Nueva versión: ",
			["Download"] = "Actualizar ahora",
			["Later"] = "Más tarde",
			["Cancel"] = "Cancelar",
			["Downloading"] = "Descargando actualización ({0:0}%)...",
			["DownloadingUnknown"] = "Descargando actualización...",
			["Installing"] = "Iniciando instalador...",
			["Extracting"] = "Extrayendo paquete de actualización...",
			["Restarting"] = "Aplicando actualización y reiniciando...",
			["Failed"] = "Error al actualizar: {0}"
		},
		["ru"] = new Dictionary<string, string>
		{
			["Title"] = "Доступно обновление",
			["Header"] = "Доступно обновление",
			["Line1"] = "Доступна новая версия PS5 FPKG Builder.",
			["Line2"] = "Нажмите «Обновить» для загрузки и установки с сохранением выбранного языка.",
			["Current"] = "Текущая версия: ",
			["New"] = "Новая версия: ",
			["Download"] = "Обновить",
			["Later"] = "Позже",
			["Cancel"] = "Отмена",
			["Downloading"] = "Загрузка обновления ({0:0}%)...",
			["DownloadingUnknown"] = "Загрузка обновления...",
			["Installing"] = "Запуск установщика...",
			["Extracting"] = "Распаковка обновления...",
			["Restarting"] = "Применение обновления и перезапуск...",
			["Failed"] = "Ошибка обновления: {0}"
		}
	};

	public string DialogTitle => T("Title");
	public string HeaderText => T("Header");
	public string MessageLine1 => T("Line1");
	public string MessageLine2 => T("Line2");
	public string CurrentVersionLabel => T("Current");
	public string NewVersionLabel => T("New");
	public string DownloadButtonText => T("Download");
	public string LaterButtonText => T("Later");
	public string CurrentVersion => updateInfo.CurrentVersion;
	public string NewVersion => updateInfo.NewVersion;

	internal UpdateDialog(UpdateInfo updateInfo, string languageCode = "en")
	{
		this.updateInfo = updateInfo;
		this.languageCode = AppSettingsService.NormalizeLanguage(languageCode);
		InitializeComponent();
		DataContext = this;

		BtnDownload.Click += BtnDownload_Click;
		BtnLater.Click += BtnLater_Click;
	}

	private async void BtnDownload_Click(object sender, RoutedEventArgs e)
	{
		if (isUpdating)
		{
			return;
		}

		isUpdating = true;
		BtnDownload.IsEnabled = false;
		BtnLater.Content = T("Cancel");
		ProgressPanel.Visibility = Visibility.Visible;
		UpdateProgressBar.IsIndeterminate = true;
		StatusTextBlock.Text = T("DownloadingUnknown");
		cancellation = new CancellationTokenSource();

		try
		{
			Progress<UpdateProgress> progress = new Progress<UpdateProgress>(OnUpdateProgress);
			await new GitHubUpdateService().DownloadAndApplyUpdateAsync(updateInfo, progress, cancellation.Token);
			if (updateInfo.AssetKind == UpdateAssetKind.BrowserFallback)
			{
				Close();
			}
			else
			{
				Application.Current.Shutdown();
			}
		}
		catch (OperationCanceledException)
		{
			ResetAfterCancelOrFailure("");
		}
		catch (Exception ex)
		{
			ResetAfterCancelOrFailure(string.Format(T("Failed"), ex.Message));
		}
	}

	private void OnUpdateProgress(UpdateProgress progress)
	{
		switch (progress.Stage)
		{
			case "downloading":
				if (progress.Percent.HasValue)
				{
					UpdateProgressBar.IsIndeterminate = false;
					UpdateProgressBar.Value = progress.Percent.Value;
					StatusTextBlock.Text = string.Format(T("Downloading"), progress.Percent.Value);
				}
				else
				{
					UpdateProgressBar.IsIndeterminate = true;
					StatusTextBlock.Text = T("DownloadingUnknown");
				}
				break;
			case "installing":
				UpdateProgressBar.IsIndeterminate = true;
				StatusTextBlock.Text = T("Installing");
				break;
			case "extracting":
				UpdateProgressBar.IsIndeterminate = true;
				StatusTextBlock.Text = T("Extracting");
				break;
			case "restarting":
				UpdateProgressBar.IsIndeterminate = false;
				UpdateProgressBar.Value = 100;
				StatusTextBlock.Text = T("Restarting");
				break;
		}
	}

	private void ResetAfterCancelOrFailure(string statusMessage)
	{
		isUpdating = false;
		cancellation?.Dispose();
		cancellation = null;
		BtnDownload.IsEnabled = true;
		BtnLater.Content = T("Later");
		UpdateProgressBar.IsIndeterminate = false;
		UpdateProgressBar.Value = 0;
		StatusTextBlock.Text = statusMessage;
		if (string.IsNullOrEmpty(statusMessage))
		{
			ProgressPanel.Visibility = Visibility.Collapsed;
		}
	}

	private void BtnLater_Click(object sender, RoutedEventArgs e)
	{
		if (isUpdating)
		{
			cancellation?.Cancel();
			return;
		}
		Close();
	}

	private string T(string key)
	{
		if (Strings.TryGetValue(languageCode, out Dictionary<string, string>? map) && map.TryGetValue(key, out string? value))
		{
			return value;
		}
		return Strings["en"][key];
	}
}
