using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.ComponentModel;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Runtime.CompilerServices;
using System.Text;
using System.Text.RegularExpressions;
using System.Threading;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Forms;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Threading;
using LibProsperoPkg.Remake.Gui.Models;
using LibProsperoPkg.Remake.Gui.Services;
using LibProsperoPkg.Remake.Gui.UI;

namespace LibProsperoPkg.Remake.Gui.ViewModels;

internal sealed class MainViewModel : INotifyPropertyChanged
{
	private readonly SourceMetadataReader metadataReader = new SourceMetadataReader();

	private readonly PlayGoStatusService playGoStatusService = new PlayGoStatusService();

	private readonly BuildRequestValidator validator = new BuildRequestValidator();

	private readonly PackageBuildService buildService = new PackageBuildService();

	private readonly PackageOutputVerifier outputVerifier = new PackageOutputVerifier();

	private readonly PackageMetadataReader packageMetadataReader = new PackageMetadataReader();

	private readonly PackageExtractorService packageExtractorService = new PackageExtractorService();

	private readonly ImageToPkgConversionService conversionService = new ImageToPkgConversionService();

	private readonly ImagePreviewMetadataReader imagePreviewMetadataReader = new ImagePreviewMetadataReader();

	private readonly StoragePreflightService storagePreflightService = new StoragePreflightService();

	private readonly AmprLz4PackInspector amprLz4Inspector = new AmprLz4PackInspector();

	private OsfMountStatus osfMountStatus = OsfMountService.GetStatus();

	private string sourceFolder = "";

	private string outputFolder = "";

	private string temporaryDirectory = Path.GetTempPath();

	private string contentId = "";

	private string titleId = "-";

	private string title = "";

	private string version = "01.000.000";

	private string previewVersion = "-";

	private string passcode = new string('0', 32);

	private string region = "-";

	private string packageTypeText = "-";

	private string metadataStatus = "Import a prepared folder to view metadata.";

	private string playGoStatus = "Automatic PlayGo: 1 scenario / 1 chunk.";

	private string statusMessage = "Ready";

	private string resultSummary = "No package generated in this session.";

	private string logText = "";

	private string packagePath = "";

	private string conversionInputPath = "";

	private string conversionOutputFolder = "";

	private string conversionWorkFolder = Path.GetTempPath();

	private string conversionStatus = "";

	private string conversionResultSummary = "";

	private string progressText = "";

	private double logProgressValue;

	private bool hasLogProgressValue;

	private int currentBuildProgressStage;

	private int currentBuildProgressStageTotal;

	private string publishingToolsLibraryPath = "";

	private string readStatus = "";

	private string readExtractStatus = "";

	private string readExtractOutputFolder = "";

	private string readExtractResult = "";

	private string readTitle = "-";

	private string readContentId = "-";

	private string readTitleId = "-";

	private string readRegion = "-";

	private string readVersion = "-";

	private string readContentVersion = "-";

	private string readMasterVersion = "-";

	private string readPackageTypeText = "-";

	private string readPackageKind = "-";

	private string readConceptId = "-";

	private string readApplicationDrmType = "-";

	private string readApplicationCategoryType = "-";

	private string readRequiredSystemSoftwareVersion = "-";

	private string readSdkVersion = "-";

	private string readFileSize = "-";

	private string readEntrySummary = "-";

	private BitmapImage? coverImage;

	private BitmapImage? backgroundImage;

	private BitmapImage? readCoverImage;

	private BitmapImage? readBackgroundImage;

	private bool isBuilding;

	private bool isReadingSource;

	private bool isExtractingPackage;

	private bool isToastVisible;

	private bool isToastError;

	private string toastTitle = "";

	private string toastMessage = "";

	private string? lastOutputPath;

	private CancellationTokenSource? buildCancellation;

	private DispatcherTimer? toastTimer;

	private readonly StringBuilder logBuilder = new StringBuilder();

	private ComboOption<PackageBuildMode>? selectedPackageMode;

	private ComboOption<PublisherImageMode>? selectedImageMode;

	private ComboOption<KrakenBackendMode>? selectedKrakenBackend;

	private ComboOption<int>? selectedSdkVersion;

	private ComboOption<string>? selectedLanguage;

	private int krakenCompressionLevel = 7;

	private int krakenMaxDegreeOfParallelism;

	private int playGoChunkCount = 64;

	private bool deterministicBuild = true;

	private bool overrideSdkVersion;

	private bool calculateFinalSha256 = true;

