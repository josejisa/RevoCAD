param(
    [Parameter(Mandatory=$true)][string]$ProjectDir,
    [string]$TargetPath = "",
    [string]$TargetFramework = "",
    [string]$DefineConstants = ""
)

$ErrorActionPreference = "Stop"

if ([string]::IsNullOrWhiteSpace($TargetPath) -or [string]::IsNullOrWhiteSpace($TargetFramework) -or -not (Test-Path $TargetPath)) {
    exit 0
}

$appData = [Environment]::GetFolderPath("ApplicationData")
$bundleRoot = Join-Path $appData "Autodesk\ApplicationPlugins\RevoCAD.bundle"
$contentsRoot = Join-Path $bundleRoot "Contents"

New-Item -ItemType Directory -Force -Path $bundleRoot | Out-Null
New-Item -ItemType Directory -Force -Path (Join-Path $contentsRoot "2010-2012") | Out-Null
New-Item -ItemType Directory -Force -Path (Join-Path $contentsRoot "2013-2024") | Out-Null
New-Item -ItemType Directory -Force -Path (Join-Path $contentsRoot "2025-2026") | Out-Null
New-Item -ItemType Directory -Force -Path (Join-Path $contentsRoot "2027") | Out-Null

# Limpiar carpeta heredada 2025-2027 si existiera de compilaciones anteriores
$legacyCombinedFolder = Join-Path $contentsRoot "2025-2027"
if (Test-Path $legacyCombinedFolder) {
    Remove-Item -Path $legacyCombinedFolder -Recurse -Force -ErrorAction SilentlyContinue
}

# Copiar PackageContents.xml al bundle
$pkgSrc = Join-Path $ProjectDir "Deployment\PackageContents.xml"
if (Test-Path $pkgSrc) {
    Copy-Item -Path $pkgSrc -Destination (Join-Path $bundleRoot "PackageContents.xml") -Force
}

# Determinar carpeta destino segun TargetFramework / DefineConstants
if ($TargetFramework -like "net10*") {
    $subFolder = "2027"
} elseif ($TargetFramework -like "net8*") {
    $subFolder = "2025-2026"
} elseif ($DefineConstants -match "ACAD2010") {
    $subFolder = "2010-2012"
} else {
    $subFolder = "2013-2024"
}

$destFolder = Join-Path $contentsRoot $subFolder
$destDll = Join-Path $destFolder "RevoCAD.dll"
Copy-Item -Path $TargetPath -Destination $destDll -Force

$pdbPath = [System.IO.Path]::ChangeExtension($TargetPath, ".pdb")
if (Test-Path $pdbPath) {
    Copy-Item -Path $pdbPath -Destination (Join-Path $destFolder "RevoCAD.pdb") -Force
}

# Si es compilacion .NET Framework 4.8 y aun no existe 2010-2012/RevoCAD.dll, copiar como respaldo inicial
if ($subFolder -eq "2013-2024") {
    $legacyFallback = Join-Path $contentsRoot "2010-2012\RevoCAD.dll"
    if (-not (Test-Path $legacyFallback)) {
        Copy-Item -Path $TargetPath -Destination $legacyFallback -Force
    }
}

# Registrar autocarga automatica en Registro de Windows (HKCU) para AutoCAD 2010 (R18.0) y AutoCAD 2011 (R18.1)
$legacyDllForRegistry = Join-Path $contentsRoot "2010-2012\RevoCAD.dll"
foreach ($ver in @("R18.0", "R18.1")) {
    $acadBaseKey = "HKCU:\Software\Autodesk\AutoCAD\$ver"
    if (Test-Path $acadBaseKey) {
        Get-ChildItem $acadBaseKey -ErrorAction SilentlyContinue | ForEach-Object {
            $appsKey = Join-Path $_.PSPath "Applications"
            if (Test-Path $appsKey) {
                $revoAppKey = Join-Path $appsKey "RevoCAD"
                New-Item -Path $revoAppKey -Force | Out-Null
                New-ItemProperty -Path $revoAppKey -Name "DESCRIPTION" -Value "RevoCAD Ribbon Plugin" -PropertyType String -Force | Out-Null
                New-ItemProperty -Path $revoAppKey -Name "LOADCTRLS" -Value 2 -PropertyType DWord -Force | Out-Null
                New-ItemProperty -Path $revoAppKey -Name "LOADER" -Value $legacyDllForRegistry -PropertyType String -Force | Out-Null
                New-ItemProperty -Path $revoAppKey -Name "MANAGED" -Value 1 -PropertyType DWord -Force | Out-Null
            }
        }
    }
}

Write-Host "[RevoCAD Deploy] Instalado en: $destDll"
