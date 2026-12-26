# RevoCAD

Professional productivity and automation plugin for **Autodesk AutoCAD (2021–2027)** built with **C# / WPF / AutoCAD .NET API (x64)** in **Visual Studio 2026**.

## Project Structure

- `App/Startup/App.cs` — `IExtensionApplication` entry point and `RevoCAD` Ribbon tab (`RevoCAD` / `Settings`).
- `Features/About/` — `REVOABOUT` command and `AboutWindow`.
- `Features/Settings/` — `REVOSETTINGS` command and `SettingsWindow` (`Follow AutoCAD Theme`, `Light`, `Dark`).
- `Shared/UI/Theming/` — `ThemeService` (`COLORTHEME` + `%APPDATA%\RevoCAD\appearance.txt`) and `BrandLogoService`.
- `Shared/UI/Dialogs/` — `RevoDialogWindow` (thematic WPF replacement for native `MessageBox`).
- `Resources/Styles/` — `Light.xaml`, `Dark.xaml`, `RevoTypography.xaml`, `RevoButtonStyles.xaml`, `RevoColumnMenuStyles.xaml`.
- `PackageContents.xml` & `RevoCAD.MultiAcad.targets` — Automatic `.bundle` deployment to `%APPDATA%\Autodesk\ApplicationPlugins\RevoCAD.bundle` on Debug builds.

## Building in Visual Studio 2026

1. Clone the repository and open `RevoCAD.sln` in **Visual Studio 2026**.
2. Restore NuGet packages (`AutoCAD.NET` for 2021–2027).
3. Build in `Debug | x64` (with AutoCAD closed).
   - `RevoCAD.MultiAcad.targets` compiles each AutoCAD target (`2021–2027`) and deploys `PackageContents.xml` + `RevoCAD.dll` into `%APPDATA%\Autodesk\ApplicationPlugins\RevoCAD.bundle\`.
4. Launch AutoCAD 2021–2027 and open the **RevoCAD** Ribbon tab (or run `REVOABOUT` / `REVOSETTINGS`).
