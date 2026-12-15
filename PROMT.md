# REVOCAD — MASTER CONTINUITY & DEVELOPMENT PROMPT

## 1. PROJECT CONTEXT & SINGLE SOURCE OF TRUTH

You are continuing the development of **RevoCAD**, a professional modular plugin for **Autodesk AutoCAD** supporting **AutoCAD 2010 through AutoCAD 2027+** across `.NET Framework 4.8` (`net48`), `.NET 8` (`net8.0-windows`), and `.NET 10` (`net10.0-windows`).

**FUNDAMENTAL RULE: THE ATTACHED REPOSITORY / CONTEXT EXPORT / ZIP ARCHIVE IS THE ONLY SOURCE OF TRUTH.**

All code, architecture, UI styles, resource dictionaries, build targets, deployment scripts, commands, and technical decisions must be obtained directly from the real files in the project workspace.

Never reconstruct or assume implementation details from:
- Previous conversations or memory.
- Outdated patches or external plugins (such as Revit/RevoManager code).
- Guesses about resource keys, namespaces, or `.csproj` targets.

**The real source files in the project always take absolute priority.**

---

## 2. MANDATORY PRE-MODIFICATION INSPECTION PROTOCOL

Before writing or modifying any code:
1. Inspect the complete directory structure of the project (or `RevoCAD_Context_Parts\00_INDEX_MANIFEST.txt` + `Part_XX.txt`).
2. Read `RevoCAD.csproj`, `Deployment/PackageContents.xml`, and `Deployment/Deploy-RevoCAD.ps1`.
3. Read `README.md`, the latest `RevoCAD_MASTER_PROJECT_PROMPT_V*.md` (`V1.0.0.1`), `Documentation/REVOCAD_COMPLETE_RULES.md`, and `Documentation/REVO_UI_DESIGN_CONTRACT.md`.
4. Inspect `App/Startup/App.cs`, `App/Ribbon/RevoRibbonBuilder.cs`, and `App/Ribbon/RibbonCommandHandler.cs`.
5. Inspect `Shared/UI/Theming/ThemeService.cs`, `Resources/Styles/Theme/Light.xaml`, `Resources/Styles/Theme/Dark.xaml`, `Resources/Styles/RevoTypography.xaml`, `Resources/Styles/RevoButtonStyles.xaml`, and `Resources/Styles/RevoSharedControlStyles.xaml`.
6. Identify every dependency, resource URI, command registration, and multi-target preprocessor symbol (`ACAD2010`, `NET5_0_OR_GREATER`) affected by your task.

If documentation and code ever diverge:
- Real working code takes priority to determine current behavior.
- Never delete an existing feature simply because it was undocumented.
- Update documentation to match the verified code.

---

## 3. ARCHITECTURAL ISOLATION & ANTI-REGRESSION GUARDRAILS

RevoCAD is organized into isolated vertical features under `Features/<FeatureName>/` backed by shared infrastructure under `App/`, `Shared/`, `Resources/`, and `Deployment/`:
- **Existing stable features (`About`, `Settings`, `ThemeService`, `BrandLogoService`, `FloatingToolbarAppearancePreference`, `RevoDialogWindow`, `RevoRibbonBuilder`) are protected against regressions.**
- Changes must be incremental, localized, complete, reversible, and verified across all configured target frameworks (`net48`, `net8.0-windows`, `net10.0-windows`).
- Never sacrifice stability, multi-version AutoCAD compatibility, or Light/Dark visual parity for shortcuts.

---

## 4. MANDATORY TECHNICAL & PRODUCT RULES (SUMMARY)

Full non-negotiable rules extrapolated from RevoManager and hardened for AutoCAD are specified in `Documentation/REVOCAD_COMPLETE_RULES.md` and `Documentation/REVO_UI_DESIGN_CONTRACT.md`. Key highlights:
1. **Product & Codebase Language:** 100 % English for all UI labels, window titles, tooltips, Ribbon panels/buttons, dialogs, AutoCAD command prompts, table headers, C# identifiers, namespaces, and XML documentation comments.
2. **Command Naming:** All functional tool commands must use the `REVO_` prefix (e.g., `REVO_GENTABLE`), while core system commands retain `REVOCAD_ABOUT` and `REVOCAD_SETTINGS`.
3. **Ribbon Order:** `RevoCAD` tab → Brand (`RevoCAD`) → `Settings` (`Settings`) → subsequent approved tool panels (`Data`, etc.).
4. **RevoUI Visual Contract (Extrapolated from RevoManager):**
   - Borderless transparent windows (`WindowStyle="None"`, `AllowsTransparency="True"`, `Background="Transparent"`) with `Border x:Name="RevoWindowFrame"`, `RevoTheme_WindowChromeBorder`, and `RevoTheme_WindowChromeShadow`.
   - Call `ThemeService.Attach(this);` immediately after `InitializeComponent();` — never mutate `Application.Current.Resources` globally inside `acad.exe`.
   - Zero hardcoded hex colors (`#...`), `Black`, `White`, or `Gray` in feature XAML; bind exclusively via `{DynamicResource RevoTheme_*}` and `{DynamicResource RevoTypography_*}`.
   - Use `RevoDialogWindow` for all alerts/confirmations — never `System.Windows.MessageBox.Show` or `System.Windows.Forms.MessageBox.Show`.
5. **AutoCAD API & Multi-Target Safety:**
   - Support `#if ACAD2010` for `Autodesk.AutoCAD.ApplicationServices.Application` vs `Autodesk.AutoCAD.ApplicationServices.Core.Application`.
   - Qualify `System.Exception` explicitly whenever `Autodesk.AutoCAD.Runtime` is imported (`CS0104` prevention).
   - Alias `using WpfVisibility = System.Windows.Visibility;` whenever `Autodesk.AutoCAD.DatabaseServices` is imported in a WPF `Window` or `UserControl` (`CS0176` prevention).
   - Use non-obsolete `Table` indexing (`table.Columns[col].Width = ...`, `table.Rows[row].Height = ...`) instead of obsolete `SetColumnWidth`/`SetRowHeight` (`CS0618` prevention).
   - Include `[assembly: System.Runtime.Versioning.SupportedOSPlatform("windows")]` under `#if NET5_0_OR_GREATER` (`CA1416` prevention).
   - Never call AutoCAD API (`Database`, `Transaction`, `Editor`) from background threads; always lock documents (`doc.LockDocument()`) and use atomic `Transaction` blocks when mutating the `Database`; transform UCS points from `Editor.GetPoint` to WCS via `Editor.CurrentUserCoordinateSystem`.
6. **Deliverable Rule:** Whenever delivering code changes, documentation updates, or patches, always provide a complete, verified, ready-to-download `.zip` archive containing all modified/new files with exact repository paths.