	private static readonly Dictionary<string, Dictionary<string, string>> LocalizedStrings = new Dictionary<string, Dictionary<string, string>>
	{
		["pt"] = new Dictionary<string, string>
		{
			["BuildTab"] = "Build",
			["ReadTab"] = "Leitura",
			["ConvertTab"] = "Conversão",
			["ImportSection"] = "IMPORTAÇÃO",
			["ImportFolder"] = "Importar pasta",
			["ImportFile"] = "Importar arquivo",
			["ImportPackage"] = "Importar PKG",
			["ReadSection"] = "LEITURA DO PKG",
			["ConvertSection"] = "CONVERSÃO PARA PKG",
			["ConversionInput"] = "Imagem",
			["ConversionOutput"] = "Pasta de saída",
			["ConversionWork"] = "Pasta de trabalho",
			["ImportConversion"] = "Importar imagem",
			["ConvertToPkg"] = "Converter para PKG",
			["ConversionStatus"] = "Status",
			["PackagePath"] = "Arquivo PKG",
			["PackageDialogTitle"] = "Escolha um arquivo PKG",
			["BuildInputDialogTitle"] = "Escolha uma imagem exFAT/FFPKG/FFPFS/FFPFSC ou índice AMPR/LZ4",
			["ConversionDialogTitle"] = "Escolha uma imagem exFAT/FFPKG/FFPFS/FFPFSC",
			["PackageReadPrompt"] = "Importe um PKG para visualizar os metadados.",
			["ConversionPrompt"] = "Importe uma imagem .exfat, .ffpkg, .ffpfs ou .ffpfsc para converter em PKG.",
			["ImageMetadataPrompt"] = "Arquivo pronto; a leitura dos metadados será feita em segundo plano.",
			["ReadingMetadata"] = "Lendo metadados...",
			["ConversionReady"] = "Arquivo {0} pronto para extração.",
			["ConversionInputMissing"] = "Escolha um arquivo de imagem para extrair.",
			["ConversionStarted"] = "Conversão iniciada.",
			["ConversionInputLog"] = "Arquivo: {0}",
			["ConversionRunning"] = "Conversão em andamento",
			["ConversionSucceeded"] = "Conversão finalizada com sucesso.",
			["PackageReadLoaded"] = "PKG lido com sucesso.",
			["PackageReadErrorTitle"] = "Erro ao ler PKG",
			["BackgroundMissing"] = "Background não encontrado",
			["Cover"] = "Cover",
			["TitleId"] = "Title ID",
			["Region"] = "Região",
			["Version"] = "Versão",
			["Type"] = "Tipo",
			["RequiredSystemSoftwareVersion"] = "Sistema mínimo",
			["SdkVersion"] = "SDK",
			["ContentVersion"] = "Content version",
			["MasterVersion"] = "Master version",
			["ConceptId"] = "Concept ID",
			["ApplicationDrmType"] = "DRM",
			["ApplicationCategoryType"] = "Categoria",
			["PackageKind"] = "Formato",
			["FileSize"] = "Tamanho",
			["Entries"] = "Entradas",
			["ConfigSection"] = "CONFIGURAÇÃO",
			["OutputFolder"] = "Pasta de saída",
			["TemporaryFolder"] = "Pasta temporária",
			["Browse"] = "Procurar",
			["Title"] = "Título",
			["Passcode"] = "Passcode",
			["Package"] = "Pacote",
			["Image"] = "Imagem",
			["Kraken"] = "Kraken",
			["KrakenBackend"] = "Backend Kraken",
			["PublishingToolsLibrary"] = "libScePubTools.dll",
			["PublishingToolsDialogTitle"] = "Escolha a libScePubTools.dll",
			["OverrideSdkVersion"] = "Sobrescrever SDK",
			["CalculateFinalSha256"] = "Calcular SHA-256 final",
			["PlayGo"] = "PlayGo",
			["DeterministicBuild"] = "Build determinístico",
			["Log"] = "LOG",
			["Clear"] = "Limpar",
			["BuildPkg"] = "Build PKG",
			["ExtractionSection"] = "EXTRAÇÃO",
			["ExtractDestination"] = "Destino",
			["ExtractPackage"] = "Extrair PKG",
			["ExtractFolder"] = "Extrair pasta",
			["ExtractingSource"] = "Extraindo pasta fonte...",
			["ExtractionStarted"] = "Extração iniciada.",
			["ExtractionRunning"] = "Extração em andamento",
			["ExtractionSucceeded"] = "Extração finalizada com sucesso.",
			["ExtractionReady"] = "Pasta fonte pronta: {0}",
			["ExtractionToastMessage"] = "{0} foi extraído; confira a pasta fonte antes do Build.",
			["Cancel"] = "Cancelar",
			["OpenOutput"] = "Abrir saída",
			["Footer"] = "Dev. by Phoenixx | Créditos: Drakmor e SvenGDK pelo projeto inicial",
			["ClearImport"] = "Limpar",
			["ImportCleared"] = "Importação limpa da visualização.",
			["Language"] = "Idioma",
			["OsfMountReady"] = "OSFMount: pronto",
			["OsfMountNeedsAdmin"] = "OSFMount: abrir como administrador",
			["OsfMountAdapterMissing"] = "OSFMount: adaptador ausente",
			["OsfMountDriverMissing"] = "OSFMount: driver não instalado",
			["OsfMountDriverDisabled"] = "OSFMount: driver desativado",
			["OsfMountMissing"] = "OSFMount: não instalado",
			["OsfMountNoDrive"] = "OSFMount: sem letra livre",
			["OsfMountReadyTip"] = "OSFMount detectado em {0}. Montagem automática disponível; próxima letra provável: {1}:",
			["OsfMountNeedsAdminTip"] = "OSFMount detectado em {0}, mas a montagem automática precisa que o PS5 FPKG Builder seja aberto como administrador.",
			["OsfMountAdapterMissingTip"] = "OSFMount detectado em {0}. O pacote do driver está no Driver Store, mas o adaptador ROOT\\osfdisk não foi criado. Use hdwwiz ou devcon para criar o adaptador legado.",
			["OsfMountDriverMissingTip"] = "OSFMount detectado em {0}, mas o driver osfdisk não está registrado no Windows. Reinstale como administrador ou instale o driver via pnputil.",
			["OsfMountDriverDisabledTip"] = "OSFMount detectado em {0}, mas o driver osfdisk está desativado ou não foi instalado. Reinstale o OSFMount e reinicie o Windows.",
			["OsfMountMissingTip"] = "OSFMount não foi encontrado. Instalação opcional: {0}",
			["OsfMountNoDriveTip"] = "OSFMount detectado em {0}, mas não há letra de unidade livre para montar a imagem.",
			["ImportPrompt"] = "Importe uma pasta preparada, pasta AMPR/LZ4 ou arquivo de imagem para extrair a fonte antes do Build.",
			["UnsupportedBuildInput"] = "Arquivo não suportado no Build. Use .exfat, .ffpkg, .ffpfs, .ffpfsc ou ampr_assets.index.",
			["PlayGoAutomatic"] = "PlayGo automático: 1 cenário / {0} chunk(s).",
			["Ready"] = "Pronto",
			["NoPackage"] = "Nenhum pacote gerado nesta sessão.",
			["ParamReadError"] = "Não foi possível ler param.json: {0}",
			["ParamMissing"] = "sce_sys/param.json não encontrado; um arquivo mínimo será gerado no build.",
			["MetadataLoaded"] = "Metadata carregada de sce_sys/param.json.",
			["Lz4MetadataLoaded"] = "AMPR/LZ4 detectado: {0}.",
			["Lz4MetadataWarning"] = "AMPR/LZ4 detectado: {0}. Atenção: {1}.",
			["Lz4Summary"] = "{0} arquivo(s) empacotado(s), {1} volume(s), {2} em volumes, {3} chunk(s) LZ4",
			["Lz4MissingVolumes"] = "volume(s) ausente(s): {0}",
			["Lz4BuildLog"] = "AMPR/LZ4: {0}",
			["Lz4Incomplete"] = "AMPR/LZ4 incompleto: {0}",
			["Lz4IndexImported"] = "Índice AMPR/LZ4 importado: {0}",
			["FolderImported"] = "Pasta importada: {0}",
			["CheckFields"] = "Verifique os campos",
			["CheckingStorage"] = "Verificando espaço em disco...",
			["StorageCheckOk"] = "Espaço em disco validado.",
			["StorageCheckFailed"] = "Não foi possível validar o espaço em disco.",
			["DiskSpaceTitle"] = "Espaço insuficiente",
			["DiskSpaceToast"] = "Escolha outra pasta temporária/saída ou libere espaço.",
			["StorageCheckingBuild"] = "Verificando espaço em disco antes da build...",
			["StorageCheckingExtraction"] = "Verificando espaço em disco antes da extração...",
			["StorageSourceSize"] = "Tamanho estimado da fonte: {0}",
			["StorageImageSize"] = "Tamanho da imagem: {0}",
			["StorageOutputFolder"] = "pasta de saída",
			["StorageTemporaryFolder"] = "pasta temporária",
			["StorageCannotIdentifyDrive"] = "Não foi possível identificar a unidade de: {0}",
			["StorageCannotReadFreeSpace"] = "Não foi possível ler o espaço livre da unidade {0}: {1}",
			["StorageDriveNotReady"] = "A unidade {0} não está pronta.",
			["StorageRequirementDetail"] = "{0}: {1} ({2})",
			["StorageVolumeInsufficient"] = "Unidade {0}: disponível {1}, necessário {2}.",
			["StorageInsufficientIntro"] = "Espaço insuficiente para iniciar com segurança.",
			["StorageInsufficientHint"] = "Libere espaço ou escolha outra pasta temporária/saída em uma unidade com mais espaço.",
			["BuildRunning"] = "Build em andamento",
			["GeneratingPackage"] = "Gerando pacote...",
			["BuildStarted"] = "Build iniciada.",
			["SourceLog"] = "Fonte: {0}",
			["OutputLog"] = "Saída: {0}",
			["TempLog"] = "Temporária: {0}",
			["KrakenBackendLog"] = "Backend Kraken: {0}",
			["PublishingToolsLog"] = "Publishing Tools: {0}",
			["SdkOverrideLog"] = "SDK sobrescrito: {0}",
			["SdkPreservedLog"] = "SDK preservado do param.json.",
			["KrakenLog"] = "Kraken: nível {0}, threads {1}.",
			["LibProspero26Log"] = "Pipeline PKG compatível: PLAINTEXT_NOAUTH com NAPS publisher antigo e Kraken built-in.",
			["FinalSha256Enabled"] = "SHA-256 final ativado.",
			["FinalSha256Disabled"] = "SHA-256 final desativado.",
			["TempBuildFolderRemoved"] = "Pasta temporária da build removida: {0}",
			["TempBuildFolderPreserved"] = "Pasta temporária preservada por segurança: {0}",
			["TempBuildFolderCleanupWarning"] = "Aviso: não foi possível remover a pasta temporária da build: {0}",
			["WarningLog"] = "AVISO: {0}",
			["VerifyingOutput"] = "Verificando arquivo final...",
			["SizeLog"] = "Tamanho: {0} bytes",
			["MarkerLog"] = "Marcador: {0}",
			["BuildSucceeded"] = "Build finalizada com sucesso.",
			["Done"] = "Concluído",
			["BuildCanceledLog"] = "Build cancelada pelo usuário.",
			["Canceled"] = "Cancelado",
			["BuildCanceled"] = "Build cancelada.",
			["ErrorLog"] = "ERRO: {0}",
			["Error"] = "Erro",
			["BuildError"] = "Erro na build",
			["Canceling"] = "Cancelando...",
			["CancelRequested"] = "Cancelamento solicitado.",
			["ToastSuccessTitle"] = "PKG gerado com sucesso",
			["ToastSuccessMessage"] = "{0} foi gerado na pasta de saída.",
			["ToastErrorTitle"] = "Erro ao gerar PKG",
			["ToastValidationTitle"] = "Verifique os campos",
			["PackageApplication"] = "Application (APP)",
			["PackageHomebrew"] = "Homebrew",
			["PackageAdditionalContent"] = "Additional content (AC)",
			["ImageNative"] = "Native - AES-XTS",
			["ImagePlaintext"] = "PLAINTEXT_NOAUTH",
			["KrakenBackendPublishingToolsRequired"] = "Publishing Tools obrigatório",
			["KrakenBackendBuiltIn"] = "Built-in",
			["KrakenBackendAutomatic"] = "Automático",
			["KrakenBackendUncompressed"] = "Sem compressão"
		},
		["en"] = new Dictionary<string, string>
		{
			["BuildTab"] = "Build",
			["ReadTab"] = "Reader",
			["ConvertTab"] = "Conversion",
			["ImportSection"] = "IMPORT",
			["ImportFolder"] = "Import folder",
			["ImportFile"] = "Import file",
			["ImportPackage"] = "Import PKG",
			["ReadSection"] = "PKG READER",
			["ConvertSection"] = "CONVERT TO PKG",
			["ConversionInput"] = "Image",
			["ConversionOutput"] = "Output folder",
			["ConversionWork"] = "Work folder",
			["ImportConversion"] = "Import image",
			["ConvertToPkg"] = "Convert to PKG",
			["ConversionStatus"] = "Status",
			["PackagePath"] = "PKG file",
			["PackageDialogTitle"] = "Choose a PKG file",
			["BuildInputDialogTitle"] = "Choose an exFAT/FFPKG/FFPFS/FFPFSC image or AMPR/LZ4 index",
			["ConversionDialogTitle"] = "Choose an exFAT/FFPKG/FFPFS/FFPFSC image",
			["PackageReadPrompt"] = "Import a PKG to preview metadata.",
			["ConversionPrompt"] = "Import a .exfat, .ffpkg, .ffpfs, or .ffpfsc image to convert it to PKG.",
			["ImageMetadataPrompt"] = "File ready; metadata will be read in the background.",
			["ReadingMetadata"] = "Reading metadata...",
			["ConversionReady"] = "{0} file ready for extraction.",
			["ConversionInputMissing"] = "Choose an image file to extract.",
			["ConversionStarted"] = "Conversion started.",
			["ConversionInputLog"] = "File: {0}",
			["ConversionRunning"] = "Conversion running",
			["ConversionSucceeded"] = "Conversion completed successfully.",
			["PackageReadLoaded"] = "PKG read successfully.",
			["PackageReadErrorTitle"] = "Error reading PKG",
			["BackgroundMissing"] = "Background not found",
			["Cover"] = "Cover",
			["TitleId"] = "Title ID",
			["Region"] = "Region",
			["Version"] = "Version",
			["Type"] = "Type",
			["RequiredSystemSoftwareVersion"] = "Minimum system",
			["SdkVersion"] = "SDK",
			["ContentVersion"] = "Content version",
			["MasterVersion"] = "Master version",
			["ConceptId"] = "Concept ID",
			["ApplicationDrmType"] = "DRM",
			["ApplicationCategoryType"] = "Category",
			["PackageKind"] = "Format",
			["FileSize"] = "Size",
			["Entries"] = "Entries",
			["ConfigSection"] = "CONFIGURATION",
			["OutputFolder"] = "Output folder",
			["TemporaryFolder"] = "Temporary folder",
			["Browse"] = "Browse",
			["Title"] = "Title",
			["Passcode"] = "Passcode",
			["Package"] = "Package",
			["Image"] = "Image",
			["Kraken"] = "Kraken",
			["KrakenBackend"] = "Kraken backend",
			["PublishingToolsLibrary"] = "libScePubTools.dll",
			["PublishingToolsDialogTitle"] = "Choose libScePubTools.dll",
			["OverrideSdkVersion"] = "Override SDK",
			["CalculateFinalSha256"] = "Calculate final SHA-256",
			["PlayGo"] = "PlayGo",
			["DeterministicBuild"] = "Deterministic build",
			["Log"] = "LOG",
			["Clear"] = "Clear",
			["BuildPkg"] = "Build PKG",
			["ExtractionSection"] = "EXTRACTION",
			["ExtractDestination"] = "Destination",
			["ExtractPackage"] = "Extract PKG",
			["ExtractFolder"] = "Extract folder",
			["ExtractingSource"] = "Extracting source folder...",
			["ExtractionStarted"] = "Extraction started.",
			["ExtractionRunning"] = "Extraction running",
			["ExtractionSucceeded"] = "Extraction completed successfully.",
			["ExtractionReady"] = "Source folder ready: {0}",
			["ExtractionToastMessage"] = "{0} was extracted; check the source folder before Build.",
			["Cancel"] = "Cancel",
			["OpenOutput"] = "Open output",
			["Footer"] = "Dev. by Phoenixx | Credits: Drakmor and SvenGDK for the original project",
			["ClearImport"] = "Clear",
			["ImportCleared"] = "Import cleared from the preview.",
			["Language"] = "Language",
			["OsfMountReady"] = "OSFMount: ready",
			["OsfMountNeedsAdmin"] = "OSFMount: run as administrator",
			["OsfMountAdapterMissing"] = "OSFMount: adapter missing",
			["OsfMountDriverMissing"] = "OSFMount: driver not installed",
			["OsfMountDriverDisabled"] = "OSFMount: driver disabled",
			["OsfMountMissing"] = "OSFMount: not installed",
			["OsfMountNoDrive"] = "OSFMount: no free drive letter",
			["OsfMountReadyTip"] = "OSFMount detected at {0}. Automatic mounting is available; likely next drive letter: {1}:",
			["OsfMountNeedsAdminTip"] = "OSFMount was detected at {0}, but automatic mounting requires PS5 FPKG Builder to run as administrator.",
			["OsfMountAdapterMissingTip"] = "OSFMount was detected at {0}. The driver package is in the Driver Store, but the ROOT\\osfdisk adapter was not created. Use hdwwiz or devcon to create the legacy adapter.",
			["OsfMountDriverMissingTip"] = "OSFMount was detected at {0}, but the osfdisk driver is not registered in Windows. Reinstall as administrator or install the driver with pnputil.",
			["OsfMountDriverDisabledTip"] = "OSFMount was detected at {0}, but the osfdisk driver is disabled or was not installed. Reinstall OSFMount and restart Windows.",
			["OsfMountMissingTip"] = "OSFMount was not found. Optional install: {0}",
			["OsfMountNoDriveTip"] = "OSFMount was detected at {0}, but no free drive letter is available for mounting.",
			["ImportPrompt"] = "Import a prepared folder, AMPR/LZ4 folder, or image file to extract the source before Build.",
			["UnsupportedBuildInput"] = "Unsupported Build file. Use .exfat, .ffpkg, .ffpfs, .ffpfsc, or ampr_assets.index.",
			["PlayGoAutomatic"] = "Automatic PlayGo: 1 scenario / {0} chunk(s).",
			["Ready"] = "Ready",
			["NoPackage"] = "No package generated in this session.",
			["ParamReadError"] = "Could not read param.json: {0}",
			["ParamMissing"] = "sce_sys/param.json was not found; a minimal file will be generated during build.",
			["MetadataLoaded"] = "Metadata loaded from sce_sys/param.json.",
			["Lz4MetadataLoaded"] = "AMPR/LZ4 detected: {0}.",
			["Lz4MetadataWarning"] = "AMPR/LZ4 detected: {0}. Warning: {1}.",
			["Lz4Summary"] = "{0} packed file(s), {1} volume(s), {2} in volumes, {3} LZ4 chunk(s)",
			["Lz4MissingVolumes"] = "missing volume(s): {0}",
			["Lz4BuildLog"] = "AMPR/LZ4: {0}",
			["Lz4Incomplete"] = "Incomplete AMPR/LZ4: {0}",
			["Lz4IndexImported"] = "AMPR/LZ4 index imported: {0}",
			["FolderImported"] = "Folder imported: {0}",
			["CheckFields"] = "Check the fields",
			["CheckingStorage"] = "Checking disk space...",
			["StorageCheckOk"] = "Disk space validated.",
			["StorageCheckFailed"] = "Could not validate disk space.",
			["DiskSpaceTitle"] = "Insufficient disk space",
			["DiskSpaceToast"] = "Choose another temporary/output folder or free up space.",
			["StorageCheckingBuild"] = "Checking disk space before build...",
			["StorageCheckingExtraction"] = "Checking disk space before extraction...",
			["StorageSourceSize"] = "Estimated source size: {0}",
			["StorageImageSize"] = "Image size: {0}",
			["StorageOutputFolder"] = "output folder",
			["StorageTemporaryFolder"] = "temporary folder",
			["StorageCannotIdentifyDrive"] = "Could not identify the drive for: {0}",
			["StorageCannotReadFreeSpace"] = "Could not read free space on drive {0}: {1}",
			["StorageDriveNotReady"] = "Drive {0} is not ready.",
			["StorageRequirementDetail"] = "{0}: {1} ({2})",
			["StorageVolumeInsufficient"] = "Drive {0}: available {1}, required {2}.",
			["StorageInsufficientIntro"] = "Insufficient disk space to start safely.",
			["StorageInsufficientHint"] = "Free up space or choose another temporary/output folder on a drive with more space.",
			["BuildRunning"] = "Build running",
			["GeneratingPackage"] = "Generating package...",
			["BuildStarted"] = "Build started.",
			["SourceLog"] = "Source: {0}",
			["OutputLog"] = "Output: {0}",
			["TempLog"] = "Temporary: {0}",
			["KrakenBackendLog"] = "Kraken backend: {0}",
			["PublishingToolsLog"] = "Publishing Tools: {0}",
			["SdkOverrideLog"] = "SDK override: {0}",
			["SdkPreservedLog"] = "SDK preserved from param.json.",
			["KrakenLog"] = "Kraken: level {0}, threads {1}.",
			["LibProspero26Log"] = "Compatible PKG pipeline: PLAINTEXT_NOAUTH with legacy publisher NAPS and built-in Kraken.",
			["FinalSha256Enabled"] = "Final SHA-256 enabled.",
			["FinalSha256Disabled"] = "Final SHA-256 disabled.",
			["TempBuildFolderRemoved"] = "Build temporary folder removed: {0}",
			["TempBuildFolderPreserved"] = "Temporary folder preserved for safety: {0}",
			["TempBuildFolderCleanupWarning"] = "Warning: could not remove the build temporary folder: {0}",
			["WarningLog"] = "WARNING: {0}",
			["VerifyingOutput"] = "Verifying final file...",
			["SizeLog"] = "Size: {0} bytes",
			["MarkerLog"] = "Marker: {0}",
			["BuildSucceeded"] = "Build completed successfully.",
			["Done"] = "Done",
			["BuildCanceledLog"] = "Build canceled by the user.",
			["Canceled"] = "Canceled",
			["BuildCanceled"] = "Build canceled.",
			["ErrorLog"] = "ERROR: {0}",
			["Error"] = "Error",
			["BuildError"] = "Build error",
			["Canceling"] = "Canceling...",
			["CancelRequested"] = "Cancel requested.",
			["ToastSuccessTitle"] = "PKG generated successfully",
			["ToastSuccessMessage"] = "{0} was generated in the output folder.",
			["ToastErrorTitle"] = "Error generating PKG",
			["ToastValidationTitle"] = "Check the fields",
			["PackageApplication"] = "Application (APP)",
			["PackageHomebrew"] = "Homebrew",
			["PackageAdditionalContent"] = "Additional content (AC)",
			["ImageNative"] = "Native - AES-XTS",
			["ImagePlaintext"] = "PLAINTEXT_NOAUTH",
			["KrakenBackendPublishingToolsRequired"] = "Publishing Tools required",
			["KrakenBackendBuiltIn"] = "Built-in",
			["KrakenBackendAutomatic"] = "Automatic",
			["KrakenBackendUncompressed"] = "Uncompressed"
		},
		["es"] = new Dictionary<string, string>
		{
			["BuildTab"] = "Build",
			["ReadTab"] = "Lectura",
			["ConvertTab"] = "Conversión",
			["ImportSection"] = "IMPORTACIÓN",
			["ImportFolder"] = "Importar carpeta",
			["ImportFile"] = "Importar archivo",
			["ImportPackage"] = "Importar PKG",
			["ReadSection"] = "LECTURA DEL PKG",
			["ConvertSection"] = "CONVERSIÓN A PKG",
			["ConversionInput"] = "Imagen",
			["ConversionOutput"] = "Carpeta de salida",
			["ConversionWork"] = "Carpeta de trabajo",
			["ImportConversion"] = "Importar imagen",
			["ConvertToPkg"] = "Convertir a PKG",
			["ConversionStatus"] = "Estado",
			["PackagePath"] = "Archivo PKG",
			["PackageDialogTitle"] = "Elige un archivo PKG",
			["BuildInputDialogTitle"] = "Elige una imagen exFAT/FFPKG/FFPFS/FFPFSC o un índice AMPR/LZ4",
			["ConversionDialogTitle"] = "Elige una imagen exFAT/FFPKG/FFPFS/FFPFSC",
			["PackageReadPrompt"] = "Importa un PKG para visualizar los metadatos.",
			["ConversionPrompt"] = "Importa una imagen .exfat, .ffpkg, .ffpfs o .ffpfsc para extraer la carpeta fuente.",
			["ImageMetadataPrompt"] = "Archivo listo; los metadatos se leerán en segundo plano.",
			["ReadingMetadata"] = "Leyendo metadatos...",
			["ConversionReady"] = "Archivo {0} listo para extracción.",
			["ConversionInputMissing"] = "Elige un archivo de imagen para extraer.",
			["ConversionStarted"] = "Conversión iniciada.",
			["ConversionInputLog"] = "Archivo: {0}",
			["ConversionRunning"] = "Conversión en progreso",
			["ConversionSucceeded"] = "Conversión finalizada con éxito.",
			["PackageReadLoaded"] = "PKG leído con éxito.",
			["PackageReadErrorTitle"] = "Error al leer PKG",
			["BackgroundMissing"] = "Background no encontrado",
			["Cover"] = "Cover",
			["TitleId"] = "Title ID",
			["Region"] = "Region",
			["Version"] = "Version",
			["Type"] = "Tipo",
			["RequiredSystemSoftwareVersion"] = "Sistema mínimo",
			["SdkVersion"] = "SDK",
			["ContentVersion"] = "Content version",
			["MasterVersion"] = "Master version",
			["ConceptId"] = "Concept ID",
			["ApplicationDrmType"] = "DRM",
			["ApplicationCategoryType"] = "Categoría",
			["PackageKind"] = "Formato",
			["FileSize"] = "Tamaño",
			["Entries"] = "Entradas",
			["ConfigSection"] = "CONFIGURACIÓN",
			["OutputFolder"] = "Carpeta de salida",
			["TemporaryFolder"] = "Carpeta temporal",
			["Browse"] = "Buscar",
			["Title"] = "Título",
			["Passcode"] = "Passcode",
			["Package"] = "Paquete",
			["Image"] = "Imagen",
			["Kraken"] = "Kraken",
			["KrakenBackend"] = "Backend Kraken",
			["PublishingToolsLibrary"] = "libScePubTools.dll",
			["PublishingToolsDialogTitle"] = "Elige libScePubTools.dll",
			["OverrideSdkVersion"] = "Sobrescribir SDK",
			["CalculateFinalSha256"] = "Calcular SHA-256 final",
			["PlayGo"] = "PlayGo",
			["DeterministicBuild"] = "Build determinístico",
			["Log"] = "LOG",
			["Clear"] = "Limpiar",
			["BuildPkg"] = "Build PKG",
			["ExtractionSection"] = "EXTRACCIÓN",
			["ExtractDestination"] = "Destino",
			["ExtractPackage"] = "Extraer PKG",
			["ExtractFolder"] = "Extraer carpeta",
			["ExtractingSource"] = "Extrayendo carpeta fuente...",
			["ExtractionStarted"] = "Extracción iniciada.",
			["ExtractionRunning"] = "Extracción en progreso",
			["ExtractionSucceeded"] = "Extracción finalizada con éxito.",
			["ExtractionReady"] = "Carpeta fuente lista: {0}",
			["ExtractionToastMessage"] = "{0} se extrajo; revisa la carpeta fuente antes del Build.",
			["Cancel"] = "Cancelar",
			["OpenOutput"] = "Abrir salida",
			["Footer"] = "Dev. by Phoenixx | Créditos: Drakmor y SvenGDK por el proyecto inicial",
			["ClearImport"] = "Limpiar",
			["ImportCleared"] = "Importación limpiada de la vista previa.",
			["Language"] = "Idioma",
			["OsfMountReady"] = "OSFMount: listo",
			["OsfMountNeedsAdmin"] = "OSFMount: abrir como administrador",
			["OsfMountAdapterMissing"] = "OSFMount: adaptador ausente",
			["OsfMountDriverMissing"] = "OSFMount: driver no instalado",
			["OsfMountDriverDisabled"] = "OSFMount: driver desactivado",
			["OsfMountMissing"] = "OSFMount: no instalado",
			["OsfMountNoDrive"] = "OSFMount: sin letra libre",
			["OsfMountReadyTip"] = "OSFMount detectado en {0}. Montaje automático disponible; próxima letra probable: {1}:",
			["OsfMountNeedsAdminTip"] = "OSFMount detectado en {0}, pero el montaje automático requiere abrir PS5 FPKG Builder como administrador.",
			["OsfMountAdapterMissingTip"] = "OSFMount detectado en {0}. El paquete del driver está en el Driver Store, pero el adaptador ROOT\\osfdisk no fue creado. Usa hdwwiz o devcon para crear el adaptador heredado.",
			["OsfMountDriverMissingTip"] = "OSFMount detectado en {0}, pero el driver osfdisk no está registrado en Windows. Reinstálalo como administrador o instala el driver con pnputil.",
			["OsfMountDriverDisabledTip"] = "OSFMount detectado en {0}, pero el driver osfdisk está desactivado o no fue instalado. Reinstala OSFMount y reinicia Windows.",
			["OsfMountMissingTip"] = "OSFMount no fue encontrado. Instalación opcional: {0}",
			["OsfMountNoDriveTip"] = "OSFMount detectado en {0}, pero no hay una letra de unidad libre para montar la imagen.",
			["ImportPrompt"] = "Importa una carpeta preparada, carpeta AMPR/LZ4 o una imagen para generar el PKG.",
			["UnsupportedBuildInput"] = "Archivo no soportado en Build. Usa .exfat, .ffpkg, .ffpfs, .ffpfsc o ampr_assets.index.",
			["PlayGoAutomatic"] = "PlayGo automático: 1 escenario / {0} chunk(s).",
			["Ready"] = "Listo",
			["NoPackage"] = "No se generó ningún paquete en esta sesión.",
			["ParamReadError"] = "No fue posible leer param.json: {0}",
			["ParamMissing"] = "sce_sys/param.json no encontrado; se generará un archivo mínimo durante el build.",
			["MetadataLoaded"] = "Metadata cargada desde sce_sys/param.json.",
			["Lz4MetadataLoaded"] = "AMPR/LZ4 detectado: {0}.",
			["Lz4MetadataWarning"] = "AMPR/LZ4 detectado: {0}. Atención: {1}.",
			["Lz4Summary"] = "{0} archivo(s) empaquetado(s), {1} volumen(es), {2} en volúmenes, {3} chunk(s) LZ4",
			["Lz4MissingVolumes"] = "volumen(es) ausente(s): {0}",
			["Lz4BuildLog"] = "AMPR/LZ4: {0}",
			["Lz4Incomplete"] = "AMPR/LZ4 incompleto: {0}",
			["Lz4IndexImported"] = "Índice AMPR/LZ4 importado: {0}",
			["FolderImported"] = "Carpeta importada: {0}",
			["CheckFields"] = "Verifica los campos",
			["CheckingStorage"] = "Verificando espacio en disco...",
			["StorageCheckOk"] = "Espacio en disco validado.",
			["StorageCheckFailed"] = "No fue posible validar el espacio en disco.",
			["DiskSpaceTitle"] = "Espacio insuficiente",
			["DiskSpaceToast"] = "Elige otra carpeta temporal/salida o libera espacio.",
			["StorageCheckingBuild"] = "Verificando espacio en disco antes del build...",
			["StorageCheckingExtraction"] = "Verificando espacio en disco antes de la extracción...",
			["StorageSourceSize"] = "Tamaño estimado de la fuente: {0}",
			["StorageImageSize"] = "Tamaño de la imagen: {0}",
			["StorageOutputFolder"] = "carpeta de salida",
			["StorageTemporaryFolder"] = "carpeta temporal",
			["StorageCannotIdentifyDrive"] = "No fue posible identificar la unidad de: {0}",
			["StorageCannotReadFreeSpace"] = "No fue posible leer el espacio libre de la unidad {0}: {1}",
			["StorageDriveNotReady"] = "La unidad {0} no está lista.",
			["StorageRequirementDetail"] = "{0}: {1} ({2})",
			["StorageVolumeInsufficient"] = "Unidad {0}: disponible {1}, necesario {2}.",
			["StorageInsufficientIntro"] = "Espacio insuficiente para iniciar con seguridad.",
			["StorageInsufficientHint"] = "Libera espacio o elige otra carpeta temporal/salida en una unidad con más espacio.",
			["BuildRunning"] = "Build en progreso",
			["GeneratingPackage"] = "Generando paquete...",
			["BuildStarted"] = "Build iniciado.",
			["SourceLog"] = "Fuente: {0}",
			["OutputLog"] = "Salida: {0}",
			["TempLog"] = "Temporal: {0}",
			["KrakenBackendLog"] = "Backend Kraken: {0}",
			["PublishingToolsLog"] = "Publishing Tools: {0}",
			["SdkOverrideLog"] = "SDK sobrescrito: {0}",
			["SdkPreservedLog"] = "SDK preservado desde param.json.",
			["KrakenLog"] = "Kraken: nivel {0}, threads {1}.",
			["LibProspero26Log"] = "Pipeline PKG compatible: PLAINTEXT_NOAUTH con NAPS publisher antiguo y Kraken built-in.",
			["FinalSha256Enabled"] = "SHA-256 final activado.",
			["FinalSha256Disabled"] = "SHA-256 final desactivado.",
			["TempBuildFolderRemoved"] = "Carpeta temporal del build eliminada: {0}",
			["TempBuildFolderPreserved"] = "Carpeta temporal preservada por seguridad: {0}",
			["TempBuildFolderCleanupWarning"] = "Aviso: no fue posible eliminar la carpeta temporal del build: {0}",
			["WarningLog"] = "AVISO: {0}",
			["VerifyingOutput"] = "Verificando archivo final...",
			["SizeLog"] = "Tamaño: {0} bytes",
			["MarkerLog"] = "Marcador: {0}",
			["BuildSucceeded"] = "Build finalizado con éxito.",
			["Done"] = "Concluido",
			["BuildCanceledLog"] = "Build cancelado por el usuario.",
			["Canceled"] = "Cancelado",
			["BuildCanceled"] = "Build cancelado.",
			["ErrorLog"] = "ERROR: {0}",
			["Error"] = "Error",
			["BuildError"] = "Error de build",
			["Canceling"] = "Cancelando...",
			["CancelRequested"] = "Cancelación solicitada.",
			["ToastSuccessTitle"] = "PKG generado con éxito",
			["ToastSuccessMessage"] = "{0} se generó en la carpeta de salida.",
			["ToastErrorTitle"] = "Error al generar PKG",
			["ToastValidationTitle"] = "Verifica los campos",
			["PackageApplication"] = "Application (APP)",
			["PackageHomebrew"] = "Homebrew",
			["PackageAdditionalContent"] = "Additional content (AC)",
			["ImageNative"] = "Native - AES-XTS",
			["ImagePlaintext"] = "PLAINTEXT_NOAUTH",
			["KrakenBackendPublishingToolsRequired"] = "Publishing Tools obligatorio",
			["KrakenBackendBuiltIn"] = "Built-in",
			["KrakenBackendAutomatic"] = "Automático",
			["KrakenBackendUncompressed"] = "Sin compresión"
		},
		["ru"] = new Dictionary<string, string>
		{
			["BuildTab"] = "Сборка",
			["ReadTab"] = "Чтение",
			["ConvertTab"] = "Конверсия",
			["ImportSection"] = "ИМПОРТ",
			["ImportFolder"] = "Импорт папки",
			["ImportFile"] = "Импорт файла",
			["ImportPackage"] = "Импорт PKG",
			["ReadSection"] = "ЧТЕНИЕ PKG",
			["ConvertSection"] = "КОНВЕРСИЯ В PKG",
			["ConversionInput"] = "Образ",
			["ConversionOutput"] = "Папка результата",
			["ConversionWork"] = "Рабочая папка",
			["ImportConversion"] = "Импорт образа",
			["ConvertToPkg"] = "Конвертировать в PKG",
			["ConversionStatus"] = "Статус",
			["PackagePath"] = "Файл PKG",
			["PackageDialogTitle"] = "Выберите файл PKG",
			["BuildInputDialogTitle"] = "Выберите образ exFAT/FFPKG/FFPFS/FFPFSC или индекс AMPR/LZ4",
			["ConversionDialogTitle"] = "Выберите образ exFAT/FFPKG/FFPFS/FFPFSC",
			["PackageReadPrompt"] = "Импортируйте PKG для просмотра метаданных.",
			["ConversionPrompt"] = "Импортируйте образ .exfat, .ffpkg, .ffpfs или .ffpfsc для конверсии в PKG.",
			["ImageMetadataPrompt"] = "Файл готов; метаданные будут прочитаны в фоне.",
			["ReadingMetadata"] = "Чтение метаданных...",
			["ConversionReady"] = "Файл {0} готов к извлечению.",
			["ConversionInputMissing"] = "Выберите образ для конверсии.",
			["ConversionStarted"] = "Конверсия началась.",
			["ConversionInputLog"] = "Файл: {0}",
			["ConversionRunning"] = "Конверсия выполняется",
			["ConversionSucceeded"] = "Конверсия успешно завершена.",
			["PackageReadLoaded"] = "PKG успешно прочитан.",
			["PackageReadErrorTitle"] = "Ошибка чтения PKG",
			["BackgroundMissing"] = "Фон не найден",
			["Cover"] = "Обложка",
			["TitleId"] = "Title ID",
			["Region"] = "Регион",
			["Version"] = "Версия",
			["Type"] = "Тип",
			["RequiredSystemSoftwareVersion"] = "Мин. система",
			["SdkVersion"] = "SDK",
			["ContentVersion"] = "Content version",
			["MasterVersion"] = "Master version",
			["ConceptId"] = "Concept ID",
			["ApplicationDrmType"] = "DRM",
			["ApplicationCategoryType"] = "Категория",
			["PackageKind"] = "Формат",
			["FileSize"] = "Размер",
			["Entries"] = "Записи",
			["ConfigSection"] = "НАСТРОЙКИ",
			["OutputFolder"] = "Папка результата",
			["TemporaryFolder"] = "Временная папка",
			["Browse"] = "Выбрать",
			["Title"] = "Название",
			["Passcode"] = "Passcode",
			["Package"] = "Пакет",
			["Image"] = "Образ",
			["Kraken"] = "Kraken",
			["KrakenBackend"] = "Бэкенд Kraken",
			["PublishingToolsLibrary"] = "libScePubTools.dll",
			["PublishingToolsDialogTitle"] = "Выберите libScePubTools.dll",
			["OverrideSdkVersion"] = "Переопределить SDK",
			["CalculateFinalSha256"] = "Вычислять итоговый SHA-256",
			["PlayGo"] = "PlayGo",
			["DeterministicBuild"] = "Детерминированная сборка",
			["Log"] = "ЖУРНАЛ",
			["Clear"] = "Очистить",
			["BuildPkg"] = "Собрать PKG",
			["ExtractionSection"] = "ИЗВЛЕЧЕНИЕ",
			["ExtractDestination"] = "Назначение",
			["ExtractPackage"] = "Извлечь PKG",
			["ExtractFolder"] = "Извлечь папку",
			["ExtractingSource"] = "Извлечение исходной папки...",
			["ExtractionStarted"] = "Извлечение началось.",
			["ExtractionRunning"] = "Извлечение выполняется",
			["ExtractionSucceeded"] = "Извлечение успешно завершено.",
			["ExtractionReady"] = "Исходная папка готова: {0}",
			["ExtractionToastMessage"] = "{0} извлечено; проверьте исходную папку перед сборкой.",
			["Cancel"] = "Отмена",
			["OpenOutput"] = "Открыть результат",
			["Footer"] = "Dev. by Phoenixx | Кредиты: Drakmor и SvenGDK за исходный проект",
			["ClearImport"] = "Очистить",
			["ImportCleared"] = "Импорт очищен из предпросмотра.",
			["Language"] = "Язык",
			["OsfMountReady"] = "OSFMount: готов",
			["OsfMountNeedsAdmin"] = "OSFMount: запуск от администратора",
			["OsfMountAdapterMissing"] = "OSFMount: адаптер отсутствует",
			["OsfMountDriverMissing"] = "OSFMount: драйвер не установлен",
			["OsfMountDriverDisabled"] = "OSFMount: драйвер отключен",
			["OsfMountMissing"] = "OSFMount: не установлен",
			["OsfMountNoDrive"] = "OSFMount: нет свободной буквы",
			["OsfMountReadyTip"] = "OSFMount обнаружен: {0}. Автоматическое монтирование доступно; вероятная буква диска: {1}:",
			["OsfMountNeedsAdminTip"] = "OSFMount обнаружен: {0}, но автоматическое монтирование требует запуска PS5 FPKG Builder от администратора.",
			["OsfMountAdapterMissingTip"] = "OSFMount обнаружен: {0}. Пакет драйвера есть в Driver Store, но адаптер ROOT\\osfdisk не создан. Используйте hdwwiz или devcon для создания legacy-адаптера.",
			["OsfMountDriverMissingTip"] = "OSFMount обнаружен: {0}, но драйвер osfdisk не зарегистрирован в Windows. Переустановите от администратора или установите драйвер через pnputil.",
			["OsfMountDriverDisabledTip"] = "OSFMount обнаружен: {0}, но драйвер osfdisk отключен или не установлен. Переустановите OSFMount и перезапустите Windows.",
			["OsfMountMissingTip"] = "OSFMount не найден. Необязательная установка: {0}",
			["OsfMountNoDriveTip"] = "OSFMount обнаружен: {0}, но нет свободной буквы диска для монтирования образа.",
			["ImportPrompt"] = "Импортируйте подготовленную папку, папку AMPR/LZ4 или образ для создания PKG.",
			["UnsupportedBuildInput"] = "Файл не поддерживается в Build. Используйте .exfat, .ffpkg, .ffpfs, .ffpfsc или ampr_assets.index.",
			["PlayGoAutomatic"] = "PlayGo автоматически: 1 сценарий / {0} chunk(s).",
			["Ready"] = "Готово",
			["NoPackage"] = "В этой сессии пакет не создан.",
			["ParamReadError"] = "Не удалось прочитать param.json: {0}",
			["ParamMissing"] = "sce_sys/param.json не найден; минимальный файл будет создан при сборке.",
			["MetadataLoaded"] = "Метаданные загружены из sce_sys/param.json.",
			["Lz4MetadataLoaded"] = "AMPR/LZ4 обнаружен: {0}.",
			["Lz4MetadataWarning"] = "AMPR/LZ4 обнаружен: {0}. Внимание: {1}.",
			["Lz4Summary"] = "{0} упак. файл(ов), {1} том(ов), {2} в томах, {3} LZ4 chunk(s)",
			["Lz4MissingVolumes"] = "отсутствующие тома: {0}",
			["Lz4BuildLog"] = "AMPR/LZ4: {0}",
			["Lz4Incomplete"] = "Неполный AMPR/LZ4: {0}",
			["Lz4IndexImported"] = "Индекс AMPR/LZ4 импортирован: {0}",
			["FolderImported"] = "Папка импортирована: {0}",
			["CheckFields"] = "Проверьте поля",
			["CheckingStorage"] = "Проверка места на диске...",
			["StorageCheckOk"] = "Место на диске проверено.",
			["StorageCheckFailed"] = "Не удалось проверить место на диске.",
			["DiskSpaceTitle"] = "Недостаточно места",
			["DiskSpaceToast"] = "Выберите другую временную/выходную папку или освободите место.",
			["StorageCheckingBuild"] = "Проверка места на диске перед сборкой...",
			["StorageCheckingExtraction"] = "Проверка места на диске перед извлечением...",
			["StorageSourceSize"] = "Оценочный размер источника: {0}",
			["StorageImageSize"] = "Размер образа: {0}",
			["StorageOutputFolder"] = "папка результата",
			["StorageTemporaryFolder"] = "временная папка",
			["StorageCannotIdentifyDrive"] = "Не удалось определить диск для: {0}",
			["StorageCannotReadFreeSpace"] = "Не удалось прочитать свободное место на диске {0}: {1}",
			["StorageDriveNotReady"] = "Диск {0} не готов.",
			["StorageRequirementDetail"] = "{0}: {1} ({2})",
			["StorageVolumeInsufficient"] = "Диск {0}: доступно {1}, требуется {2}.",
			["StorageInsufficientIntro"] = "Недостаточно места для безопасного запуска.",
			["StorageInsufficientHint"] = "Освободите место или выберите другую временную/выходную папку на диске с большим объемом.",
			["BuildRunning"] = "Сборка выполняется",
			["GeneratingPackage"] = "Создание пакета...",
			["BuildStarted"] = "Сборка началась.",
			["SourceLog"] = "Источник: {0}",
			["OutputLog"] = "Результат: {0}",
			["TempLog"] = "Временная папка: {0}",
			["KrakenBackendLog"] = "Бэкенд Kraken: {0}",
			["PublishingToolsLog"] = "Publishing Tools: {0}",
			["SdkOverrideLog"] = "SDK переопределен: {0}",
			["SdkPreservedLog"] = "SDK сохранен из param.json.",
			["KrakenLog"] = "Kraken: уровень {0}, потоки {1}.",
			["LibProspero26Log"] = "Совместимый PKG-пайплайн: PLAINTEXT_NOAUTH с legacy publisher NAPS и встроенным Kraken.",
			["FinalSha256Enabled"] = "Итоговый SHA-256 включен.",
			["FinalSha256Disabled"] = "Итоговый SHA-256 отключен.",
			["TempBuildFolderRemoved"] = "Временная папка сборки удалена: {0}",
			["TempBuildFolderPreserved"] = "Временная папка сохранена из соображений безопасности: {0}",
			["TempBuildFolderCleanupWarning"] = "Предупреждение: не удалось удалить временную папку сборки: {0}",
			["WarningLog"] = "ПРЕДУПРЕЖДЕНИЕ: {0}",
			["VerifyingOutput"] = "Проверка итогового файла...",
			["SizeLog"] = "Размер: {0} байт",
			["MarkerLog"] = "Маркер: {0}",
			["BuildSucceeded"] = "Сборка успешно завершена.",
			["Done"] = "Готово",
			["BuildCanceledLog"] = "Сборка отменена пользователем.",
			["Canceled"] = "Отменено",
			["BuildCanceled"] = "Сборка отменена.",
			["ErrorLog"] = "ОШИБКА: {0}",
			["Error"] = "Ошибка",
			["BuildError"] = "Ошибка сборки",
			["Canceling"] = "Отмена...",
			["CancelRequested"] = "Запрошена отмена.",
			["ToastSuccessTitle"] = "PKG успешно создан",
			["ToastSuccessMessage"] = "{0} создан в папке результата.",
			["ToastErrorTitle"] = "Ошибка создания PKG",
			["ToastValidationTitle"] = "Проверьте поля",
			["PackageApplication"] = "Приложение (APP)",
			["PackageHomebrew"] = "Homebrew",
			["PackageAdditionalContent"] = "Дополнительный контент (AC)",
			["ImageNative"] = "Native - AES-XTS",
			["ImagePlaintext"] = "PLAINTEXT_NOAUTH",
			["KrakenBackendPublishingToolsRequired"] = "Publishing Tools обязателен",
			["KrakenBackendBuiltIn"] = "Встроенный",
			["KrakenBackendAutomatic"] = "Автоматически",
			["KrakenBackendUncompressed"] = "Без сжатия"
		}
	};

