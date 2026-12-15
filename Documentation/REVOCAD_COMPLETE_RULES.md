# REVOCAD — COMPLETE ENGINEERING, UI & AI GOVERNANCE RULES (EXTRAPOLATED FROM REVOMANAGER · ZERO OMISSIONS)

This document defines **every mandatory rule** governing architecture, coding standards, AutoCAD .NET API usage, WPF Light/Dark RevoUI design, build/deployment pipelines, documentation, and AI assistant behavior in **RevoCAD**. These rules extrapolate the battle-tested governance and UI design system of **RevoManager** into **RevoCAD** and incorporate all AutoCAD multi-runtime safeguards. No rule in this file may be skipped, diluted, or overridden unless explicitly instructed by the project owner.

---

## RULE 1 — SINGLE SOURCE OF TRUTH & ANTI-HALLUCINATION PROTOCOL (FROM REVOMANAGER)

1. **Workspace / Context Export / ZIP Authority:** The active repository, `RevoCAD_Context_Parts` export, or user-provided ZIP archive is the **sole source of truth**. Every file path, namespace, XAML resource key, `.csproj` property, and command name must be verified directly from the actual files before editing.
2. **Strict Anti-Hallucination & Zero Assumption Rule:** Never invent resource keys, helper methods, XAML styles, or `.csproj` properties from memory or outdated patches. Always inspect the actual files first.
3. **Zero Cross-Project API Leakage:** Never import Revit API types (`Autodesk.Revit.*`), Revit `ExternalEvent` patterns, or RevoManager-specific Revit business logic into RevoCAD. Only the decoupled RevoUI design system (`Light.xaml`, `Dark.xaml`, `RevoTypography.xaml`, `RevoButtonStyles.xaml`, `RevoColumnMenuStyles.xaml`, `RevoSharedControlStyles.xaml`, `ThemeService.cs`, `BrandLogoService.cs`, `FloatingToolbarAppearancePreference.cs`, `RevoDialogWindow.xaml/.cs`) and its architectural discipline belong in RevoCAD.
4. **Full Caller & Dependency Inspection Before Change:** Never modify a file without inspecting all callers, XAML resource dictionaries, `EmbeddedResource` declarations in `RevoCAD.csproj`, and deployment scripts (`Deployment/PackageContents.xml`, `Deployment/Deploy-RevoCAD.ps1`) that reference it.
5. **No Silent Feature Deletion:** Never remove existing features, commands, Ribbon panels, or multi-version compatibility guards when adding or modifying a feature.

---

## RULE 2 — PRODUCT & CODEBASE LOCALIZATION (100 % ENGLISH STANDARD)

1. **Strict English-Only Product Surface:** All user-facing UI text, window titles, labels, tooltips, Ribbon tab/panel/button titles, `RevoDialogWindow` alerts, AutoCAD command-line prompts (`\nSelect dimensions...`, `\nSpecify table insertion point: `), generated AutoCAD table headers, and default titles **must be written in clear, idiomatic English**.
2. **English-Only Codebase:** All C# namespaces, classes, methods, properties, enums, XAML `x:Name` attributes, and XML documentation comments in new and updated code must be in English.

---

## RULE 3 — RIBBON STRUCTURE & COMMAND NAMING CONVENTIONS

1. **Ribbon Tab Name:** `RevoCAD` (`TabId = "RevoCAD_RibbonTab"`).
2. **Approved Panel Sequence:**
   - **Panel 1 (Untitled Brand Panel):** `RevoCAD` button → executes `REVOCAD_ABOUT`.
   - **Panel 2 (`Settings`):** `Settings` button → executes `REVOCAD_SETTINGS`.
   - **Subsequent Panels (`Data`, etc.):** Appended strictly after `Settings` in the exact order approved by the project owner.
3. **Command Prefix Standard:**
   - All new functional tool commands **must** begin with `REVO_` (for example, `REVO_GENTABLE`).
   - Core branding and settings commands retain `REVOCAD_ABOUT` and `REVOCAD_SETTINGS`.
   - Ribbon `CommandHandler` must always prefix commands with an underscore (`"_" + normalized + " "`) so commands execute reliably regardless of AutoCAD's localized language pack (English, Spanish, German, etc.).
   - Ribbon buttons must gracefully handle the case where AutoCAD is on the **Start Tab** (`MdiActiveDocument == null`) without throwing null reference exceptions.
