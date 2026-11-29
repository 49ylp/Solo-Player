param([string]$OutputPath)

$ErrorActionPreference = "Stop"

$csc = "C:\Windows\Microsoft.NET\Framework64\v4.0.30319\csc.exe"
$wpfDir = "C:\Windows\Microsoft.NET\Framework64\v4.0.30319\WPF"
$fxDir = "C:\Windows\Microsoft.NET\Framework64\v4.0.30319"

$editorDir = $PSScriptRoot
$rootDir = Split-Path -Parent $editorDir
$outExe = if ($OutputPath) { [System.IO.Path]::GetFullPath($OutputPath) } else { Join-Path $rootDir "SoloEditor.exe" }
$iconPath = Join-Path $rootDir "installer\icon.ico"

$sources = Get-ChildItem -Path $editorDir -Filter "*.cs" -Recurse | ForEach-Object { "`"$($_.FullName)`"" }

$refs = @(
    "$fxDir\System.dll",
    "$fxDir\System.Core.dll",
    "$fxDir\System.Drawing.dll",
    "$fxDir\System.Windows.Forms.dll",
    "$fxDir\System.Web.Extensions.dll",
    "$fxDir\System.Xaml.dll",
    "$wpfDir\PresentationCore.dll",
    "$wpfDir\PresentationFramework.dll",
    "$wpfDir\WindowsBase.dll",
    "$wpfDir\WindowsFormsIntegration.dll"
) | ForEach-Object { "/reference:`"$_`"" }

$winIconArg = if (Test-Path $iconPath) { "/win32icon:`"$iconPath`"" } else { "" }

$cmdArgs = @(
    "/nologo",
    "/target:winexe",
    "/platform:x64",
    "/optimize+",
    $winIconArg,
    "/out:`"$outExe`""
) + $refs + $sources

$argLine = ($cmdArgs | Where-Object { $_ -ne "" }) -join " "
Write-Host "Compiling SoloEditor.exe..."
$proc = Start-Process -FilePath $csc -ArgumentList $argLine -NoNewWindow -PassThru -Wait -RedirectStandardOutput "$env:TEMP\csc_out.txt" -RedirectStandardError "$env:TEMP\csc_err.txt"
$outText = Get-Content "$env:TEMP\csc_out.txt" -Raw -ErrorAction SilentlyContinue
$errText = Get-Content "$env:TEMP\csc_err.txt" -Raw -ErrorAction SilentlyContinue
if ($outText) { Write-Host $outText }
if ($errText) { Write-Host $errText }
if ($proc.ExitCode -ne 0) {
    throw "csc.exe compilation failed with exit code $($proc.ExitCode)"
}
Get-Item $outExe | Select-Object Name, @{N='SizeKB';E={[math]::Round($_.Length/1KB,1)}}
