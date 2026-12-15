# RevoCAD — MASTER PROJECT PROMPT V1.0.0.1

## Checkpoint V1.0.0.1 — December 15, 2026

**Current State:** Clean, verified multi-target AutoCAD plugin baseline (`net48` for AutoCAD 2010–2024, `net8.0-windows` for AutoCAD 2025–2026, `net10.0-windows` for AutoCAD 2027+) with `Startup & Ribbon`, `About`, `Settings`, the complete decoupled `RevoUI` Light/Dark design system, automated bundle deployment, partitioned context export tooling (`Export-RevoCAD-Context.bat`), and the full engineering & AI governance ruleset extrapolated from RevoManager.

**Authoritative References:**
- `RevoCAD_MASTER_PROJECT_PROMPT_V1.0.0.1.md` (this file)
- `README.md`
- `PROMT.md`
- `Documentation/REVOCAD_COMPLETE_RULES.md`
- `Documentation/REVO_UI_DESIGN_CONTRACT.md`

---

## 1. Active Repository Inventory (V1.0.0.1 — 29 Baseline Files + 5 Governance Docs)

### 1.1 Startup & Ribbon (`App/Startup/App.cs`, `App/Ribbon/*`)
- `RevoCadApplication : IExtensionApplication` initializes `RevoRibbonBuilder` automatically at AutoCAD startup without manual `NETLOAD` commands.
- `RevoRibbonBuilder` attaches to `ComponentManager.ItemInitialized`, `Application.SystemVariableChanged` (`WSCURRENT`), and `Application.Idle` (unsubscribing once the tab is built) to guarantee the `RevoCAD` Ribbon tab (`TabId = "RevoCAD_RibbonTab"`) persists across workspace changes.
- `RibbonCommandHandler` sends `"_" + normalized + " "` to `MdiActiveDocument` (forcing language-neutral English command execution) and falls back directly to `BrandCommand.ShowAboutWindow()` / `SettingsCommand.ShowSettingsWindow()` when AutoCAD is on the Start Tab (`MdiActiveDocument == null`).
- **Current Tab `RevoCAD` Panel Order:**
  1. Brand panel (untitled, `Id = "RevoCAD_BrandPanelSource"`) → `RevoCAD` (`REVOCAD_ABOUT`, `RevoCAD.Resources.icon_RevoCAD.png`)
  2. `Settings` panel (`Id = "RevoCAD_SettingsPanelSource"`) → `Settings` (`REVOCAD_SETTINGS`, `RevoCAD.Resources.icon_Settings.png`)

### 1.2 About (`Features/About/*`)
- Command: `REVOCAD_ABOUT` (`CommandFlags.Modal`)
- Displays `AboutWindow` (`540×490`, borderless `RevoWindowFrame`, dynamic Light/Dark logo via `BrandLogoService.Attach(this, LogoImage)`, owner bound to AutoCAD main HWND via `WindowInteropHelper`).
- Reports `PluginVersion`, `Author = "José Luis J. S."`, runtime `ACADVER`, and `Compatibility = "Autodesk AutoCAD 2010 - 2027"`.

### 1.3 Settings (`Features/Settings/*`)
- Command: `REVOCAD_SETTINGS` (`CommandFlags.Modal`)
- Displays `SettingsWindow` (`620×540`, borderless `RevoWindowFrame`) with two navigation sections:
  - **Appearance:** `Follow AutoCAD Theme` (reads `COLORTHEME` system variable via reflection: `0 = Dark`, `1 = Light`), `Light`, and `Dark`. Persisted in `%AppData%\RevoCAD\appearance.txt`.
  - **Floating Tools:** Background transparency slider (`0%` to `30%`, default `6%`) managed by `FloatingToolbarAppearancePreference` and persisted in `%AppData%\RevoCAD\floating-toolbar-transparency.txt`.

### 1.4 Shared UI & RevoUI Design System (`Shared/UI/*`, `Resources/Styles/*`)
- `ThemeService`: per-window `ResourceDictionary` attachment (`Light.xaml` / `Dark.xaml`), shared `RevoWindowFrame` border & drop-shadow enforcement, and runtime Dark template injection for native `ComboBox`, `TabItem`, `CheckBox`, `RadioButton`, and `ScrollBar` controls.
- `BrandLogoService`: swaps embedded `logo_RevoCAD_Horizontal.png` and `logo_RevoCAD_Horizontal_Dark.png` automatically on theme changes.
- `FloatingToolbarAppearancePreference`: applies background-only opacity (`1.0 - TransparencyPercent / 100.0`) to modeless floating palette background borders while keeping chrome borders, shadows, icons, and text at `100%` opacity.
- `RevoDialogWindow`: standardized modal dialog supporting `Information`, `Success`, `Warning`, `Error`, `Question`, and `Destructive` states plus `SetExportSummary(...)`.
- Style dictionaries: `RevoTypography.xaml`, `RevoButtonStyles.xaml`, `RevoColumnMenuStyles.xaml`, `RevoSharedControlStyles.xaml`, `Theme/Light.xaml`, and `Theme/Dark.xaml`.

