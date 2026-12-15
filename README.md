# RevoCAD — Autodesk AutoCAD Plugin

**Product & Commit Version V1.0.0.1** · Autodesk AutoCAD **2010–2027** · C# / WPF / AutoCAD .NET API · Multi-Target (`net48` · `net8.0-windows` · `net10.0-windows`) · x64.

---

## Current Checkpoint — V1.0.0.1

**Status:** Baseline multi-runtime architecture (`V1.0.0`) consolidated with complete engineering, UI, and AI governance documentation (`V1.0.0.1`) prior to feature expansion.

### What is included in V1.0.0.1
1. **Multi-Version AutoCAD Runtime Architecture (2010–2027+):**
   - `net48` for **AutoCAD 2010–2024** (including `#if ACAD2010` conditional compilation when `accoremgd.dll` is absent in AutoCAD 2010–2012).
   - `net8.0-windows` for **AutoCAD 2025–2026** (`.NET 8`).
   - `net10.0-windows` for **AutoCAD 2027+** (`.NET 10` in Visual Studio 2026).
   - Automatic SDK detection in `RevoCAD.csproj` and automated bundle deployment via `Deployment/Deploy-RevoCAD.ps1` and `Deployment/PackageContents.xml` into `%AppData%\Autodesk\ApplicationPlugins\RevoCAD.bundle` (plus HKCU `Applications\RevoCAD` autoload registration for AutoCAD 2010 `R18.0` and AutoCAD 2011 `R18.1`).
2. **Ribbon Structure (`RevoCAD` Tab):**
   - **Panel 1 (Brand, untitled):** `RevoCAD` button → `REVOCAD_ABOUT` (`AboutWindow`).
   - **Panel 2 (`Settings`):** `Settings` button → `REVOCAD_SETTINGS` (`SettingsWindow` with `Follow AutoCAD Theme`, `Light`, and `Dark` appearance modes plus `Floating Tools` background transparency `0%`–`30%`, default `6%`).
   - Future tool panels (such as `Data`) will be appended immediately after `Settings` following the governance rules in `Documentation/REVOCAD_COMPLETE_RULES.md`.
3. **Decoupled RevoUI Light / Dark Design System & Shared Infrastructure:**
   - Per-window theme attachment (`ThemeService.Attach(this)`) with zero global resource pollution inside `acad.exe`.
   - Full Light (`Light.xaml`) and Dark Slate Blue-Gray (`Dark.xaml`) parity, shared window chrome (`RevoWindowFrame`), `BrandLogoService`, `FloatingToolbarAppearancePreference`, and standardized `RevoDialogWindow` modals.
4. **Canonical Documentation & AI Continuity Contracts (New in V1.0.0.1):**
   - `README.md` (this file).
   - `PROMT.md` (Master Continuity & Development Prompt for AI assistants).
   - `RevoCAD_MASTER_PROJECT_PROMPT_V1.0.0.1.md` (Versioned MASTER Project Prompt for `V1.0.0.1`).
   - `Documentation/REVOCAD_COMPLETE_RULES.md` (Complete engineering, AutoCAD API, multi-target build, RevoUI, and AI governance rules extrapolated from RevoManager and hardened for AutoCAD).
   - `Documentation/REVO_UI_DESIGN_CONTRACT.md` (Official Light/Dark RevoUI visual design contract).

---

## Solution Structure (V1.0.0.1)

```text
RevoCAD/
├── RevoCAD.sln
├── RevoCAD.slnx
├── RevoCAD.csproj
├── Export-RevoCAD-Context.bat
├── README.md
├── PROMT.md
├── RevoCAD_MASTER_PROJECT_PROMPT_V1.0.0.1.md
├── Documentation/
│   ├── REVOCAD_COMPLETE_RULES.md
│   └── REVO_UI_DESIGN_CONTRACT.md
├── Deployment/
│   ├── PackageContents.xml
│   └── Deploy-RevoCAD.ps1
├── App/
│   ├── Startup/
│   │   └── App.cs
│   └── Ribbon/
│       ├── RevoRibbonBuilder.cs
│       └── RibbonCommandHandler.cs
├── Resources/
│   ├── Branding/
│   │   ├── logo_RevoCAD_Horizontal.png
│   │   └── logo_RevoCAD_Horizontal_Dark.png
│   ├── Icons/Ribbon/
│   │   ├── RevoCAD/icon_RevoCAD.png
│   │   └── Settings/icon_Settings.png
│   └── Styles/
│       ├── RevoTypography.xaml
│       ├── RevoButtonStyles.xaml
│       ├── RevoColumnMenuStyles.xaml
│       ├── RevoSharedControlStyles.xaml
│       └── Theme/
│           ├── Light.xaml
│           └── Dark.xaml
├── Shared/UI/
│   ├── Dialogs/
│   │   ├── RevoDialogWindow.xaml
│   │   └── RevoDialogWindow.xaml.cs
│   ├── Floating/
│   │   └── FloatingToolbarAppearancePreference.cs
│   └── Theming/
│       ├── BrandLogoService.cs
│       └── ThemeService.cs
└── Features/
    ├── About/
    │   ├── Commands/BrandCommand.cs
    │   ├── Models/AboutInfo.cs
    │   └── UI/
    │       ├── AboutWindow.xaml
    │       └── AboutWindow.xaml.cs
    └── Settings/
        ├── Commands/SettingsCommand.cs
        └── UI/
            ├── SettingsWindow.xaml
            └── SettingsWindow.xaml.cs
```

---

## Build & Deployment

1. Open `RevoCAD.sln` (or `RevoCAD.slnx`) in **Visual Studio 2026**, or run `dotnet build RevoCAD.csproj -c Release -p:Platform=x64`.
2. MSBuild automatically detects installed `.NET` packs (`net48`, `net8.0-windows`, `net10.0-windows`) and local AutoCAD SDK directories (`2010` through `2028`), falling back to `AutoCAD.NET` NuGet packages when a local SDK is not present.
3. On every build, `DeployToAutoCAD` runs `Deployment/Deploy-RevoCAD.ps1` and installs `PackageContents.xml` plus each compiled `RevoCAD.dll` into `%AppData%\Autodesk\ApplicationPlugins\RevoCAD.bundle\Contents\<VersionFolder>\`.
4. To export the full project context for AI continuity at any checkpoint, run `Export-RevoCAD-Context.bat` from the repository root (`RevoCAD_Context_Parts\00_INDEX_MANIFEST.txt` + `Part_XX.txt`).