4. **Ribbon Icons:**
   - Provide a `32×32` RGBA PNG icon in `Resources/Icons/Ribbon/<PanelName>/icon_<ButtonName>.png` styled in the Revo blue palette (`#2F80ED` primary accent).
   - Register the icon in `RevoCAD.csproj` under `<EmbeddedResource>` with `<LogicalName>RevoCAD.Resources.icon_<ButtonName>.png</LogicalName>` (because `<EnableDefaultEmbeddedResourceItems>false</EnableDefaultEmbeddedResourceItems>` is active).
   - Always include a matching vector fallback in `RevoRibbonBuilder.CreateVectorFallback(...)` in case an embedded stream cannot be loaded.

---

## RULE 4 — MULTI-TARGET BUILD & COMPILER WARNING ZERO-TOLERANCE

1. **Supported Target Frameworks (`RevoCAD.csproj`):**
   - `net48` → AutoCAD **2010–2024** (`.NET Framework 4.8`). **Strictly avoid runtime APIs introduced only in .NET Core / .NET 5+** (such as `String.Contains(string, StringComparison)`, `HashSet.TryGetValue`, `Stream.ReadExactly`, `OperatingSystem.IsWindows()`, `Range`/`Index` over unsupported types, etc.).
   - `net8.0-windows` → AutoCAD **2025–2026** (`.NET 8`).
   - `net10.0-windows` → AutoCAD **2027+** (`.NET 10`, Visual Studio 2026).
2. **AutoCAD 2010–2012 Compatibility (`#if ACAD2010`):**
   - AutoCAD 2010–2012 did not ship `accoremgd.dll`; `Application` lived in `Autodesk.AutoCAD.ApplicationServices.Application` instead of `Autodesk.AutoCAD.ApplicationServices.Core.Application`.
   - Every file referencing AutoCAD's `Application` class **must** include:
     ```csharp
     #if ACAD2010
     using AcadApp = Autodesk.AutoCAD.ApplicationServices.Application;
     #else
     using AcadApp = Autodesk.AutoCAD.ApplicationServices.Core.Application;
     #endif
     ```
3. **Eliminate Compiler Ambiguity & Analyzer Warnings:**
   - **CS0104 (`Exception` ambiguity):** Whenever `using Autodesk.AutoCAD.Runtime;` is present in a file, **always** write `System.Exception` explicitly in `catch` blocks.
   - **CS0176 (WPF `Visibility` vs. AutoCAD `Visibility`):** Whenever a WPF `Window` or `UserControl` code-behind imports `Autodesk.AutoCAD.DatabaseServices`, **always** declare `using WpfVisibility = System.Windows.Visibility;` and reference `WpfVisibility.Visible` / `WpfVisibility.Collapsed` so C# never binds `Visibility` to `UIElement.Visibility`.
   - **CS0618 (Non-obsolete AutoCAD `Table` API):** Use `table.SetSize(rows, cols)`, `table.Columns[col].Width = width`, `table.Rows[row].Height = height`, `table.Cells[r, c].TextString`, `table.Cells[r, c].TextHeight`, `table.Cells[r, c].Alignment`, `table.MergeCells(...)`, and `table.GenerateLayout()`. Never use deprecated `NumRows` / `NumColumns` setters or obsolete `table.SetColumnWidth(col, width)` / `table.SetRowHeight(row, height)` overloads.
   - **CA1416 (Platform compatibility on .NET 5+):** Because `<GenerateAssemblyInfo>false</GenerateAssemblyInfo>` is set in `RevoCAD.csproj`, `App/Startup/App.cs` **must** declare:
     ```csharp
     #if NET5_0_OR_GREATER
     [assembly: System.Runtime.Versioning.SupportedOSPlatform("windows")]
     #endif
     ```
   - **MSB3277 (Framework facade unification):** Keep `<NoWarn>$(NoWarn);MSB3277</NoWarn>` inside the `net8.0-windows` and `net10.0-windows` property groups so `Private=False` AutoCAD SDK references do not emit facade version conflict warnings.
   - **MSB3073 (Multi-TFM outer build target):** Keep `Condition="'$(TargetFramework)' != '' and '$(TargetPath)' != ''"` on `<Target Name="DeployToAutoCAD" AfterTargets="Build">` in `RevoCAD.csproj` and default empty parameters in `Deployment/Deploy-RevoCAD.ps1`.
