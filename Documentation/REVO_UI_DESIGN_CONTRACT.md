# RevoCAD — Official Light / Dark UI Design Contract (Extrapolated from RevoManager · V1.0.0.1)

## 1. Core Visual Rules

1. **Light.xaml is the canonical visual baseline; Dark.xaml provides full Slate Blue-Gray parity.** Every `RevoTheme_*` key present in `Light.xaml` exists with identical key naming in `Dark.xaml`.
2. **Never hardcode colors in feature XAML.** All backgrounds, borders, dividers, text, selection states, and window shadows must reference `{DynamicResource RevoTheme_*}`.
3. **Never hardcode font families or font sizes in feature XAML.** Use `{DynamicResource RevoTypography_*}` tokens and styles from `Resources/Styles/RevoTypography.xaml`.
4. **Always attach `ThemeService.Attach(this)`** right after `InitializeComponent()` in every `Window` constructor.
5. **Never use `MessageBox.Show`.** Always instantiate `RevoDialogWindow` with the appropriate `RevoDialogType`.

---

## 2. Canonical Resource Dictionaries

| File | Purpose |
|---|---|
| `Resources/Styles/Theme/Light.xaml` | Canonical Light palette (`#FFFFFF` / `#F5F5F5` surfaces, `#333333` / `#444444` text, `#2F80ED` accent, `#397FC7` chrome border). |
| `Resources/Styles/Theme/Dark.xaml` | Canonical Dark Slate Blue-Gray palette (`#2F3B49` base, `#364352` footer/sidebar, `#3D4B5A` / `#394856` surfaces, `#EEF3F8` text, `#2A69A7` accent, `#51759E` chrome border) plus Dark templates for `ComboBox`, `CheckBox`, `RadioButton`, `TabItem`, and `ScrollBar`. |
| `Resources/Styles/RevoTypography.xaml` | `Segoe UI` font family, size tokens (`WindowTitle` 15, `Section` 14, `Subheading`/`Body`/`Control`/`Grid` 12, `Support` 11), weight tokens (`Normal`, `SemiBold`, `Bold`), and heading styles (`RevoTypography_WindowTitleStyle`, `RevoTypography_SectionHeadingStyle`, `RevoTypography_SubheadingStyle`, `RevoTypography_BodyStyle`, `RevoTypography_SupportStyle`). |
| `Resources/Styles/RevoButtonStyles.xaml` | Entry dictionary for standard windows. Defines `RevoButtonBaseStyle` (implicit on `Button`), `RevoSecondaryButtonStyle`, `RevoPrimaryButtonStyle`, `RevoDangerButtonStyle`, `RevoSquareIconButtonStyle`, `RevoSquareGhostIconButtonStyle`, `ProfileActionButtonStyle`, `ProfilePrimaryButtonStyle`, and `SecondaryDialogButtonStyle`. |
| `Resources/Styles/RevoSharedControlStyles.xaml` | Entry dictionary for data/form windows (merges `RevoButtonStyles.xaml`). Defines `RevoDataGridColumnHeaderStyle`, `RevoDataGridRowStyle`, `RevoDataGridCellStyle`, `RevoTextBoxStyle`, `RevoHelpCircleButtonStyle`, `MinimalRadioButtonStyle`, and `SearchIconButtonStyle`. |
| `Resources/Styles/RevoColumnMenuStyles.xaml` | Shared column/popup menu styles (`RevoParameterContextMenuStyle`, `RevoParameterMenuItemStyle`, `RevoParameterMenuSearchBorderStyle`, `RevoParameterMenuSearchTextBoxStyle`). |

---

## 3. Approved Window Skeleton

```xml
<Window x:Class="RevoCAD.UI.ExampleWindow"
        xmlns="http://schemas.microsoft.com/winfx/2006/xaml/presentation"
        xmlns:x="http://schemas.microsoft.com/winfx/2006/xaml"
        Title="Window Title"
        Width="760" Height="520"
        WindowStyle="None" AllowsTransparency="True"
        Background="Transparent" ShowInTaskbar="False"
        FontFamily="{DynamicResource RevoTypography_FontFamily}"
        FontSize="{DynamicResource RevoTypography_Size_Body}">
    <Window.Resources>
        <ResourceDictionary>
            <ResourceDictionary.MergedDictionaries>
                <ResourceDictionary Source="/RevoCAD;component/Resources/Styles/RevoSharedControlStyles.xaml"/>
            </ResourceDictionary.MergedDictionaries>
        </ResourceDictionary>
    </Window.Resources>
    <Grid Background="Transparent">
        <Border x:Name="RevoWindowFrame" Margin="12"
                Background="{DynamicResource RevoTheme_Surface_F5F5F5}"
                BorderBrush="{DynamicResource RevoTheme_WindowChromeBorder}"
                BorderThickness="1.5" CornerRadius="12"
                Effect="{DynamicResource RevoTheme_WindowChromeShadow}">
            <Grid>
                <Grid.RowDefinitions>
                    <RowDefinition Height="48"/>
                    <RowDefinition Height="1"/>
                    <RowDefinition Height="*"/>
                    <RowDefinition Height="52"/>
                </Grid.RowDefinitions>
                <!-- Row 0: Draggable Header -->
                <!-- Row 1: 1px Divider -->
                <!-- Row 2: Main Content -->
                <!-- Row 3: Footer with RevoCAD brand on left & action buttons on right -->
            </Grid>
        </Border>
    </Grid>
</Window>
```

---

## 4. Registered Windows in RevoCAD V1.0.0.1

| Window | Command | Light & Dark Verified | Notes |
|---|---|---|---|
| `AboutWindow` | `REVOCAD_ABOUT` | Yes | Uses `BrandLogoService.Attach` for Light/Dark horizontal brand logo (`540×490`). |
| `SettingsWindow` | `REVOCAD_SETTINGS` | Yes | Controls `AppearanceMode` (`AutoCAD`, `Light`, `Dark`) and floating toolbar transparency (`0–30%`, default `6%`) (`620×540`). |
| `RevoDialogWindow` | *(Shared modal)* | Yes | Supports `Information`, `Success`, `Warning`, `Error`, `Question`, and `Destructive` plus `SetExportSummary(...)`. |
