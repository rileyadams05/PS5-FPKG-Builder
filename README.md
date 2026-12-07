# PS5 FPKG Builder

Custom Windows build and WiX MSI installer for **PS5 FPKG Builder** (`v1.0.3`), featuring:

- **English by default** with the full multi-language selector preserved (**English**, **Português**, **Español**, **Русский**).
- **MSI Installer Language Picker**: Choose your preferred initial language during installation; any later in-app language change is persisted in `%LOCALAPPDATA%\PS5 FPKG Builder\settings.json`.
- **Custom Windows MSI Installer (WiX v5)**:
  - Default install path: `D:\Apps\PS5 FPKG Builder` (customizable via the Browse dialog).
  - Automatic **Desktop** and **Start Menu** shortcuts.
  - Clean Add/Remove Programs registration and seamless in-place upgrades (`MajorUpgrade`).
- **Built-in Auto-Updater**: Checks GitHub Releases on `rileyadams05/PS5-FPKG-Builder` and downloads/installs `.msi` or `.zip` updates while preserving your saved language preference.

## Download

Grab the latest standalone `.msi` installer from the [Releases](https://github.com/rileyadams05/PS5-FPKG-Builder/releases) page.

## Building from Source

### Prerequisites
- [.NET 10 SDK](https://dotnet.microsoft.com/download) (Windows x64)
- [WiX Toolset v5 CLI](https://wixtoolset.org/) (`dotnet tool install --global wix --version 5.0.2` and `wix extension add -g WixToolset.UI.wixext/5.0.2`)
- Place required third-party runtime binaries (not tracked in git) in `src/PS5FpkgBuilder/`:
  - `lib/LibProsperoPkg.dll`
  - `libScePubTools.dll` (and `LibProsperoPkg.Remake.Gui.Embedded.libScePubTools.dll`)
  - `Tools/UFS2Tool/` (`UFS2Tool.exe`, `UFS2Tool.dll`, `DokanNet.dll`, `UFS2Tool.runtimeconfig.json`) and their embedded counterparts

### Build App & MSI Installer

```powershell
.\build-all.ps1
```

Outputs:
- Self-contained app: `publish\win-x64\PS5 FPKG Builder.exe`
- MSI installer: `installer\output\PS5-FPKG-Builder-1.0.3-x64.msi`

## Credits
Original application by Phoenixx, with credits to Drakmor and SvenGDK for the initial project and UFS2Tool contributors (see `THIRD-PARTY-NOTICES`).