---

## 2. Build, Deployment & Context Export Baseline

- **Multi-Targeting (`RevoCAD.csproj`, `RevoCAD.sln`, `RevoCAD.slnx`):**
  - Automatically inspects `Microsoft.WindowsDesktop.App.Ref` packs for `8.0.*` and `10.0.*` so `net48` always builds, `net8.0-windows` builds when .NET 8 SDK is installed, and `net10.0-windows` builds when .NET 10 SDK is installed (Visual Studio 2026).
  - Detects local AutoCAD SDK installations (`2010`–`2028`) with `Private=False` references (`acmgd`, `acdbmgd`, `accoremgd`, `AdWindows`) and falls back to `AutoCAD.NET` NuGet packages (`24.3.0` for `net48`, `25.0.0` for `net8.0+`) when a local SDK is absent.
  - Defines `ACAD2010` automatically when `accoremgd.dll` is not present in the detected `net48` SDK directory.
  - Suppresses `MSB3277` facade unification notices on `net8.0-windows` and `net10.0-windows`, declares `[assembly: System.Runtime.Versioning.SupportedOSPlatform("windows")]` under `#if NET5_0_OR_GREATER` in `App/Startup/App.cs` (`CA1416`), and guards `DeployToAutoCAD` with `Condition="'$(TargetFramework)' != '' and '$(TargetPath)' != ''"` (`MSB3073`).
- **Bundle Layout (`Deployment/PackageContents.xml` & `Deployment/Deploy-RevoCAD.ps1`):**
  - `R18.0`–`R18.1` (AutoCAD 2010–2011) → HKCU `Applications\RevoCAD` autoload pointing to `./Contents/2010-2012/RevoCAD.dll`
  - `SeriesMin="R18.2" SeriesMax="R18.2"` (AutoCAD 2012) → `./Contents/2010-2012/RevoCAD.dll` (`net48` + `ACAD2010`)
  - `SeriesMin="R19.0" SeriesMax="R24.3"` (AutoCAD 2013–2024) → `./Contents/2013-2024/RevoCAD.dll` (`net48`)
  - `SeriesMin="R25.0" SeriesMax="R25.9"` (AutoCAD 2025–2026) → `./Contents/2025-2026/RevoCAD.dll` (`net8.0-windows`)
  - `SeriesMin="R26.0" SeriesMax="R26.9"` (AutoCAD 2027+) → `./Contents/2027/RevoCAD.dll` (`net10.0-windows`)
- **AI Context Exporter (`Export-RevoCAD-Context.bat`):**
  - Self-contained ASCII/CRLF polyglot batch script at the repository root that partitions all source, XAML, project, script, and documentation files into whole-file chunks (`Part_01.txt`, `Part_02.txt`, ...) plus `00_INDEX_MANIFEST.txt` inside `RevoCAD_Context_Parts\`.

---

## 3. Version History

- **V1.0.0 (Initial Multi-Runtime Foundation):** Established `RevoCAD` multi-target solution (`net48`, `net8.0-windows`, `net10.0-windows`), `RevoRibbonBuilder`, `ThemeService` (Light / Dark / Follow AutoCAD), `About` (`REVOCAD_ABOUT`), `Settings` (`REVOCAD_SETTINGS`), `RevoDialogWindow`, and automated `RevoCAD.bundle` deployment for AutoCAD 2010–2027+.
- **V1.0.0.1 (Current Commit Checkpoint):** Established the complete documentation and governance baseline (`README.md`, `PROMT.md`, `RevoCAD_MASTER_PROJECT_PROMPT_V1.0.0.1.md`, `Documentation/REVOCAD_COMPLETE_RULES.md`, and `Documentation/REVO_UI_DESIGN_CONTRACT.md`) extrapolating all RevoManager UI/engineering rules and AutoCAD API safeguards prior to implementing functional `REVO_*` tools.