	public ObservableCollection<ComboOption<string>> LanguageOptions { get; }

	public ObservableCollection<ComboOption<PackageBuildMode>> PackageModes { get; }

	public ObservableCollection<ComboOption<PublisherImageMode>> ImageModes { get; }

	public ObservableCollection<ComboOption<KrakenBackendMode>> KrakenBackendModes { get; }

	public ObservableCollection<ComboOption<int>> SdkVersionOptions { get; }

	public ICommand ImportFolderCommand { get; }

	public ICommand ImportBuildImageCommand { get; }

	public ICommand ClearImportCommand { get; }

	public ICommand BrowseOutputCommand { get; }

	public ICommand BrowseTempCommand { get; }

	public ICommand BrowsePublishingToolsCommand { get; }

	public ICommand ImportConversionImageCommand { get; }

	public ICommand BrowseConversionOutputCommand { get; }

	public ICommand BrowseConversionWorkCommand { get; }

	public ICommand BuildCommand { get; }

	public ICommand ConvertToPkgCommand { get; }

	public ICommand CancelCommand { get; }

	public ICommand OpenOutputCommand { get; }

	public ICommand ClearLogCommand { get; }

	public ICommand ImportPackageCommand { get; }

	public ICommand ExtractPackageCommand { get; }

	public ICommand BrowseExtractOutputCommand { get; }