4. **Zero Errors & Zero Warnings Standard:** Every delivered build must compile with **0 Errors** and **0 Warnings** across all active target frameworks.

---

## RULE 5 — AUTOCAD .NET API, TRANSACTIONS, SELECTION & COORDINATE SAFETY

1. **Single-Threaded UI / API Execution:** Never invoke AutoCAD API objects (`Document`, `Database`, `Transaction`, `Editor`, `DBObject`) from background threads (`Task.Run`, `ThreadPool`, timers). All database reads and writes must execute synchronously on AutoCAD's main command thread.
2. **Document Locking & Atomic Transactions:**
   - Always acquire `using (doc.LockDocument())` before starting a write `Transaction` from a WPF window event handler (button click).
   - Wrap all database mutations in `using (Transaction tr = db.TransactionManager.StartTransaction())` and call `tr.Commit()` only at the very end so any exception rolls back cleanly without corrupting the DWG.
3. **Modal Window Yielding During Viewport Interaction:**
   - Before calling `Editor.GetSelection(...)`, `Editor.GetEntity(...)`, or `Editor.GetPoint(...)` from a modal WPF window (`ShowDialog()`), call `Hide()` on the window so AutoCAD's viewport receives focus, OSNAP, Ortho, and Pan/Zoom control.
   - Restore the window inside a `finally` block (`Show(); Activate();`) so an exception or `ESC` cancellation never leaves the modal window orphaned or invisible.
4. **Window Ownership (`WindowInteropHelper`):**
   - Always assign AutoCAD's main window handle as `Owner` via `new WindowInteropHelper(window) { Owner = mainHandle };` before calling `window.ShowDialog()` so modal dialogs never get lost behind AutoCAD.
5. **PickFirst (`UsePickSet`) Support:**
   - Commands that operate on drawing selections should include `CommandFlags.UsePickSet` and inspect `Editor.SelectImplied()` on startup so pre-selected entities are loaded immediately.
6. **UCS-to-WCS Coordinate Transformation:**
   - Points returned by `Editor.GetPoint(...)` are in the current **UCS**, whereas entity `Position` / `Location` properties in AutoCAD's `Database` are in **WCS**.
   - Always transform user-picked points via `pointUcs.TransformBy(editor.CurrentUserCoordinateSystem)` before assigning them to entities (`Table.Position`, `MText.Location`, etc.).

---

## RULE 6 — REVOUI VISUAL DESIGN SYSTEM (EXTRAPOLATED FROM REVOMANAGER)

1. **Light.xaml Is Immutable Baseline; Dark.xaml Provides Slate Blue-Gray Parity:**
   - Never alter the visual proportions, spacing, or light palette tokens of `Light.xaml` unless explicitly requested.
   - Every `RevoTheme_*` key present in `Light.xaml` must exist with identical key naming in `Dark.xaml`.
2. **Zero Hardcoded Colors or Fonts in Feature XAML:**
   - Never write literal hex colors (`#FFFFFF`, `#333333`, `#2F80ED`), `Black`, `White`, or `Gray` in window/control XAML files. Always bind to `{DynamicResource RevoTheme_*}`.
   - Never hardcode `FontFamily` or `FontSize` values in feature XAML; always use `{DynamicResource RevoTypography_*}` tokens and styles from `Resources/Styles/RevoTypography.xaml`.
3. **Single Style Entry Point per Window:**
   - Import `/RevoCAD;component/Resources/Styles/RevoButtonStyles.xaml` (for standard windows/dialogs) or `/RevoCAD;component/Resources/Styles/RevoSharedControlStyles.xaml` (for windows using `DataGrid` or `RevoTextBoxStyle`) in `<Window.Resources>`.
