
@echo off
setlocal
title RevoCAD Context Exporter

set "SCRIPT_FILE=%~f0"
set "ROOT_DIR=%~dp0"
if "%ROOT_DIR:~-1%"=="\" set "ROOT_DIR=%ROOT_DIR:~0,-1%"
if "%ROOT_DIR%"=="" set "ROOT_DIR=%CD%"

echo ============================================================================
echo  RevoCAD Context Exporter (Particionado sin limites)
echo  Carpeta raiz: %ROOT_DIR%
echo ============================================================================
echo.

where powershell >nul 2>&1
if errorlevel 1 (
    echo [ERROR] No se encontro powershell.exe en el sistema.
    pause
    exit /b 1
)

powershell -NoProfile -ExecutionPolicy Bypass -Command "$lines = Get-Content -LiteralPath $env:SCRIPT_FILE -Encoding UTF8; $marker = 0; for ($i = 0; $i -lt $lines.Count; $i++) { if ($lines[$i].Trim() -eq '###POWERSHELL_START###') { $marker = $i + 1; break } }; if ($marker -eq 0) { throw 'No se encontro el bloque PowerShell.' }; $code = ($lines[$marker..($lines.Count - 1)] -join [Environment]::NewLine); Invoke-Expression $code"
set "EXIT_CODE=%ERRORLEVEL%"

echo.
if not "%EXIT_CODE%"=="0" (
    echo [ERROR] El proceso termino con codigo %EXIT_CODE%.
) else (
    echo [LISTO] Revisa la carpeta: "%ROOT_DIR%\RevoCAD_Context_Parts"
)
echo.
pause
exit /b %EXIT_CODE%

###POWERSHELL_START###
$ErrorActionPreference = 'Stop'

$maxPartBytes = [int64]350000
$root = [System.IO.Path]::GetFullPath($env:ROOT_DIR)
$outDir = Join-Path $root 'RevoCAD_Context_Parts'

Write-Host "[1/4] Preparando carpeta de salida: $outDir"
if (Test-Path -LiteralPath $outDir) {
    Remove-Item -LiteralPath $outDir -Recurse -Force
}
New-Item -ItemType Directory -Path $outDir -Force | Out-Null

$excludeRegex = '[\\/](bin|obj|\.git|\.vs|node_modules|TestResults|RevoCAD_Context_Parts)([\\/]|$)'
$exts = @(
    '.cs', '.xaml', '.csproj', '.sln', '.slnx', '.xml',
    '.ps1', '.bat', '.cmd', '.md', '.txt',
    '.json', '.config', '.props', '.targets'
)
$specialNames = @('.gitignore', '.gitattributes', '.editorconfig')

Write-Host "[2/4] Escaneando archivos del proyecto..."
$allEntries = @(Get-ChildItem -LiteralPath $root -Recurse -Force | Where-Object {
    $relCheck = $_.FullName.Substring($root.Length)
    $relCheck -notmatch $excludeRegex
})

$treeLines = New-Object System.Collections.Generic.List[string]
foreach ($entry in $allEntries) {
    $rel = $entry.FullName.Substring($root.Length) -replace '^[\\/]+', ''
    if ([string]::IsNullOrWhiteSpace($rel)) { continue }
    $parts = $rel -split '[\\/]'
    $depth = [Math]::Max(0, $parts.Count - 1)
    $indent = '  ' * $depth
    if ($entry.PSIsContainer) {
        [void]$treeLines.Add("$indent[$rel]")
    } else {
        [void]$treeLines.Add("$indent$($entry.Name)")
    }
}

$files = @($allEntries | Where-Object {
    -not $_.PSIsContainer -and (
        ($exts -contains $_.Extension.ToLowerInvariant()) -or
        ($specialNames -contains $_.Name.ToLowerInvariant())
    )
} | Sort-Object FullName)

Write-Host "[3/4] Encontrados $($files.Count) archivos de codigo/configuracion/documentacion."