	public string AppTitle => "PS5 FPKG Builder";

	public string BuildTabLabel => T("BuildTab");

	public string ReadTabLabel => T("ReadTab");

	public string ConvertTabLabel => T("ConvertTab");

	public string ImportSectionLabel => T("ImportSection");

	public string ImportFolderButtonText => T("ImportFolder");

	public string ImportFileButtonText => T("ImportFile");

	public string ClearImportButtonText => T("ClearImport");

	public string ImportPackageButtonText => T("ImportPackage");

	public string ReadSectionLabel => T("ReadSection");

	public string ExtractionSectionLabel => T("ExtractionSection");

	public string ExtractDestinationButtonText => T("ExtractDestination");

	public string ExtractPackageButtonText => T("ExtractPackage");

	public string ConvertSectionLabel => T("ConvertSection");

	public string ConversionInputLabel => T("ConversionInput");

	public string ConversionOutputLabel => T("ConversionOutput");

	public string ConversionWorkLabel => T("ConversionWork");

	public string ImportConversionButtonText => T("ImportConversion");

	public string ConvertButtonText => T("ConvertToPkg");

	public string ConversionStatusLabel => T("ConversionStatus");

	public string PackagePathLabel => T("PackagePath");

	public string RequiredSystemSoftwareVersionLabel => T("RequiredSystemSoftwareVersion");

	public string SdkVersionLabel => T("SdkVersion");

	public string ContentVersionLabel => T("ContentVersion");

	public string MasterVersionLabel => T("MasterVersion");

	public string ConceptIdLabel => T("ConceptId");

	public string ApplicationDrmTypeLabel => T("ApplicationDrmType");

	public string ApplicationCategoryTypeLabel => T("ApplicationCategoryType");

	public string PackageKindLabel => T("PackageKind");

	public string FileSizeLabel => T("FileSize");

	public string EntriesLabel => T("Entries");

	public string BackgroundMissingText => T("BackgroundMissing");

	public string CoverPlaceholderText => T("Cover");

	public string TitleIdLabel => T("TitleId");

	public string RegionLabel => T("Region");

	public string VersionLabel => T("Version");

	public string TypeLabel => T("Type");

	public string ConfigSectionLabel => T("ConfigSection");

	public string OutputFolderLabel => T("OutputFolder");

	public string TemporaryFolderLabel => T("TemporaryFolder");

	public string BrowseButtonText => T("Browse");

	public string TitleLabel => T("Title");

	public string PasscodeLabel => T("Passcode");

	public string PackageLabel => T("Package");

	public string ImageLabel => T("Image");

	public string KrakenLabel => T("Kraken");

	public string KrakenBackendLabel => T("KrakenBackend");

	public string PublishingToolsLibraryLabel => T("PublishingToolsLibrary");

	public string OverrideSdkVersionLabel => T("OverrideSdkVersion");

	public string CalculateFinalSha256Label => T("CalculateFinalSha256");

	public string PlayGoLabel => T("PlayGo");

	public string DeterministicBuildLabel => T("DeterministicBuild");

	public string LogSectionLabel => T("Log");

	public string ClearButtonText => T("Clear");

	public string BuildButtonText => T("BuildPkg");

	public string CancelButtonText => T("Cancel");

	public string OpenOutputButtonText => T("OpenOutput");

	public string FooterText => T("Footer");

	public string LanguageLabel => T("Language");

	public string OsfMountStatusText
	{
		get
		{
			if (!osfMountStatus.IsInstalled)
			{
				return T("OsfMountMissing");
			}
			if (!osfMountStatus.IsAdministrator)
			{
				return T("OsfMountNeedsAdmin");
			}
			if (!osfMountStatus.IsDriverInstalled)
			{
				if (osfMountStatus.IsDriverPackageStaged)
				{
					return T("OsfMountAdapterMissing");
				}
				return T("OsfMountDriverMissing");
			}
			if (!osfMountStatus.IsDriverAvailable)
			{
				return T("OsfMountDriverDisabled");
			}
			if (!osfMountStatus.HasAvailableDriveLetter)
			{
				return T("OsfMountNoDrive");
			}
			return T("OsfMountReady");
		}
	}

	public string OsfMountStatusToolTip
	{
		get
		{
			if (!osfMountStatus.IsInstalled)
			{
				return T("OsfMountMissingTip", "https://www.osforensics.com/tools/mount-disk-images.html");
			}
			if (!osfMountStatus.IsAdministrator)
			{
				return T("OsfMountNeedsAdminTip", osfMountStatus.ExecutablePath ?? "OSFMount");
			}
			if (!osfMountStatus.IsDriverInstalled)
			{
				if (osfMountStatus.IsDriverPackageStaged)
				{
					return T("OsfMountAdapterMissingTip", osfMountStatus.ExecutablePath ?? "OSFMount");
				}
				return T("OsfMountDriverMissingTip", osfMountStatus.ExecutablePath ?? "OSFMount");
			}
			if (!osfMountStatus.IsDriverAvailable)
			{
				return T("OsfMountDriverDisabledTip", osfMountStatus.ExecutablePath ?? "OSFMount");
			}
			if (!osfMountStatus.HasAvailableDriveLetter)
			{
				return T("OsfMountNoDriveTip", osfMountStatus.ExecutablePath ?? "OSFMount");
			}
			return T("OsfMountReadyTip", osfMountStatus.ExecutablePath ?? "OSFMount", osfMountStatus.AvailableDriveLetter?.ToString() ?? "-");
		}
	}

	public Brush OsfMountStatusBrush
	{
		get
		{
			if (!osfMountStatus.CanAutoMount)
			{
				if (!osfMountStatus.IsInstalled)
				{
					return Brushes.IndianRed;
				}
				return Brushes.Gold;
			}
			return Brushes.LimeGreen;
		}
	}

	public bool IsToastVisible
	{
		get
		{
			return isToastVisible;
		}
		set
		{
			SetField(ref isToastVisible, value, "IsToastVisible");
		}
	}

	public bool IsToastError
	{
		get
		{
			return isToastError;
		}
		set
		{
			SetField(ref isToastError, value, "IsToastError");
		}
	}

	public string ToastTitle
	{
		get
		{
			return toastTitle;
		}
		set
		{
			SetField(ref toastTitle, value, "ToastTitle");
		}
	}

	public string ToastMessage
	{
		get
		{
			return toastMessage;
		}
		set
		{
			SetField(ref toastMessage, value, "ToastMessage");
		}
	}

	public string SourceFolder
	{
		get
		{
			return sourceFolder;
		}
		set
		{
			if (SetField(ref sourceFolder, value, "SourceFolder"))
			{
				OnPropertyChanged("BuildButtonText");
			}
		}
	}

	public string OutputFolder
	{
		get
		{
			return outputFolder;
		}
		set
		{
			SetField(ref outputFolder, value, "OutputFolder");
		}
	}

	public string TemporaryDirectory
	{
		get
		{
			return temporaryDirectory;
		}
		set
		{
			SetField(ref temporaryDirectory, value, "TemporaryDirectory");
		}
	}

	public string ContentId
	{
		get
		{
			return contentId;
		}
		set
		{
			if (SetField(ref contentId, value.ToUpperInvariant(), "ContentId"))
			{
				Region = SourceMetadataReader.DetectRegionFromContentId(value);
				TitleId = SafeExtractTitleId(value);
			}
		}
	}

	public string TitleId
	{
		get
		{
			return titleId;
		}
		set
		{
			SetField(ref titleId, string.IsNullOrWhiteSpace(value) ? "-" : value, "TitleId");
		}
	}

	public string Title
	{
		get
		{
			return title;
		}
		set
		{
			SetField(ref title, value, "Title");
		}
	}

	public string Version
	{
		get
		{
			return version;
		}
		set
		{
			SetField(ref version, value, "Version");
		}
	}

	public string PreviewVersion
	{
		get
		{
			return previewVersion;
		}
		set
		{
			SetField(ref previewVersion, string.IsNullOrWhiteSpace(value) ? "-" : value, "PreviewVersion");
		}
	}

	public string Passcode
	{
		get
		{
			return passcode;
		}
		set
		{
			SetField(ref passcode, value, "Passcode");
		}
	}

	public string Region
	{
		get
		{
			return region;
		}
		set
		{
			SetField(ref region, string.IsNullOrWhiteSpace(value) ? "-" : value, "Region");
		}
	}

	public string PackageTypeText
	{
		get
		{
			return packageTypeText;
		}
		set
		{
			SetField(ref packageTypeText, value, "PackageTypeText");
		}
	}

	public string MetadataStatus
	{
		get
		{
			return metadataStatus;
		}
		set
		{
			SetField(ref metadataStatus, value, "MetadataStatus");
		}
	}

	public string PlayGoStatus
	{
		get
		{
			return playGoStatus;
		}
		set
		{
			SetField(ref playGoStatus, value, "PlayGoStatus");
		}
	}

	public string StatusMessage
	{
		get
		{
			return statusMessage;
		}
		set
		{
			SetField(ref statusMessage, value, "StatusMessage");
		}
	}

	public string ResultSummary
	{
		get
		{
			return resultSummary;
		}
		set
		{
			SetField(ref resultSummary, value, "ResultSummary");
		}
	}

	public string LogText
	{
		get
		{
			return logText;
		}
		set
		{
			if (SetField(ref logText, value, "LogText"))
			{
				RaiseCommands();
			}
		}
	}

	public string PackagePath
	{
		get
		{
			return packagePath;
		}
		set
		{
			SetField(ref packagePath, value, "PackagePath");
		}
	}

	public string ConversionInputPath
	{
		get
		{
			return conversionInputPath;
		}
		set
		{
			SetField(ref conversionInputPath, value, "ConversionInputPath");
		}
	}

	public string ConversionOutputFolder
	{
		get
		{
			return conversionOutputFolder;
		}
		set
		{
			SetField(ref conversionOutputFolder, value, "ConversionOutputFolder");
		}
	}

	public string ConversionWorkFolder
	{
		get
		{
			return conversionWorkFolder;
		}
		set
		{
			SetField(ref conversionWorkFolder, value, "ConversionWorkFolder");
		}
	}

	public string ConversionStatus
	{
		get
		{
			return conversionStatus;
		}
		set
		{
			SetField(ref conversionStatus, value, "ConversionStatus");
		}
	}

	public string ConversionResultSummary
	{
		get
		{
			return conversionResultSummary;
		}
		set
		{
			SetField(ref conversionResultSummary, value, "ConversionResultSummary");
		}
	}

	public string ProgressText
	{
		get
		{
			return progressText;
		}
		set
		{
			SetField(ref progressText, value, "ProgressText");
		}
	}

	public double LogProgressValue
	{
		get
		{
			return logProgressValue;
		}
		set
		{
			double num = Math.Clamp(value, 0.0, 100.0);
			if (!(Math.Abs(logProgressValue - num) < 0.05))
			{
				logProgressValue = num;
				OnPropertyChanged("LogProgressValue");
				OnPropertyChanged("LogProgressPercentText");
			}
		}
	}

	public string LogProgressPercentText
	{
		get
		{
			if (!hasLogProgressValue)
			{
				if (!IsBusy)
				{
					return "--%";
				}
				return "...";
			}
			IFormatProvider currentCulture = CultureInfo.CurrentCulture;
			DefaultInterpolatedStringHandler handler = new DefaultInterpolatedStringHandler(1, 1, currentCulture);
			handler.AppendFormatted(LogProgressValue, "0.#");
			handler.AppendLiteral("%");
			return string.Create(currentCulture, ref handler);
		}
	}

	public string PublishingToolsLibraryPath
	{
		get
		{
			return publishingToolsLibraryPath;
		}
		set
		{
			SetField(ref publishingToolsLibraryPath, value, "PublishingToolsLibraryPath");
		}
	}

	public string ReadStatus
	{
		get
		{
			return readStatus;
		}
		set
		{
			SetField(ref readStatus, value, "ReadStatus");
		}
	}

	public string ReadTitle
	{
		get
		{
			return readTitle;
		}
		set
		{
			SetField(ref readTitle, string.IsNullOrWhiteSpace(value) ? "-" : value, "ReadTitle");
		}
	}

	public string ReadContentId
	{
		get
		{
			return readContentId;
		}
		set
		{
			SetField(ref readContentId, string.IsNullOrWhiteSpace(value) ? "-" : value, "ReadContentId");
		}
	}

	public string ReadTitleId
	{
		get
		{
			return readTitleId;
		}
		set
		{
			SetField(ref readTitleId, string.IsNullOrWhiteSpace(value) ? "-" : value, "ReadTitleId");
		}
	}

	public string ReadRegion
	{
		get
		{
			return readRegion;
		}
		set
		{
			SetField(ref readRegion, string.IsNullOrWhiteSpace(value) ? "-" : value, "ReadRegion");
		}
	}

	public string ReadVersion
	{
		get
		{
			return readVersion;
		}
		set
		{
			SetField(ref readVersion, string.IsNullOrWhiteSpace(value) ? "-" : value, "ReadVersion");
		}
	}

	public string ReadContentVersion
	{
		get
		{
			return readContentVersion;
		}
		set
		{
			SetField(ref readContentVersion, string.IsNullOrWhiteSpace(value) ? "-" : value, "ReadContentVersion");
		}
	}

	public string ReadMasterVersion
	{
		get
		{
			return readMasterVersion;
		}
		set
		{
			SetField(ref readMasterVersion, string.IsNullOrWhiteSpace(value) ? "-" : value, "ReadMasterVersion");
		}
	}

	public string ReadPackageTypeText
	{
		get
		{
			return readPackageTypeText;
		}
		set
		{
			SetField(ref readPackageTypeText, string.IsNullOrWhiteSpace(value) ? "-" : value, "ReadPackageTypeText");
		}
	}

	public string ReadPackageKind
	{
		get
		{
			return readPackageKind;
		}
		set
		{
			SetField(ref readPackageKind, string.IsNullOrWhiteSpace(value) ? "-" : value, "ReadPackageKind");
		}
	}

	public string ReadConceptId
	{
		get
		{
			return readConceptId;
		}
		set
		{
			SetField(ref readConceptId, string.IsNullOrWhiteSpace(value) ? "-" : value, "ReadConceptId");
		}
	}

	public string ReadApplicationDrmType
	{
		get
		{
			return readApplicationDrmType;
		}
		set
		{
			SetField(ref readApplicationDrmType, string.IsNullOrWhiteSpace(value) ? "-" : value, "ReadApplicationDrmType");
		}
	}

	public string ReadApplicationCategoryType
	{
		get
		{
			return readApplicationCategoryType;
		}
		set
		{
			SetField(ref readApplicationCategoryType, string.IsNullOrWhiteSpace(value) ? "-" : value, "ReadApplicationCategoryType");
		}
	}

	public string ReadRequiredSystemSoftwareVersion
	{
		get
		{
			return readRequiredSystemSoftwareVersion;
		}
		set
		{
			SetField(ref readRequiredSystemSoftwareVersion, string.IsNullOrWhiteSpace(value) ? "-" : value, "ReadRequiredSystemSoftwareVersion");
		}
	}

	public string ReadSdkVersion
	{
		get
		{
			return readSdkVersion;
		}
		set
		{
			SetField(ref readSdkVersion, string.IsNullOrWhiteSpace(value) ? "-" : value, "ReadSdkVersion");
		}
	}

	public string ReadFileSize
	{
		get
		{
			return readFileSize;
		}
		set
		{
			SetField(ref readFileSize, string.IsNullOrWhiteSpace(value) ? "-" : value, "ReadFileSize");
		}
	}

	public string ReadEntrySummary
	{
		get
		{
			return readEntrySummary;
		}
		set
		{
			SetField(ref readEntrySummary, string.IsNullOrWhiteSpace(value) ? "-" : value, "ReadEntrySummary");
		}
	}

	public string ReadExtractStatus
	{
		get
		{
			return readExtractStatus;
		}
		set
		{
			SetField(ref readExtractStatus, value, "ReadExtractStatus");
		}
	}

	public string ExtractOutputFolder
	{
		get
		{
			return readExtractOutputFolder;
		}
		set
		{
			SetField(ref readExtractOutputFolder, value, "ExtractOutputFolder");
		}
	}

	public string ReadExtractResult
	{
		get
		{
			return readExtractResult;
		}
		set
		{
			SetField(ref readExtractResult, value, "ReadExtractResult");
		}
	}