4. **Per-Window Theme Attachment:**
   - Call `ThemeService.Attach(this);` immediately after `InitializeComponent();` in every `Window` constructor. Never mutate `Application.Current.Resources` globally inside `acad.exe`.
5. **Mandatory Revo Window Chrome:**
   - Root `Window` properties: `WindowStyle="None"`, `AllowsTransparency="True"`, `Background="Transparent"`, `ShowInTaskbar="False"`, `FontFamily="{DynamicResource RevoTypography_FontFamily}"`, `FontSize="{DynamicResource RevoTypography_Size_Body}"`.
   - Outer frame: `<Border x:Name="RevoWindowFrame" Margin="12" Background="{DynamicResource RevoTheme_Surface_F5F5F5}" BorderBrush="{DynamicResource RevoTheme_WindowChromeBorder}" BorderThickness="1.5" CornerRadius="12" Effect="{DynamicResource RevoTheme_WindowChromeShadow}">`.
   - Standard 4-row vertical layout:
     - Row 0 (`Height="48"`): Header (`RevoTheme_Surface_FFFFFF`, `CornerRadius="11,11,0,0"`, draggable via `DragMove()`, title with `RevoTypography_WindowTitleStyle` and `RevoTheme_Text_444444`, close button with `RevoSquareGhostIconButtonStyle` and glyph `&#xE711;`).
     - Row 1 (`Height="1"`): Separator (`RevoTheme_Surface_D8D8D8`).
     - Row 2 (`Height="*"`): Content (`RevoTheme_Surface_F5F5F5`).
     - Row 3 (`Height="52"`): Footer (`RevoTheme_Surface_ECECEC`, `BorderBrush="{DynamicResource RevoTheme_Border_D8D8D8}"`, `BorderThickness="0,1,0,0"`, `CornerRadius="0,0,11,11"`, `"RevoCAD"` brand text on left, `RevoSecondaryButtonStyle` + `RevoPrimaryButtonStyle` on right).
6. **Mandatory Dialog Standard (`RevoDialogWindow`):**
   - Always use `RevoDialogWindow` (`Information`, `Success`, `Warning`, `Error`, `Question`, `Destructive`) for user notifications and confirmations. Never call `System.Windows.MessageBox.Show`.
7. **DataGrid & Floating Palette Rules:**
   - `DataGrid` must use `RevoDataGridColumnHeaderStyle`, `RevoDataGridRowStyle`, and `RevoDataGridCellStyle` with `GridLinesVisibility="None"` and `AlternationCount="2"` (`Dark.xaml` maps `RevoTheme_DataGridAltRowSurface` to the same slate surface so Dark mode never renders harsh zebra stripes).
   - Modeless floating palettes must apply `FloatingToolbarAppearancePreference.ApplyBackgroundOpacity(...)` **only** to the background surface border, keeping the outer chrome border, shadow, buttons, icons, and text at `100%` opacity.

---

## RULE 7 — DEPLOYMENT, VERSIONING & DELIVERABLE PACKAGING

1. **Bundle Integrity:** `Deployment/PackageContents.xml` and `Deployment/Deploy-RevoCAD.ps1` must stay synchronized with every target framework compiled by `RevoCAD.csproj`.
2. **Documentation Synchronization:** Whenever a feature or version milestone is completed, update:
   - `README.md`
   - `PROMT.md`
   - `RevoCAD_MASTER_PROJECT_PROMPT_V<Version>.md`
   - `Documentation/REVOCAD_COMPLETE_RULES.md` and `Documentation/REVO_UI_DESIGN_CONTRACT.md` (whenever new windows or rules are added)
   - `Features/About/Commands/BrandCommand.cs` (`PluginVersion`) when cutting a product release.
3. **Complete ZIP Deliverable Rule:** Every patch, documentation update, or feature delivery must be packaged as a verified, error-free `.zip` file preserving exact repository paths, ready for immediate download and extraction into the repository root.