$utf8NoBom = New-Object System.Text.UTF8Encoding($false)
$partIndex = 0
$currentText = New-Object System.Text.StringBuilder
$currentPartFiles = New-Object System.Collections.Generic.List[string]
$partsSummary = New-Object System.Collections.Generic.List[string]
$fileIndex = 0

function Flush-Part {
    if ($currentText.Length -eq 0) { return }
    $script:partIndex++
    $partName = ('Part_{0:D2}.txt' -f $script:partIndex)
    $partPath = Join-Path $outDir $partName
    $nl = [Environment]::NewLine
    $sep = '=' * 80
    $header = $sep + $nl +
              ('REVOCAD CONTEXT PART {0:D2}' -f $script:partIndex) + $nl +
              ('Files in this part: {0}' -f $currentPartFiles.Count) + $nl +
              $sep + $nl + $nl
    $fullPayload = $header + $currentText.ToString()
    [System.IO.File]::WriteAllText($partPath, $fullPayload, $utf8NoBom)
    $bytesLen = (Get-Item -LiteralPath $partPath).Length
    [void]$partsSummary.Add("- $partName ($bytesLen bytes | $($currentPartFiles.Count) files): " + ($currentPartFiles -join ', '))
    Write-Host "      -> Escrito $partName ($bytesLen bytes, $($currentPartFiles.Count) archivos)"
    $currentText.Clear() | Out-Null
    $currentPartFiles.Clear()
}

foreach ($f in $files) {
    $fileIndex++
    $rel = $f.FullName.Substring($root.Length) -replace '^[\\/]+', ''
    $content = [System.IO.File]::ReadAllText($f.FullName, [System.Text.Encoding]::UTF8)
    $nl = [Environment]::NewLine
    $sep = '=' * 80
    $block = $sep + $nl +
             ('FILE #{0} : {1} (Size: {2} bytes)' -f $fileIndex, $rel, $f.Length) + $nl +
             $sep + $nl +
             $content + $nl + $nl
    $blockBytes = [int64]$utf8NoBom.GetByteCount($block)
    $currentBytes = [int64]$utf8NoBom.GetByteCount($currentText.ToString())
    if ($currentText.Length -gt 0 -and ($currentBytes + $blockBytes) -gt $maxPartBytes) {
        Flush-Part
    }
    [void]$currentText.Append($block)
    [void]$currentPartFiles.Add("#$fileIndex $rel")
}
Flush-Part

Write-Host "[4/4] Generando 00_INDEX_MANIFEST.txt..."
$manifest = New-Object System.Text.StringBuilder
[void]$manifest.AppendLine('=' * 80)
[void]$manifest.AppendLine('REVOCAD PARTITIONED CONTEXT MANIFEST')
[void]$manifest.AppendLine('Generated   : ' + (Get-Date -Format 'yyyy-MM-dd HH:mm:ss'))
[void]$manifest.AppendLine('Root Path   : ' + $root)
[void]$manifest.AppendLine('Total Files : ' + $fileIndex)
[void]$manifest.AppendLine('Total Parts : ' + $partIndex)
[void]$manifest.AppendLine('Max Part Cap: ' + $maxPartBytes + ' bytes (whole-file boundaries preserved)')
[void]$manifest.AppendLine('=' * 80)
[void]$manifest.AppendLine('')
[void]$manifest.AppendLine('[PARTS IN RECOMMENDED READ ORDER]')
foreach ($line in $partsSummary) {
    [void]$manifest.AppendLine($line)
}
[void]$manifest.AppendLine('')
[void]$manifest.AppendLine('[PROJECT TREE STRUCTURE]')
[void]$manifest.AppendLine('-' * 80)
foreach ($t in $treeLines) {
    [void]$manifest.AppendLine($t)
}

$manifestPath = Join-Path $outDir '00_INDEX_MANIFEST.txt'
[System.IO.File]::WriteAllText($manifestPath, $manifest.ToString(), $utf8NoBom)

Write-Host ""
Write-Host "[OK] Exportacion completa: $fileIndex archivos en $partIndex parte(s) + 00_INDEX_MANIFEST.txt"