	public bool IsExtractingPackage
	{
		get
		{
			return isExtractingPackage;
		}
		set
		{
			if (SetField(ref isExtractingPackage, value, "IsExtractingPackage"))
			{
				OnPropertyChanged("IsBusy");
				RaiseCommands();
			}
		}
	}

	public BitmapImage? CoverImage
	{
		get
		{
			return coverImage;
		}
		set
		{
			if (SetField(ref coverImage, value, "CoverImage"))
			{
				OnPropertyChanged("HasCoverImage");
			}
		}
	}

	public BitmapImage? BackgroundImage
	{
		get
		{
			return backgroundImage;
		}
		set
		{
			if (SetField(ref backgroundImage, value, "BackgroundImage"))
			{
				OnPropertyChanged("HasBackgroundImage");
			}
		}
	}

	public BitmapImage? ReadCoverImage
	{
		get
		{
			return readCoverImage;
		}
		set
		{
			if (SetField(ref readCoverImage, value, "ReadCoverImage"))
			{
				OnPropertyChanged("HasReadCoverImage");
			}
		}
	}

	public BitmapImage? ReadBackgroundImage
	{
		get
		{
			return readBackgroundImage;
		}
		set
		{
			if (SetField(ref readBackgroundImage, value, "ReadBackgroundImage"))
			{
				OnPropertyChanged("HasReadBackgroundImage");
			}
		}
	}

	public bool HasCoverImage => CoverImage != null;

	public bool HasBackgroundImage => BackgroundImage != null;

	public bool HasReadCoverImage => ReadCoverImage != null;

	public bool HasReadBackgroundImage => ReadBackgroundImage != null;

	public bool IsBuilding
	{
		get
		{
			return isBuilding;
		}
		set
		{
			if (SetField(ref isBuilding, value, "IsBuilding"))
			{
				OnPropertyChanged("IsBusy");
				OnPropertyChanged("IsProgressVisible");
				OnPropertyChanged("IsLogProgressVisible");
				OnPropertyChanged("IsLogProgressIndeterminate");
				OnPropertyChanged("LogProgressPercentText");
				RaiseCommands();
			}
		}
	}

	public bool IsReadingSource
	{
		get
		{
			return isReadingSource;
		}
		set
		{
			if (SetField(ref isReadingSource, value, "IsReadingSource"))
			{
				OnPropertyChanged("IsBusy");
				OnPropertyChanged("IsProgressVisible");
				OnPropertyChanged("IsLogProgressVisible");
				OnPropertyChanged("IsLogProgressIndeterminate");
				OnPropertyChanged("LogProgressPercentText");
				RaiseCommands();
			}
		}
	}

	public bool IsBusy
	{
		get
		{
			if (!IsBuilding && !IsReadingSource)
			{
				return IsExtractingPackage;
			}
			return true;
		}
	}

	public bool IsProgressVisible => IsBusy;

	public bool IsLogProgressVisible => IsBusy;

	public bool IsLogProgressIndeterminate
	{
		get
		{
			if (IsBusy)
			{
				return !hasLogProgressValue;
			}
			return false;
		}
	}

	public ComboOption<PackageBuildMode>? SelectedPackageMode
	{
		get
		{
			return selectedPackageMode;
		}
		set
		{
			if (SetField(ref selectedPackageMode, value, "SelectedPackageMode") && value != null)
			{
				PackageTypeText = value.Text;
			}
		}
	}

	public ComboOption<PublisherImageMode>? SelectedImageMode
	{
		get
		{
			return selectedImageMode;
		}
		set
		{
			SetField(ref selectedImageMode, value, "SelectedImageMode");
		}
	}

	public ComboOption<KrakenBackendMode>? SelectedKrakenBackend
	{
		get
		{
			return selectedKrakenBackend;
		}
		set
		{
			SetField(ref selectedKrakenBackend, value, "SelectedKrakenBackend");
		}
	}

	public ComboOption<int>? SelectedSdkVersion
	{
		get
		{
			return selectedSdkVersion;
		}
		set
		{
			SetField(ref selectedSdkVersion, value, "SelectedSdkVersion");
		}
	}

	public ComboOption<string>? SelectedLanguage
	{
		get
		{
			return selectedLanguage;
		}
		set
		{
			if (SetField(ref selectedLanguage, value, "SelectedLanguage") && !(value == null))
			{
				AppSettingsService.SaveLanguage(value.Value);
				PackageBuildMode packageMode = SelectedPackageMode?.Value ?? PackageBuildMode.Application;
				PublisherImageMode imageMode = SelectedImageMode?.Value ?? PublisherImageMode.PlaintextNoAuth;
				KrakenBackendMode krakenBackend = SelectedKrakenBackend?.Value ?? KrakenBackendMode.BuiltIn;
				int sdkVersion = SelectedSdkVersion?.Value ?? 9;
				RebuildSdkVersionOptions(sdkVersion);
				RebuildOptionLabels(packageMode, imageMode, krakenBackend);
				RefreshLocalizedBindings();
			}
		}
	}

	public int KrakenCompressionLevel
	{
		get
		{
			return krakenCompressionLevel;
		}
		set
		{
			SetField(ref krakenCompressionLevel, value, "KrakenCompressionLevel");
		}
	}

	public int KrakenMaxDegreeOfParallelism
	{
		get
		{
			return krakenMaxDegreeOfParallelism;
		}
		set
		{
			SetField(ref krakenMaxDegreeOfParallelism, value, "KrakenMaxDegreeOfParallelism");
		}
	}

	public int PlayGoChunkCount
	{
		get
		{
			return playGoChunkCount;
		}
		set
		{
			SetField(ref playGoChunkCount, value, "PlayGoChunkCount");
		}
	}

	public bool DeterministicBuild
	{
		get
		{
			return deterministicBuild;
		}
		set
		{
			SetField(ref deterministicBuild, value, "DeterministicBuild");
		}
	}

	public bool OverrideSdkVersion
	{
		get
		{
			return overrideSdkVersion;
		}
		set
		{
			SetField(ref overrideSdkVersion, value, "OverrideSdkVersion");
		}
	}

	public bool CalculateFinalSha256
	{
		get
		{
			return calculateFinalSha256;
		}
		set
		{
			SetField(ref calculateFinalSha256, value, "CalculateFinalSha256");
		}
	}

	private string LanguageCode => SelectedLanguage?.Value ?? "en";

	public string CurrentLanguageCode => LanguageCode;

	public event PropertyChangedEventHandler? PropertyChanged;

	public MainViewModel()
	{
		LanguageOptions = new ObservableCollection<ComboOption<string>>
		{
			new ComboOption<string>("English", "en"),
			new ComboOption<string>("Português", "pt"),
			new ComboOption<string>("Español", "es"),
			new ComboOption<string>("Русский", "ru")
		};
		string initialLanguage = AppSettingsService.LoadInitialLanguage();
		selectedLanguage = LanguageOptions.FirstOrDefault((ComboOption<string> option) => string.Equals(option.Value, initialLanguage, StringComparison.OrdinalIgnoreCase)) ?? LanguageOptions[0];
		PackageModes = new ObservableCollection<ComboOption<PackageBuildMode>>();
		ImageModes = new ObservableCollection<ComboOption<PublisherImageMode>>();
		KrakenBackendModes = new ObservableCollection<ComboOption<KrakenBackendMode>>();
		SdkVersionOptions = new ObservableCollection<ComboOption<int>>();
		RebuildSdkVersionOptions(9);
		RebuildOptionLabels(PackageBuildMode.Application, PublisherImageMode.PlaintextNoAuth, KrakenBackendMode.BuiltIn);
		publishingToolsLibraryPath = DetectDefaultPublishingToolsLibraryPath();
		ResetLocalizedStateText();
		ImportFolderCommand = new RelayCommand(ImportFolder, () => !IsBusy);
		ImportBuildImageCommand = new RelayCommand(async delegate
		{
			await ImportBuildImageAsync();
		}, () => !IsBusy);
		ClearImportCommand = new RelayCommand(ClearImportedSource, () => !IsBusy && !string.IsNullOrWhiteSpace(SourceFolder));
		BrowseOutputCommand = new RelayCommand(delegate
		{
			BrowseForFolder(delegate(string v)
			{
				OutputFolder = v;
			}, OutputFolder, showNewFolderButton: true);
		}, () => !IsBusy);
		BrowseTempCommand = new RelayCommand(delegate
		{
			BrowseForFolder(delegate(string v)
			{
				TemporaryDirectory = v;
			}, TemporaryDirectory, showNewFolderButton: true);
		}, () => !IsBusy);
		BrowsePublishingToolsCommand = new RelayCommand(BrowsePublishingToolsLibrary, () => !IsBusy);
		ImportPackageCommand = new RelayCommand(ImportPackage, () => !IsBusy);
		ImportConversionImageCommand = new RelayCommand(ImportConversionImage, () => !IsBusy);
		BrowseConversionOutputCommand = new RelayCommand(delegate
		{
			BrowseForFolder(delegate(string v)
			{
				ConversionOutputFolder = v;
			}, ConversionOutputFolder, showNewFolderButton: true);
		}, () => !IsBusy);
		BrowseConversionWorkCommand = new RelayCommand(delegate
		{
			BrowseForFolder(delegate(string v)
			{
				ConversionWorkFolder = v;
			}, ConversionWorkFolder, showNewFolderButton: true);
		}, () => !IsBusy);
		ExtractPackageCommand = new RelayCommand(async delegate
		{
			await ExtractPackageAsync();
		}, () => !IsBusy);
		BrowseExtractOutputCommand = new RelayCommand(delegate
		{
			BrowseForFolder(delegate(string v)
			{
				ExtractOutputFolder = v;
			}, ExtractOutputFolder, showNewFolderButton: true);
		}, () => !IsBusy);
		BuildCommand = new RelayCommand(async delegate
		{
			await BuildAsync();
		}, () => !IsBusy);
		ConvertToPkgCommand = new RelayCommand(async delegate
		{
			await ConvertToPkgAsync();
		}, () => !IsBusy);
		CancelCommand = new RelayCommand(CancelBuild, () => IsBuilding);
		OpenOutputCommand = new RelayCommand(OpenOutputFolder, () => !string.IsNullOrWhiteSpace(lastOutputPath) || Directory.Exists(OutputFolder));
		ClearLogCommand = new RelayCommand(delegate
		{
			logBuilder.Clear();
			LogText = "";
		}, () => !IsBusy && !string.IsNullOrWhiteSpace(LogText));
	}

	private static string SafeExtractTitleId(string? contentId)
	{
		if (string.IsNullOrWhiteSpace(contentId) || contentId.Length < 16)
		{
			return "-";
		}
		string text = contentId.Substring(7, 9).ToUpperInvariant();
		if (!string.IsNullOrWhiteSpace(text))
		{
			return text;
		}
		return "-";
	}

	public void RefreshSourceContext()
	{
		if (!string.IsNullOrWhiteSpace(SourceFolder) && File.Exists(SourceFolder))
		{
			PlayGoStatus = T("PlayGoAutomatic", PlayGoChunkCount);
			if (!IsSupportedConversionImage(SourceFolder))
			{
				MetadataStatus = T("UnsupportedBuildInput");
			}
			else
			{
				MetadataStatus = T("ImageMetadataPrompt");
			}
			CoverImage = null;
			BackgroundImage = null;
			PreviewVersion = "-";
		}
		else if (string.IsNullOrWhiteSpace(SourceFolder) || !Directory.Exists(SourceFolder))
		{
			MetadataStatus = T("ImportPrompt");
			PlayGoStatus = T("PlayGoAutomatic", PlayGoChunkCount);
			CoverImage = null;
			BackgroundImage = null;
			PreviewVersion = "-";
		}
		else
		{
			RefreshPlayGo();
			SourceMetadata sourceMetadata = metadataReader.Read(SourceFolder);
			ApplySourceMetadata(sourceMetadata, T("MetadataLoaded"));
			AppendLog(T("FolderImported", SourceFolder));
			AppendAmprLz4Log(sourceMetadata.AmprLz4);
		}
	}

	public async Task RefreshSourceContextAsync()
	{
		if (!string.IsNullOrWhiteSpace(SourceFolder) && File.Exists(SourceFolder))
		{
			await RefreshImageSourceContextAsync(SourceFolder);
		}
		else
		{
			RefreshSourceContext();
		}
	}

	private async Task RefreshImageSourceContextAsync(string imagePath)
	{
		PlayGoStatus = T("PlayGoAutomatic", PlayGoChunkCount);
		if (!IsSupportedConversionImage(imagePath))
		{
			MetadataStatus = T("UnsupportedBuildInput");
			CoverImage = null;
			BackgroundImage = null;
			return;
		}
		IsReadingSource = true;
		ResetLogProgress();
		StatusMessage = T("ReadingMetadata");
		MetadataStatus = T("ReadingMetadata");
		ProgressText = T("ReadingMetadata");
		CoverImage = null;
		BackgroundImage = null;
		try
		{
			SourceMetadata sourceMetadata = await Task.Run(() => imagePreviewMetadataReader.Read(imagePath));
			if (string.Equals(SourceFolder, imagePath, StringComparison.OrdinalIgnoreCase))
			{
				ApplySourceMetadata(sourceMetadata, T("ConversionReady", Path.GetExtension(imagePath).TrimStart('.').ToUpperInvariant()));
				if (sourceMetadata.Error != null)
				{
					ShowToast(T("PackageReadErrorTitle"), sourceMetadata.Error, isError: true);
				}
			}
		}
		catch (Exception ex)
		{
			MetadataStatus = ex.Message;
			ShowToast(T("PackageReadErrorTitle"), ex.Message, isError: true);
		}
		finally
		{
			if (StatusMessage == T("ReadingMetadata"))
			{
				StatusMessage = T("Ready");
			}
			IsReadingSource = false;
			ProgressText = "";
		}
	}

	private void ApplySourceMetadata(SourceMetadata metadata, string loadedStatus)
	{
		if (metadata.Error != null)
		{
			MetadataStatus = T("ParamReadError", metadata.Error);
			PreviewVersion = "-";
			return;
		}
		if (!metadata.ParamJsonExists)
		{
			MetadataStatus = FormatMetadataStatus(metadata.AmprLz4, T("ParamMissing"));
			CoverImage = LoadImage(Path.Combine(SourceFolder, "sce_sys", "icon0.png"));
			BackgroundImage = LoadImage(Path.Combine(SourceFolder, "sce_sys", "pic0.png"));
			PreviewVersion = "-";
			return;
		}
		if (!string.IsNullOrWhiteSpace(metadata.ContentId))
		{
			ContentId = metadata.ContentId;
		}
		if (!string.IsNullOrWhiteSpace(metadata.TitleId))
		{
			TitleId = metadata.TitleId;
		}
		if (!string.IsNullOrWhiteSpace(metadata.Title))
		{
			Title = metadata.Title;
		}
		if (!string.IsNullOrWhiteSpace(metadata.Version))
		{
			Version = metadata.Version;
		}
		PreviewVersion = metadata.Version ?? "-";
		Region = metadata.Region;
		CoverImage = LoadImage(metadata.CoverPath);
		BackgroundImage = LoadImage(metadata.BackgroundPath);
		AmprLz4Info? amprLz = metadata.AmprLz4;
		if ((object)amprLz != null && amprLz.Detected)
		{
			PackageTypeText = (SelectedPackageMode?.Text ?? PackageTypeText) + " + AMPR/LZ4";
		}
		MetadataStatus = FormatMetadataStatus(metadata.AmprLz4, loadedStatus);
	}

	private string FormatMetadataStatus(AmprLz4Info? info, string fallback)
	{
		if ((object)info == null || !info.Detected)
		{
			return fallback;
		}
		string text = FormatAmprLz4Summary(info);
		string text2 = FormatAmprLz4Problem(info);
		if (!string.IsNullOrWhiteSpace(text2))
		{
			return T("Lz4MetadataWarning", text, text2);
		}
		return T("Lz4MetadataLoaded", text);
	}

	private string FormatAmprLz4Summary(AmprLz4Info info)
	{
		return T("Lz4Summary", info.PackedFileCount.ToString("N0", CultureInfo.CurrentCulture), info.VolumeCount.ToString("N0", CultureInfo.CurrentCulture), StoragePreflightService.FormatBytes(info.VolumeBytes), info.Lz4ChunkCount.ToString("N0", CultureInfo.CurrentCulture));
	}

	private string FormatAmprLz4Problem(AmprLz4Info info)
	{
		List<string> list = new List<string>();
		if (!string.IsNullOrWhiteSpace(info.Error))
		{
			list.Add(info.Error);
		}
		if (info.MissingVolumes.Count > 0)
		{
			list.Add(T("Lz4MissingVolumes", string.Join(", ", info.MissingVolumes.Take(3))));
		}
		if (!info.EmulatorIndexExists)
		{
			list.Add("ampr_emu.index");
		}
		if (!info.RuntimeLibraryExists)
		{
			list.Add("fakelib/libSceAmpr.sprx");
		}
		list.AddRange(info.Warnings);
		return string.Join("; ", list);
	}

	private void AppendAmprLz4Log(AmprLz4Info? info)
	{
		if ((object)info != null && info.Detected)
		{
			AppendLog(T("Lz4BuildLog", FormatAmprLz4Summary(info)));
			string text = FormatAmprLz4Problem(info);
			if (!info.IsComplete && !string.IsNullOrWhiteSpace(text))
			{
				AppendLog(T("WarningLog", T("Lz4Incomplete", text)));
			}
			else if (info.HasWarnings && !string.IsNullOrWhiteSpace(text))
			{
				AppendLog(T("WarningLog", text));
			}
		}
	}

	public void RefreshPlayGo()
	{
		if (string.IsNullOrWhiteSpace(SourceFolder) || !Directory.Exists(SourceFolder))
		{
			PlayGoStatus = T("PlayGoAutomatic", PlayGoChunkCount);
		}
		else
		{
			PlayGoStatus = playGoStatusService.Read(SourceFolder).Message(PlayGoChunkCount);
		}
	}

	private void ImportFolder()
	{
		BrowseForFolder(delegate(string path)
		{
			SourceFolder = path;
			if (string.IsNullOrWhiteSpace(OutputFolder))
			{
				string text = Path.TrimEndingDirectorySeparator(Path.GetFullPath(path));
				string path2 = Directory.GetParent(text)?.FullName ?? text;
				OutputFolder = Path.Combine(path2, Path.GetFileName(text) + "-pkg");
			}
			RefreshSourceContext();
		}, SourceFolder, showNewFolderButton: false);
	}

	private void ClearImportedSource()
	{
		SourceFolder = "";
		Title = "";
		TitleId = "-";
		ContentId = "";
		Region = "-";
		PackageTypeText = "-";
		PreviewVersion = "-";
		MetadataStatus = T("ImportPrompt");
		PlayGoStatus = T("PlayGoAutomatic", PlayGoChunkCount);
		CoverImage = null;
		BackgroundImage = null;
		ResultSummary = T("NoPackage");
		StatusMessage = T("Ready");
		AppendLog(T("ImportCleared"));
	}

	private async Task ImportBuildImageAsync()
	{
		OpenFileDialog dialog = new OpenFileDialog
		{
			Title = T("BuildInputDialogTitle"),
			Filter = "Fontes PS5 (*.exfat;*.ffpkg;*.ffpfs;*.ffpfsc;*.index)|*.exfat;*.ffpkg;*.ffpfs;*.ffpfsc;*.index|Todos os arquivos (*.*)|*.*",
			CheckFileExists = true,
			Multiselect = false
		};
		try
		{
			string text = (File.Exists(SourceFolder) ? Path.GetDirectoryName(SourceFolder) : (Directory.Exists(SourceFolder) ? SourceFolder : null));
			if (!string.IsNullOrWhiteSpace(text) && Directory.Exists(text))
			{
				dialog.InitialDirectory = text;
			}
			if (dialog.ShowDialog() != DialogResult.OK)
			{
				return;
			}
			if (IsSupportedAmprLz4Index(dialog.FileName))
			{
				SourceFolder = Path.GetDirectoryName(dialog.FileName) ?? "";
				if (string.IsNullOrWhiteSpace(OutputFolder))
				{
					string text2 = Path.TrimEndingDirectorySeparator(Path.GetFullPath(SourceFolder));
					string path = Directory.GetParent(text2)?.FullName ?? text2;
					OutputFolder = Path.Combine(path, Path.GetFileName(text2) + "-pkg");
				}
				RefreshSourceContext();
				AppendLog(T("Lz4IndexImported", dialog.FileName));
			}
			else
			{
				SourceFolder = dialog.FileName;
				if (string.IsNullOrWhiteSpace(OutputFolder))
				{
					string path2 = Path.GetDirectoryName(dialog.FileName) ?? Environment.GetFolderPath(Environment.SpecialFolder.DesktopDirectory);
					OutputFolder = Path.Combine(path2, Path.GetFileNameWithoutExtension(dialog.FileName) + "-pkg");
				}
				await RefreshSourceContextAsync();
				AppendLog(T("ConversionInputLog", SourceFolder));
			}
		}
		finally
		{
			((IDisposable)(object)dialog)?.Dispose();
		}
	}

	public void ReadPackageContext()
	{
		if (string.IsNullOrWhiteSpace(PackagePath))
		{
			ResetPackageReadState();
			return;
		}
		try
		{
			PackageReadResult packageReadResult = packageMetadataReader.Read(PackagePath);
			PackagePath = packageReadResult.PackagePath;
			ReadTitle = packageReadResult.Title;
			ReadContentId = packageReadResult.ContentId;
			ReadTitleId = packageReadResult.TitleId;
			ReadRegion = packageReadResult.Region;
			ReadVersion = packageReadResult.Version;
			ReadContentVersion = packageReadResult.ContentVersion;
			ReadMasterVersion = packageReadResult.MasterVersion;
			ReadPackageTypeText = packageReadResult.PackageType;
			ReadPackageKind = packageReadResult.PackageKind;
			ReadConceptId = packageReadResult.ConceptId;
			ReadApplicationDrmType = packageReadResult.ApplicationDrmType;
			ReadApplicationCategoryType = packageReadResult.ApplicationCategoryType;
			ReadRequiredSystemSoftwareVersion = packageReadResult.RequiredSystemSoftwareVersion;
			ReadSdkVersion = packageReadResult.SdkVersion;
			ReadFileSize = packageReadResult.FileSize;
			ReadEntrySummary = packageReadResult.EntrySummary;
			ReadCoverImage = LoadImage(packageReadResult.CoverImage);
			ReadBackgroundImage = LoadImage(packageReadResult.BackgroundImage);
			ReadStatus = T("PackageReadLoaded");
		}
		catch (Exception ex)
		{
			ResetPackageReadState();
			ReadStatus = ex.Message;
			ShowToast(T("PackageReadErrorTitle"), ex.Message, isError: true);
		}
	}

	private void ImportPackage()
	{
		OpenFileDialog openFileDialog = new OpenFileDialog
		{
			Title = T("PackageDialogTitle"),
			Filter = "PKG (*.pkg)|*.pkg|Todos os arquivos (*.*)|*.*",
			CheckFileExists = true,
			Multiselect = false
		};
		try
		{
			string text = (File.Exists(PackagePath) ? Path.GetDirectoryName(PackagePath) : null);
			if (!string.IsNullOrWhiteSpace(text) && Directory.Exists(text))
			{
				openFileDialog.InitialDirectory = text;
			}
			if (openFileDialog.ShowDialog() == DialogResult.OK)
			{
				PackagePath = openFileDialog.FileName;
				ReadPackageContext();
				if (string.IsNullOrWhiteSpace(ExtractOutputFolder))
				{
					string path = Path.GetDirectoryName(openFileDialog.FileName) ?? Environment.GetFolderPath(Environment.SpecialFolder.DesktopDirectory);
					ExtractOutputFolder = Path.Combine(path, Path.GetFileNameWithoutExtension(openFileDialog.FileName) + "_extracted");
				}
			}
		}
		finally
		{
			((IDisposable)(object)openFileDialog)?.Dispose();
		}
	}

	private async Task ExtractPackageAsync()
	{
		if (string.IsNullOrWhiteSpace(PackagePath) || !File.Exists(PackagePath))
		{
			ShowToast(T("ToastValidationTitle"), "Selecione um PKG primeiro.", isError: true);
			return;
		}
		if (string.IsNullOrWhiteSpace(ExtractOutputFolder))
		{
			string path = Path.GetDirectoryName(PackagePath) ?? Environment.GetFolderPath(Environment.SpecialFolder.DesktopDirectory);
			ExtractOutputFolder = Path.Combine(path, Path.GetFileNameWithoutExtension(PackagePath) + "_extracted");
		}
		buildCancellation?.Dispose();
		buildCancellation = new CancellationTokenSource();
		CancellationToken token = buildCancellation.Token;
		IsExtractingPackage = true;
		ReadExtractStatus = "Extraindo...";
		ReadExtractResult = "";
		logBuilder.Clear();
		LogText = "";
		try
		{
			string text = Passcode;
			Progress<string> progress = new Progress<string>(delegate(string msg)
			{
				AppendLog(msg);
				ReadExtractStatus = msg;
			});
			AppendLog("Extraindo PKG: " + PackagePath);
			AppendLog("Passcode: " + (string.IsNullOrWhiteSpace(text) ? "(vazio)" : text));
			AppendLog("Destino: " + ExtractOutputFolder);
			PackageExtractionResult packageExtractionResult = await packageExtractorService.ExtractAsync(PackagePath, ExtractOutputFolder, text, extractInnerFiles: true, extractOuterFiles: false, extractCntEntries: true, includeEncryptedEntries: true, progress, token);
			if (packageExtractionResult.Success)
			{
				List<string> list = new List<string>();
				if (packageExtractionResult.CntEntryCount > 0)
				{
					list.Add($"{packageExtractionResult.CntEntryCount} entrada(s) CNT");
				}
				if (packageExtractionResult.InnerFileCount > 0)
				{
					list.Add($"{packageExtractionResult.InnerFileCount} arquivo(s) do jogo");
				}
				ReadExtractResult = string.Join(", ", list);
				ReadExtractStatus = "Extração concluída com sucesso!";
				AppendLog("Extração concluída: " + ReadExtractResult);
				ShowToast(T("ToastSuccessTitle"), "PKG extraído para: " + ExtractOutputFolder, isError: false);
			}
			else
			{
				ReadExtractResult = "Erro: " + (packageExtractionResult.Error ?? "desconhecido");
				ReadExtractStatus = "Falha na extração";
				AppendLog("Falha: " + packageExtractionResult.Error);
				ShowToast(T("ToastErrorTitle"), packageExtractionResult.Error ?? "Erro desconhecido", isError: true);
			}
		}
		catch (OperationCanceledException)
		{
			ReadExtractStatus = "Cancelado";
			AppendLog("Extração cancelada.");
		}
		catch (Exception ex2)
		{
			ReadExtractResult = "Erro: " + ex2.Message;
			ReadExtractStatus = "Falha na extração";
			AppendLog("Erro: " + ex2.ToString());
			ShowToast(T("ToastErrorTitle"), ex2.Message, isError: true);
		}
		finally
		{
			IsExtractingPackage = false;
			buildCancellation?.Dispose();
			buildCancellation = null;
		}
	}

	private void ImportConversionImage()
	{
		OpenFileDialog openFileDialog = new OpenFileDialog
		{
			Title = T("ConversionDialogTitle"),
			Filter = "Imagens PS5 (*.exfat;*.ffpkg;*.ffpfs;*.ffpfsc)|*.exfat;*.ffpkg;*.ffpfs;*.ffpfsc|Todos os arquivos (*.*)|*.*",
			CheckFileExists = true,
			Multiselect = false
		};
		try
		{
			string text = (File.Exists(ConversionInputPath) ? Path.GetDirectoryName(ConversionInputPath) : null);
			if (!string.IsNullOrWhiteSpace(text) && Directory.Exists(text))
			{
				openFileDialog.InitialDirectory = text;
			}
			if (openFileDialog.ShowDialog() == DialogResult.OK)
			{
				ConversionInputPath = openFileDialog.FileName;
				if (string.IsNullOrWhiteSpace(ConversionOutputFolder))
				{
					string path = Path.GetDirectoryName(openFileDialog.FileName) ?? Environment.GetFolderPath(Environment.SpecialFolder.DesktopDirectory);
					ConversionOutputFolder = Path.Combine(path, Path.GetFileNameWithoutExtension(openFileDialog.FileName) + "-pkg");
				}
				ConversionStatus = T("ConversionReady", Path.GetExtension(openFileDialog.FileName).TrimStart('.').ToUpperInvariant());
			}
		}
		finally
		{
			((IDisposable)(object)openFileDialog)?.Dispose();
		}
	}

	private async Task ConvertToPkgAsync()
	{
		if (string.IsNullOrWhiteSpace(ConversionInputPath) || !File.Exists(ConversionInputPath))
		{
			ShowToast(T("ToastValidationTitle"), T("ConversionInputMissing"), isError: true);
			return;
		}
		if (string.IsNullOrWhiteSpace(ConversionOutputFolder))
		{
			string path = Path.GetDirectoryName(ConversionInputPath) ?? Environment.GetFolderPath(Environment.SpecialFolder.DesktopDirectory);
			ConversionOutputFolder = Path.Combine(path, Path.GetFileNameWithoutExtension(ConversionInputPath) + "-pkg");
		}
		buildCancellation?.Dispose();
		buildCancellation = new CancellationTokenSource();
		CancellationToken ct = buildCancellation.Token;
		IsBuilding = true;
		ResetLogProgress();
		StatusMessage = T("ConversionRunning");
		ResultSummary = T("GeneratingPackage");
		ConversionResultSummary = T("ConversionRunning");
		logBuilder.Clear();
		LogText = "";
		lastOutputPath = null;
		ProgressText = T("CheckingStorage");
		try
		{
			ConversionRequest request = new ConversionRequest
			{
				InputPath = ConversionInputPath,
				OutputFolder = ConversionOutputFolder,
				WorkFolder = ConversionWorkFolder,
				BuildRequest = CollectRequest()
			};
			request.BuildRequest.OutputFolder = ConversionOutputFolder;
			Progress<string> progress = new Progress<string>(ReportProgressMessage);
			if (!(await CheckImageBuildStorageAsync(ConversionInputPath, ConversionOutputFolder, ConversionWorkFolder, progress, ct)))
			{
				return;
			}
			StatusMessage = T("ConversionRunning");
			ConversionResultSummary = T("ConversionRunning");
			AppendLog(T("ConversionStarted"));
			AppendLog(T("ConversionInputLog", ConversionInputPath));
			AppendLog(T("OutputLog", ConversionOutputFolder));
			AppendLog(T("TempLog", ConversionWorkFolder));
			ConversionOutcome outcome = await conversionService.ConvertAsync(request, progress, ct);
			lastOutputPath = outcome.Build.OutputPath;
			foreach (string warning in outcome.Build.Warnings)
			{
				AppendLog(T("WarningLog", warning));
			}
			if (!string.IsNullOrWhiteSpace(outcome.Metadata.ContentId))
			{
				ContentId = outcome.Metadata.ContentId;
			}
			if (!string.IsNullOrWhiteSpace(outcome.Metadata.Title))
			{
				Title = outcome.Metadata.Title;
			}
			if (!string.IsNullOrWhiteSpace(outcome.Metadata.Version))
			{
				Version = outcome.Metadata.Version;
			}
			PreviewVersion = outcome.Metadata.Version ?? "-";
			if (!string.IsNullOrWhiteSpace(outcome.Metadata.Region))
			{
				Region = outcome.Metadata.Region;
			}
			MetadataStatus = T("ConversionSucceeded");
			BeginIndeterminateProgress(T("VerifyingOutput"));
			AppendLog(T("VerifyingOutput"));
			PackageVerification packageVerification = await outputVerifier.VerifyAsync(outcome.Build.OutputPath, request.BuildRequest.ImageMode, request.BuildRequest.CalculateFinalSha256, ct);
			AppendLog("Container: " + packageVerification.ContainerType);
			AppendLog(T("SizeLog", $"{packageVerification.Length:N0}"));
			AppendLog($"FIH signed byte: 0x{packageVerification.SignedByte:X2}");
			AppendLog($"Outer PFS mode: 0x{packageVerification.OuterMode:X4}");
			if (packageVerification.Sha256 != null)
			{
				AppendLog("SHA-256: " + packageVerification.Sha256);
			}
			CompleteLogProgress(T("BuildSucceeded"));
			StatusMessage = T("Done");
			ConversionStatus = T("ConversionSucceeded");
			ConversionResultSummary = ((packageVerification.Sha256 == null) ? Path.GetFileName(outcome.Build.OutputPath) : (Path.GetFileName(outcome.Build.OutputPath) + Environment.NewLine + "SHA-256: " + packageVerification.Sha256));
			ResultSummary = ConversionResultSummary;
			ShowToast(T("ToastSuccessTitle"), T("ToastSuccessMessage", Path.GetFileName(outcome.Build.OutputPath)), isError: false);
		}
		catch (OperationCanceledException) when (ct.IsCancellationRequested)
		{
			AppendLog(T("BuildCanceledLog"));
			StatusMessage = T("Canceled");
			ConversionStatus = T("BuildCanceled");
			ConversionResultSummary = T("BuildCanceled");
		}
		catch (Exception ex2)
		{
			AppendLog(T("ErrorLog", ex2));
			StatusMessage = T("Error");
			ConversionStatus = ex2.Message;
			ConversionResultSummary = ex2.Message;
			ShowToast(T("ToastErrorTitle"), ex2.Message, isError: true);
		}
		finally
		{
			IsBuilding = false;
			ProgressText = "";
			buildCancellation?.Dispose();
			buildCancellation = null;
		}
	}

	private async Task BuildFromImageAsync()
	{
		if (!File.Exists(SourceFolder))
		{
			ShowToast(T("ToastValidationTitle"), T("ConversionInputMissing"), isError: true);
			return;
		}
		if (string.IsNullOrWhiteSpace(OutputFolder))
		{
			string path = Path.GetDirectoryName(SourceFolder) ?? Environment.GetFolderPath(Environment.SpecialFolder.DesktopDirectory);
			OutputFolder = Path.Combine(path, Path.GetFileNameWithoutExtension(SourceFolder) + "-pkg");
		}
		buildCancellation?.Dispose();
		buildCancellation = new CancellationTokenSource();
		CancellationToken ct = buildCancellation.Token;
		IsBuilding = true;
		ResetLogProgress();
		StatusMessage = T("BuildRunning");
		ResultSummary = T("GeneratingPackage");
		logBuilder.Clear();
		LogText = "";
		lastOutputPath = null;
		ProgressText = T("CheckingStorage");
		try
		{
			ConversionRequest request = new ConversionRequest
			{
				InputPath = SourceFolder,
				OutputFolder = OutputFolder,
				WorkFolder = TemporaryDirectory,
				BuildRequest = CollectRequest()
			};
			request.BuildRequest.OutputFolder = OutputFolder;
			Progress<string> progress = new Progress<string>(ReportProgressMessage);
			if (!(await CheckImageBuildStorageAsync(SourceFolder, OutputFolder, TemporaryDirectory, progress, ct)))
			{
				return;
			}
			StatusMessage = T("BuildRunning");
			ResultSummary = T("GeneratingPackage");
			AppendLog(T("BuildStarted"));
			AppendLog(T("ConversionInputLog", SourceFolder));
			AppendLog(T("OutputLog", OutputFolder));
			AppendLog(T("TempLog", TemporaryDirectory));
			AppendLog(T("LibProspero26Log"));
			AppendLog(request.BuildRequest.CalculateFinalSha256 ? T("FinalSha256Enabled") : T("FinalSha256Disabled"));
			ConversionOutcome outcome = await conversionService.ConvertAsync(request, progress, ct);
			lastOutputPath = outcome.Build.OutputPath;
			foreach (string warning in outcome.Build.Warnings)
			{
				AppendLog(T("WarningLog", warning));
			}
			BeginIndeterminateProgress(T("VerifyingOutput"));
			AppendLog(T("VerifyingOutput"));
			PackageVerification packageVerification = await outputVerifier.VerifyAsync(outcome.Build.OutputPath, request.BuildRequest.ImageMode, request.BuildRequest.CalculateFinalSha256, ct);
			AppendLog("Container: " + packageVerification.ContainerType);
			AppendLog(T("SizeLog", $"{packageVerification.Length:N0}"));
			AppendLog($"FIH signed byte: 0x{packageVerification.SignedByte:X2}");
			AppendLog($"Outer PFS mode: 0x{packageVerification.OuterMode:X4}");
			if (packageVerification.Marker != null)
			{
				AppendLog(T("MarkerLog", packageVerification.Marker));
			}
			if (packageVerification.Sha256 != null)
			{
				AppendLog("SHA-256: " + packageVerification.Sha256);
			}
			MetadataStatus = T("ConversionSucceeded");
			AppendLog(T("BuildSucceeded"));
			CompleteLogProgress(T("BuildSucceeded"));
			StatusMessage = T("Done");
			ResultSummary = ((packageVerification.Sha256 == null) ? Path.GetFileName(outcome.Build.OutputPath) : (Path.GetFileName(outcome.Build.OutputPath) + Environment.NewLine + "SHA-256: " + packageVerification.Sha256));
			ShowToast(T("ToastSuccessTitle"), T("ToastSuccessMessage", Path.GetFileName(outcome.Build.OutputPath)), isError: false);
		}
		catch (OperationCanceledException) when (ct.IsCancellationRequested)
		{
			AppendLog(T("BuildCanceledLog"));
			StatusMessage = T("Canceled");
			ResultSummary = T("BuildCanceled");
		}
		catch (Exception ex2)
		{
			AppendLog(T("ErrorLog", ex2));
			StatusMessage = T("Error");
			ResultSummary = ex2.Message;
			ShowToast(T("ToastErrorTitle"), ex2.Message, isError: true);
		}
		finally
		{
			IsBuilding = false;
			ProgressText = "";
			buildCancellation?.Dispose();
			buildCancellation = null;
		}
	}

	private async Task BuildAsync()
	{
		if (IsSupportedConversionImage(SourceFolder))
		{
			await BuildFromImageAsync();
			return;
		}
		if (!string.IsNullOrWhiteSpace(SourceFolder) && File.Exists(SourceFolder))
		{
			ShowToast(T("ToastValidationTitle"), T("UnsupportedBuildInput"), isError: true);
			return;
		}
		BuildRequest request = CollectRequest();
		ValidationResult validationResult = validator.ValidateAndNormalize(request);
		if (!validationResult.Success || validationResult.Request == null)
		{
			ShowToast(T("ToastValidationTitle"), validationResult.Error ?? T("CheckFields"), isError: true);
			return;
		}
		buildCancellation?.Dispose();
		buildCancellation = new CancellationTokenSource();
		CancellationToken ct = buildCancellation.Token;
		BuildRequest normalized = validationResult.Request;
		IsBuilding = true;
		ResetLogProgress();
		StatusMessage = T("BuildRunning");
		ResultSummary = T("GeneratingPackage");
		logBuilder.Clear();
		LogText = "";
		lastOutputPath = null;
		ProgressText = T("CheckingStorage");
		bool buildSucceeded = false;
		string buildTemporaryDirectory = null;
		try
		{
			Progress<string> progress = new Progress<string>(ReportProgressMessage);
			if (!(await CheckFolderBuildStorageAsync(normalized, progress, ct)))
			{
				return;
			}
			buildTemporaryDirectory = (normalized.TemporaryDirectory = CreateBuildTemporaryDirectory(normalized.TemporaryDirectory));
			StatusMessage = T("BuildRunning");
			ResultSummary = T("GeneratingPackage");
			AppendLog(T("BuildStarted"));
			AppendLog(T("SourceLog", normalized.SourceFolder));
			AppendLog(T("OutputLog", normalized.OutputFolder));
			AppendLog(T("TempLog", normalized.TemporaryDirectory));
			AppendLog("Content ID: " + normalized.ContentId);
			AppendLog(T("LibProspero26Log"));
			AppendLog(normalized.CalculateFinalSha256 ? T("FinalSha256Enabled") : T("FinalSha256Disabled"));
			if (!ValidateAmprLz4SourceBeforeBuild(normalized.SourceFolder))
			{
				return;
			}
			BuildOutcome outcome = await buildService.BuildAsync(normalized, progress, ct);
			lastOutputPath = outcome.OutputPath;
			foreach (string warning in outcome.Warnings)
			{
				AppendLog(T("WarningLog", warning));
			}
			BeginIndeterminateProgress(T("VerifyingOutput"));
			AppendLog(T("VerifyingOutput"));
			PackageVerification packageVerification = await outputVerifier.VerifyAsync(outcome.OutputPath, normalized.ImageMode, normalized.CalculateFinalSha256, ct);
			AppendLog("Container: " + packageVerification.ContainerType);
			AppendLog(T("SizeLog", $"{packageVerification.Length:N0}"));
			AppendLog($"FIH signed byte: 0x{packageVerification.SignedByte:X2}");
			AppendLog($"Outer PFS mode: 0x{packageVerification.OuterMode:X4}");
			if (packageVerification.Marker != null)
			{
				AppendLog(T("MarkerLog", packageVerification.Marker));
			}
			if (packageVerification.Sha256 != null)
			{
				AppendLog("SHA-256: " + packageVerification.Sha256);
			}
			AppendLog(T("BuildSucceeded"));
			CompleteLogProgress(T("BuildSucceeded"));
			StatusMessage = T("Done");
			ResultSummary = ((packageVerification.Sha256 == null) ? Path.GetFileName(outcome.OutputPath) : (Path.GetFileName(outcome.OutputPath) + Environment.NewLine + "SHA-256: " + packageVerification.Sha256));
			ShowToast(T("ToastSuccessTitle"), T("ToastSuccessMessage", Path.GetFileName(outcome.OutputPath)), isError: false);
			buildSucceeded = true;
		}
		catch (OperationCanceledException) when (ct.IsCancellationRequested)
		{
			AppendLog(T("BuildCanceledLog"));
			StatusMessage = T("Canceled");
			ResultSummary = T("BuildCanceled");
		}
		catch (Exception ex2)
		{
			AppendLog(T("ErrorLog", ex2));
			StatusMessage = T("Error");
			ResultSummary = ex2.Message;
			ShowToast(T("ToastErrorTitle"), ex2.Message, isError: true);
		}
		finally
		{
			if (buildSucceeded || ct.IsCancellationRequested)
			{
				DeleteBuildTemporaryDirectory(buildTemporaryDirectory);
			}
			IsBuilding = false;
			ProgressText = "";
			buildCancellation?.Dispose();
			buildCancellation = null;
		}
	}

	private bool ValidateAmprLz4SourceBeforeBuild(string sourceFolder)
	{
		AmprLz4Info amprLz4Info = amprLz4Inspector.Inspect(sourceFolder);
		if ((object)amprLz4Info == null || !amprLz4Info.Detected)
		{
			return true;
		}
		AppendAmprLz4Log(amprLz4Info);
		if (string.IsNullOrWhiteSpace(amprLz4Info.Error) && amprLz4Info.MissingVolumes.Count == 0)
		{
			return true;
		}
		string text = FormatAmprLz4Problem(amprLz4Info);
		AppendLog(T("ErrorLog", T("Lz4Incomplete", text)));
		ShowToast(T("ToastValidationTitle"), T("Lz4Incomplete", text), isError: true);
		StatusMessage = T("Error");
		ResultSummary = T("Lz4Incomplete", text);
		return false;
	}

	private BuildRequest CollectRequest()
	{
		return new BuildRequest
		{
			SourceFolder = SourceFolder,
			OutputFolder = OutputFolder,
			TemporaryDirectory = TemporaryDirectory,
			ContentId = ContentId,
			Title = Title,
			Version = Version,
			Passcode = Passcode,
			PackageMode = (SelectedPackageMode?.Value ?? PackageBuildMode.Application),
			ImageMode = (SelectedImageMode?.Value ?? PublisherImageMode.PlaintextNoAuth),
			KrakenBackend = (SelectedKrakenBackend?.Value ?? KrakenBackendMode.BuiltIn),
			PublishingToolsLibraryPath = PublishingToolsLibraryPath,
			OverrideSdkVersion = OverrideSdkVersion,
			SdkVersionMajor = (SelectedSdkVersion?.Value ?? 9),
			KrakenCompressionLevel = KrakenCompressionLevel,
			KrakenMaxDegreeOfParallelism = KrakenMaxDegreeOfParallelism,
			PlayGoChunkCount = PlayGoChunkCount,
			DeterministicBuild = DeterministicBuild,
			CalculateFinalSha256 = CalculateFinalSha256
		};
	}

	private void CancelBuild()
	{
		StatusMessage = T("Canceling");
		AppendLog(T("CancelRequested"));
		buildCancellation?.Cancel();
	}

	private void OpenOutputFolder()
	{
		string text = ((lastOutputPath == null) ? OutputFolder : Path.GetDirectoryName(lastOutputPath));
		if (text != null && Directory.Exists(text))
		{
			Process.Start(new ProcessStartInfo(text)
			{
				UseShellExecute = true
			});
		}
	}

	private void BrowseForFolder(Action<string> selected, string currentPath, bool showNewFolderButton)
	{
		FolderBrowserDialog folderBrowserDialog = new FolderBrowserDialog
		{
			UseDescriptionForTitle = true,
			ShowNewFolderButton = showNewFolderButton
		};
		try
		{
			if (Directory.Exists(currentPath))
			{
				folderBrowserDialog.InitialDirectory = currentPath;
			}
			if (folderBrowserDialog.ShowDialog() == DialogResult.OK)
			{
				selected(folderBrowserDialog.SelectedPath);
			}
		}
		finally
		{
			((IDisposable)(object)folderBrowserDialog)?.Dispose();
		}
	}

	private void BrowsePublishingToolsLibrary()
	{
		OpenFileDialog openFileDialog = new OpenFileDialog
		{
			Title = T("PublishingToolsDialogTitle"),
			Filter = "libScePubTools.dll|libScePubTools.dll|DLL (*.dll)|*.dll|Todos os arquivos (*.*)|*.*",
			CheckFileExists = true,
			Multiselect = false
		};
		try
		{
			string text = (File.Exists(PublishingToolsLibraryPath) ? Path.GetDirectoryName(PublishingToolsLibraryPath) : AppContext.BaseDirectory);
			if (!string.IsNullOrWhiteSpace(text) && Directory.Exists(text))
			{
				openFileDialog.InitialDirectory = text;
			}
			if (openFileDialog.ShowDialog() == DialogResult.OK)
			{
				PublishingToolsLibraryPath = openFileDialog.FileName;
			}
		}
		finally
		{
			((IDisposable)(object)openFileDialog)?.Dispose();
		}
	}

	private static BitmapImage? LoadImage(string? path)
	{
		if (string.IsNullOrWhiteSpace(path) || !File.Exists(path))
		{
			return null;
		}
		try
		{
			using FileStream streamSource = File.OpenRead(path);
			BitmapImage bitmapImage = new BitmapImage();
			bitmapImage.BeginInit();
			bitmapImage.CacheOption = BitmapCacheOption.OnLoad;
			bitmapImage.StreamSource = streamSource;
			bitmapImage.EndInit();
			bitmapImage.Freeze();
			return bitmapImage;
		}
		catch
		{
			return null;
		}
	}

	private static BitmapImage? LoadImage(byte[]? data)
	{
		if (data == null || data.Length == 0)
		{
			return null;
		}
		try
		{
			using MemoryStream streamSource = new MemoryStream(data);
			BitmapImage bitmapImage = new BitmapImage();
			bitmapImage.BeginInit();
			bitmapImage.CacheOption = BitmapCacheOption.OnLoad;
			bitmapImage.StreamSource = streamSource;
			bitmapImage.EndInit();
			bitmapImage.Freeze();
			return bitmapImage;
		}
		catch
		{
			return null;
		}
	}

	private static bool IsSupportedConversionImage(string path)
	{
		if (string.IsNullOrWhiteSpace(path) || !File.Exists(path))
		{
			return false;
		}
		switch (Path.GetExtension(path).ToLowerInvariant())
		{
		case ".exfat":
		case ".ffpkg":
		case ".ffpfs":
		case ".ffpfsc":
			return true;
		default:
			return false;
		}
	}

	private static bool IsSupportedAmprLz4Index(string path)
	{
		if (!string.IsNullOrWhiteSpace(path) && File.Exists(path) && Path.GetFileName(path).Equals("ampr_assets.index", StringComparison.OrdinalIgnoreCase))
		{
			return AmprLz4PackInspector.LooksLikeManifest(path);
		}
		return false;
	}

	private static string DetectDefaultPublishingToolsLibraryPath()
	{
		string text = Path.Combine(AppContext.BaseDirectory, "libScePubTools.dll");
		if (File.Exists(text))
		{
			return text;
		}
		try
		{
			return EmbeddedResourceExtractor.ExtractLibScePubTools();
		}
		catch
		{
			return "";
		}
	}

	private void AppendLog(string message)
	{
		logBuilder.Append('[').Append(DateTime.Now.ToString("HH:mm:ss")).Append("] ")
			.Append(message)
			.AppendLine();
		LogText = logBuilder.ToString();
	}

	private void ReportProgressMessage(string message)
	{
		ProgressText = CompactProgressText(message);
		UpdateLogProgress(message);
		AppendLog(message);
	}

	private void ResetLogProgress()
	{
		hasLogProgressValue = false;
		currentBuildProgressStage = 0;
		currentBuildProgressStageTotal = 0;
		LogProgressValue = 0.0;
		OnPropertyChanged("LogProgressPercentText");
		OnPropertyChanged("IsLogProgressIndeterminate");
	}

	private void BeginIndeterminateProgress(string message)
	{
		ProgressText = CompactProgressText(message);
		if (!hasLogProgressValue)
		{
			LogProgressValue = 0.0;
		}
		OnPropertyChanged("LogProgressPercentText");
		OnPropertyChanged("IsLogProgressIndeterminate");
	}

	private void CompleteLogProgress(string message)
	{
		ProgressText = CompactProgressText(message);
		SetOverallProgress(100.0);
	}

	private void UpdateLogProgress(string message)
	{
		int stage;
		int total;
		bool flag = TryExtractBuildStage(message, out stage, out total);
		if (flag)
		{
			currentBuildProgressStage = stage;
			currentBuildProgressStageTotal = total;
			int completedStages = (IsStageCompletionMessage(message) ? stage : (stage - 1));
			SetOverallProgress(MapBuildStageBoundary(completedStages, total));
		}
		if (TryExtractProgressPercent(message, out var percent))
		{
			if (TryMapPercentProgress(message, percent, out var overallProgress))
			{
				SetOverallProgress(overallProgress);
			}
		}
		else if (!flag && ShouldResetLogProgressForStage(message))
		{
			BeginIndeterminateProgress(message);
		}
	}

	private void SetOverallProgress(double value)
	{
		double num = Math.Clamp(value, 0.0, 100.0);
		if (IsBusy && num < LogProgressValue)
		{
			num = LogProgressValue;
		}
		hasLogProgressValue = true;
		LogProgressValue = num;
		OnPropertyChanged("LogProgressPercentText");
		OnPropertyChanged("IsLogProgressIndeterminate");
	}

	private bool TryMapPercentProgress(string message, double stagePercent, out double overallProgress)
	{
		overallProgress = 0.0;
		if (TryGetExplicitProgressRange(NormalizeProgressMessage(message), out (double, double) range))
		{
			overallProgress = MapToRange(stagePercent, range);
			return true;
		}
		if (currentBuildProgressStage > 0 && currentBuildProgressStageTotal > 0)
		{
			overallProgress = MapToCurrentBuildStageProgress(stagePercent);
			return true;
		}
		return false;
	}

	private static bool TryGetExplicitProgressRange(string message, out (double Start, double End) range)
	{
		if (ContainsAny(message, "verifying", "verificando arquivo", "sha 256", "comparing source", "validando", "comparando origem"))
		{
			range = (Start: 92.0, End: 99.0);
			return true;
		}
		if (ContainsAny(message, "finalizando", "finalize", "cnt em imagem", "[finalize]"))
		{
			range = (Start: 85.0, End: 92.0);
			return true;
		}
		if (ContainsAny(message, "verificando espaço", "checking storage", "espaço em disco", "disk space"))
		{
			range = (Start: 0.0, End: 5.0);
			return true;
		}
		if (ContainsAny(message, "extraindo", "extracting", "extração", "extraction", "cache temporário", "cacheando", "montagem virtual", "raiz virtual", "osfmount", "preparando extração", "pasta importada"))
		{
			range = (Start: 5.0, End: 25.0);
			return true;
		}
		range = default((double, double));
		return false;
	}

	private static double MapToRange(double percent, (double Start, double End) range)
	{
		return Math.Clamp(range.Start + (range.End - range.Start) * percent / 100.0, 0.0, 99.0);
	}

	private double MapToCurrentBuildStageProgress(double stagePercent)
	{
		double num = MapBuildStageBoundary(currentBuildProgressStage - 1, currentBuildProgressStageTotal);
		double num2 = MapBuildStageBoundary(currentBuildProgressStage, currentBuildProgressStageTotal);
		return Math.Clamp(num + (num2 - num) * stagePercent / 100.0, 0.0, 99.0);
	}

	private static double MapBuildStageBoundary(int completedStages, int totalStages)
	{
		if (totalStages <= 0)
		{
			return 25.0;
		}
		return Math.Clamp(25.0 + 60.0 * (double)Math.Clamp(completedStages, 0, totalStages) / (double)totalStages, 25.0, 85.0);
	}

	private static bool ContainsAny(string value, params string[] fragments)
	{
		return fragments.Any((string fragment) => value.Contains(fragment, StringComparison.OrdinalIgnoreCase));
	}

	private static string NormalizeProgressMessage(string message)
	{
		return (message ?? string.Empty).Replace('_', ' ').Replace('-', ' ').Trim()
			.ToLowerInvariant();
	}

	private static bool TryExtractProgressPercent(string message, out double percent)
	{
		percent = 0.0;
		if (string.IsNullOrWhiteSpace(message))
		{
			return false;
		}
		MatchCollection matchCollection = Regex.Matches(message, "(?<value>\\d{1,3}(?:[\\.,]\\d+)?)\\s*%");
		if (matchCollection.Count == 0)
		{
			return false;
		}
		if (!double.TryParse(matchCollection[matchCollection.Count - 1].Groups["value"].Value.Replace(',', '.'), NumberStyles.AllowDecimalPoint, CultureInfo.InvariantCulture, out percent))
		{
			return false;
		}
		percent = Math.Clamp(percent, 0.0, 100.0);
		return true;
	}

	private static bool TryExtractBuildStage(string message, out int stage, out int total)
	{
		stage = 0;
		total = 0;
		if (string.IsNullOrWhiteSpace(message))
		{
			return false;
		}
		Match match = Regex.Match(message, "\\[stage\\s+(?<stage>\\d+)\\/(?<total>\\d+)\\]", RegexOptions.IgnoreCase);
		if (match.Success && int.TryParse(match.Groups["stage"].Value, NumberStyles.Integer, CultureInfo.InvariantCulture, out stage) && int.TryParse(match.Groups["total"].Value, NumberStyles.Integer, CultureInfo.InvariantCulture, out total) && stage > 0)
		{
			return total > 0;
		}
		return false;
	}

	private static bool IsStageCompletionMessage(string message)
	{
		return ContainsAny(message, "complete:", "complete.", "concluída", "concluido", "concluído", "inputs ready");
	}

	private static bool ShouldResetLogProgressForStage(string message)
	{
		if (string.IsNullOrWhiteSpace(message))
		{
			return false;
		}
		if (!message.StartsWith("Build iniciada", StringComparison.OrdinalIgnoreCase) && !message.StartsWith("Conversão iniciada", StringComparison.OrdinalIgnoreCase) && !message.StartsWith("Extração iniciada", StringComparison.OrdinalIgnoreCase) && !message.StartsWith("Gerando PKG", StringComparison.OrdinalIgnoreCase) && !message.StartsWith("Preparing ", StringComparison.OrdinalIgnoreCase) && !message.StartsWith("Building ", StringComparison.OrdinalIgnoreCase) && !message.StartsWith("Verifying ", StringComparison.OrdinalIgnoreCase) && !message.StartsWith("Comparing ", StringComparison.OrdinalIgnoreCase) && !message.StartsWith("Finalizando ", StringComparison.OrdinalIgnoreCase))
		{
			return message.StartsWith("Verificando ", StringComparison.OrdinalIgnoreCase);
		}
		return true;
	}

	private static string CompactProgressText(string message)
	{
		if (string.IsNullOrWhiteSpace(message))
		{
			return "";
		}
		message = message.Replace(Environment.NewLine, " ").Trim();
		if (message.Length > 110)
		{
			return message.Substring(0, 107) + "...";
		}
		return message;
	}

	private async Task<bool> CheckFolderBuildStorageAsync(BuildRequest request, IProgress<string> progress, CancellationToken cancellationToken)
	{
		StatusMessage = T("CheckingStorage");
		ProgressText = T("CheckingStorage");
		return HandleStoragePreflightResult(await storagePreflightService.CheckFolderBuildAsync(request, BuildStoragePreflightText(), progress, cancellationToken));
	}

	private async Task<bool> CheckImageBuildStorageAsync(string inputPath, string outputFolder, string workFolder, IProgress<string> progress, CancellationToken cancellationToken)
	{
		StatusMessage = T("CheckingStorage");
		ProgressText = T("CheckingStorage");
		return HandleStoragePreflightResult(await storagePreflightService.CheckImageBuildAsync(inputPath, outputFolder, workFolder, BuildStoragePreflightText(), progress, cancellationToken));
	}

	private StoragePreflightText BuildStoragePreflightText()
	{
		return new StoragePreflightText(T("StorageCheckingBuild"), T("StorageCheckingExtraction"), T("StorageSourceSize"), T("StorageImageSize"), T("StorageOutputFolder"), T("StorageTemporaryFolder"), T("StorageCannotIdentifyDrive"), T("StorageCannotReadFreeSpace"), T("StorageDriveNotReady"), T("StorageRequirementDetail"), T("StorageVolumeInsufficient"), T("StorageInsufficientIntro"), T("StorageInsufficientHint"));
	}

	private bool HandleStoragePreflightResult(StoragePreflightResult result)
	{
		if (result.Success)
		{
			AppendLog(T("StorageCheckOk"));
			return true;
		}
		string text = result.Error ?? T("StorageCheckFailed");
		AppendLog(T("WarningLog", text));
		ShowToast(T("DiskSpaceTitle"), T("DiskSpaceToast"), isError: true);
		AlertDialog alertDialog = new AlertDialog(T("DiskSpaceTitle"), text);
		if (System.Windows.Application.Current?.MainWindow != null)
		{
			alertDialog.Owner = System.Windows.Application.Current.MainWindow;
		}
		alertDialog.ShowDialog();
		StatusMessage = T("Ready");
		ResultSummary = T("NoPackage");
		return false;
	}

	private static string CreateBuildTemporaryDirectory(string baseDirectory)
	{
		string text = Path.Combine(Path.GetFullPath(string.IsNullOrWhiteSpace(baseDirectory) ? Path.GetTempPath() : baseDirectory), "ps5-fpkg-builder-build");
		Directory.CreateDirectory(text);
		string text2 = Path.Combine(text, DateTime.Now.ToString("yyyyMMdd-HHmmss") + "-" + Guid.NewGuid().ToString("N").Substring(0, 8));
		Directory.CreateDirectory(text2);
		return text2;
	}

	private void DeleteBuildTemporaryDirectory(string? temporaryDirectory)
	{
		if (string.IsNullOrWhiteSpace(temporaryDirectory))
		{
			return;
		}
		try
		{
			string text = Path.TrimEndingDirectorySeparator(Path.GetFullPath(temporaryDirectory));
			if (!Path.GetFileName(Path.GetDirectoryName(text) ?? "").Equals("ps5-fpkg-builder-build", StringComparison.OrdinalIgnoreCase))
			{
				AppendLog(T("TempBuildFolderPreserved", text));
			}
			else if (Directory.Exists(text))
			{
				Directory.Delete(text, recursive: true);
				AppendLog(T("TempBuildFolderRemoved", text));
			}
		}
		catch (Exception ex)
		{
			AppendLog(T("TempBuildFolderCleanupWarning", ex.Message));
		}
	}

	private void ShowToast(string title, string message, bool isError)
	{
		ToastTitle = title;
		ToastMessage = message;
		IsToastError = isError;
		IsToastVisible = true;
		if (toastTimer == null)
		{
			toastTimer = new DispatcherTimer
			{
				Interval = TimeSpan.FromSeconds(3.4)
			};
			toastTimer.Tick += delegate
			{
				toastTimer.Stop();
				IsToastVisible = false;
			};
		}
		toastTimer.Stop();
		toastTimer.Start();
	}

	private bool SetField<T>(ref T field, T value, [CallerMemberName] string? propertyName = null)
	{
		if (EqualityComparer<T>.Default.Equals(field, value))
		{
			return false;
		}
		field = value;
		OnPropertyChanged(propertyName);
		return true;
	}

	private void OnPropertyChanged([CallerMemberName] string? propertyName = null)
	{
		this.PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(propertyName));
	}

	private void RaiseCommands()
	{
		ICommand[] array = new ICommand[17]
		{
			ImportFolderCommand, ImportBuildImageCommand, ClearImportCommand, BrowseOutputCommand, BrowseTempCommand, BrowsePublishingToolsCommand, ImportPackageCommand, ExtractPackageCommand, BrowseExtractOutputCommand, ImportConversionImageCommand,
			BrowseConversionOutputCommand, BrowseConversionWorkCommand, BuildCommand, ConvertToPkgCommand, CancelCommand, OpenOutputCommand, ClearLogCommand
		};
		for (int i = 0; i < array.Length; i++)
		{
			if (array[i] is RelayCommand relayCommand)
			{
				relayCommand.RaiseCanExecuteChanged();
			}
		}
	}

	private void RebuildOptionLabels(PackageBuildMode packageMode, PublisherImageMode imageMode, KrakenBackendMode krakenBackend)
	{
		PackageModes.Clear();
		PackageModes.Add(new ComboOption<PackageBuildMode>(T("PackageApplication"), PackageBuildMode.Application));
		PackageModes.Add(new ComboOption<PackageBuildMode>(T("PackageHomebrew"), PackageBuildMode.Homebrew));
		PackageModes.Add(new ComboOption<PackageBuildMode>(T("PackageAdditionalContent"), PackageBuildMode.AdditionalContentData));
		selectedPackageMode = PackageModes.First((ComboOption<PackageBuildMode> x) => x.Value == packageMode);
		OnPropertyChanged("SelectedPackageMode");
		PackageTypeText = selectedPackageMode.Text;
		ImageModes.Clear();
		ImageModes.Add(new ComboOption<PublisherImageMode>(T("ImagePlaintext"), PublisherImageMode.PlaintextNoAuth));
		ImageModes.Add(new ComboOption<PublisherImageMode>(T("ImageNative"), PublisherImageMode.Native));
		selectedImageMode = ImageModes.First((ComboOption<PublisherImageMode> x) => x.Value == imageMode);
		OnPropertyChanged("SelectedImageMode");
		KrakenBackendModes.Clear();
		KrakenBackendModes.Add(new ComboOption<KrakenBackendMode>(T("KrakenBackendPublishingToolsRequired"), KrakenBackendMode.PublishingToolsRequired));
		KrakenBackendModes.Add(new ComboOption<KrakenBackendMode>(T("KrakenBackendBuiltIn"), KrakenBackendMode.BuiltIn));
		KrakenBackendModes.Add(new ComboOption<KrakenBackendMode>(T("KrakenBackendAutomatic"), KrakenBackendMode.Automatic));
		KrakenBackendModes.Add(new ComboOption<KrakenBackendMode>(T("KrakenBackendUncompressed"), KrakenBackendMode.Uncompressed));
		selectedKrakenBackend = KrakenBackendModes.First((ComboOption<KrakenBackendMode> x) => x.Value == krakenBackend);
		OnPropertyChanged("SelectedKrakenBackend");
	}

	private void RebuildSdkVersionOptions(int sdkVersion)
	{
		SdkVersionOptions.Clear();
		for (int i = 1; i <= 12; i++)
		{
			SdkVersionOptions.Add(new ComboOption<int>($"{i}.00", i));
		}
		selectedSdkVersion = SdkVersionOptions.FirstOrDefault((ComboOption<int> x) => x.Value == sdkVersion) ?? SdkVersionOptions.First((ComboOption<int> x) => x.Value == 9);
		OnPropertyChanged("SelectedSdkVersion");
	}

	private void ResetLocalizedStateText()
	{
		MetadataStatus = T("ImportPrompt");
		PlayGoStatus = T("PlayGoAutomatic", PlayGoChunkCount);
		StatusMessage = T("Ready");
		ResultSummary = T("NoPackage");
		ConversionStatus = T("ConversionPrompt");
		ConversionResultSummary = T("NoPackage");
		if (string.IsNullOrWhiteSpace(PackagePath))
		{
			ResetPackageReadState();
		}
	}

	private void ResetPackageReadState()
	{
		ReadStatus = T("PackageReadPrompt");
		ReadTitle = "-";
		ReadContentId = "-";
		ReadTitleId = "-";
		ReadRegion = "-";
		ReadVersion = "-";
		ReadContentVersion = "-";
		ReadMasterVersion = "-";
		ReadPackageTypeText = "-";
		ReadPackageKind = "-";
		ReadConceptId = "-";
		ReadApplicationDrmType = "-";
		ReadApplicationCategoryType = "-";
		ReadRequiredSystemSoftwareVersion = "-";
		ReadSdkVersion = "-";
		ReadFileSize = "-";
		ReadEntrySummary = "-";
		ReadCoverImage = null;
		ReadBackgroundImage = null;
		ReadExtractStatus = "";
		ReadExtractResult = "";
	}

	private void RefreshTranslatedStateText()
	{
		StatusMessage = TranslateKnownValue(StatusMessage, "Ready", "ReadingMetadata", "CheckingStorage", "BuildRunning", "ConversionRunning", "ExtractionRunning", "Done", "Canceled", "Error", "Canceling");
		ResultSummary = TranslateKnownValue(ResultSummary, "NoPackage", "GeneratingPackage", "ExtractingSource", "BuildCanceled");
		ConversionStatus = TranslateKnownValue(ConversionStatus, "ConversionPrompt", "ConversionRunning", "ConversionSucceeded", "BuildCanceled");
		ConversionResultSummary = TranslateKnownValue(ConversionResultSummary, "NoPackage", "GeneratingPackage", "BuildCanceled", "ConversionRunning");
		ReadStatus = TranslateKnownValue(ReadStatus, "PackageReadPrompt", "PackageReadLoaded");
	}

	private string TranslateKnownValue(string currentValue, params string[] keys)
	{
		foreach (string key in keys)
		{
			foreach (Dictionary<string, string> value2 in LocalizedStrings.Values)
			{
				if (value2.TryGetValue(key, out var value) && string.Equals(currentValue, value, StringComparison.Ordinal))
				{
					return T(key);
				}
			}
		}
		return currentValue;
	}

	private void RefreshLocalizedBindings()
	{
		string[] array = new string[62]
		{
			"AppTitle", "BuildTabLabel", "ReadTabLabel", "ConvertTabLabel", "ImportSectionLabel", "ImportFolderButtonText", "ImportFileButtonText", "ClearImportButtonText", "ImportPackageButtonText", "ReadSectionLabel",
			"ExtractionSectionLabel", "ExtractDestinationButtonText", "ExtractPackageButtonText", "ConvertSectionLabel", "ConversionInputLabel", "ConversionOutputLabel", "ConversionWorkLabel", "ImportConversionButtonText", "ConvertButtonText", "ConversionStatusLabel",
			"PackagePathLabel", "BackgroundMissingText", "CoverPlaceholderText", "TitleIdLabel", "RegionLabel", "VersionLabel", "TypeLabel", "RequiredSystemSoftwareVersionLabel", "SdkVersionLabel", "ContentVersionLabel",
			"MasterVersionLabel", "ConceptIdLabel", "ApplicationDrmTypeLabel", "ApplicationCategoryTypeLabel", "PackageKindLabel", "FileSizeLabel", "EntriesLabel", "ConfigSectionLabel", "OutputFolderLabel", "TemporaryFolderLabel",
			"BrowseButtonText", "TitleLabel", "PasscodeLabel", "PackageLabel", "ImageLabel", "KrakenLabel", "KrakenBackendLabel", "PublishingToolsLibraryLabel", "OverrideSdkVersionLabel", "CalculateFinalSha256Label",
			"PlayGoLabel", "DeterministicBuildLabel", "LogSectionLabel", "ClearButtonText", "BuildButtonText", "CancelButtonText", "OpenOutputButtonText", "FooterText", "LanguageLabel", "OsfMountStatusText",
			"OsfMountStatusToolTip", "OsfMountStatusBrush"
		};
		foreach (string propertyName in array)
		{
			OnPropertyChanged(propertyName);
		}
		if (!IsBusy)
		{
			if (string.IsNullOrWhiteSpace(SourceFolder))
			{
				ResetLocalizedStateText();
			}
			else
			{
				RefreshTranslatedStateText();
			}
		}
		RefreshTranslatedStateText();
	}

	private string T(string key, params object?[] args)
	{
		Dictionary<string, string> value;
		string value2;
		string text = ((LocalizedStrings.TryGetValue(LanguageCode, out value) && value.TryGetValue(key, out value2)) ? value2 : LocalizedStrings["en"][key]);
		if (args.Length != 0)
		{
			return string.Format(text, args);
		}
		return text;
	}
}
