$ErrorActionPreference = "Stop"

$repoRoot = Split-Path -Parent $PSScriptRoot
$appProj = Join-Path $repoRoot "src\NotchIsland.App\NotchIsland.App.csproj"
$iconPath = Join-Path $repoRoot "src\NotchIsland.App\Assets\notchisland.ico"
$setupCs = Join-Path $PSScriptRoot "SetupProgram.cs"
$setupManifest = Join-Path $PSScriptRoot "Setup.manifest"

$distDir = Join-Path $repoRoot "dist"
$payloadDir = Join-Path $distDir "payload"
$payloadZip = Join-Path $distDir "DynamicNotifierPayload.zip"
$installerExe = Join-Path $distDir "DynamicNotifier-Setup.exe"
$installerZip = Join-Path $distDir "DynamicNotifier-Setup.zip"

New-Item -ItemType Directory -Force $distDir | Out-Null
Remove-Item $payloadDir -Recurse -Force -ErrorAction SilentlyContinue
Remove-Item $payloadZip -Force -ErrorAction SilentlyContinue
Remove-Item $installerExe -Force -ErrorAction SilentlyContinue
Remove-Item $installerZip -Force -ErrorAction SilentlyContinue
Remove-Item (Join-Path $distDir "NotchIslandPayload.zip") -Force -ErrorAction SilentlyContinue
Remove-Item (Join-Path $distDir "NotchIsland-Setup.exe") -Force -ErrorAction SilentlyContinue
Remove-Item (Join-Path $distDir "NotchIsland-Setup.zip") -Force -ErrorAction SilentlyContinue

Write-Host "[0/4] Building React + Glisse Settings UI bundle (DynamicNotifier 1.2.0)..."
$settingsWebDir = Join-Path $repoRoot "src\NotchIsland.SettingsWeb"
if (Test-Path (Join-Path $settingsWebDir "package.json")) {
    Push-Location $settingsWebDir
    try {
        npm run build
        if ($LASTEXITCODE -ne 0) {
            throw "npm run build failed with exit code $LASTEXITCODE"
        }
    }
    finally {
        Pop-Location
    }
}

Write-Host "[1/4] Publishing self-contained x64 payload..."
dotnet publish $appProj -c Release -r win-x64 -p:SelfContained=true -p:WindowsAppSDKSelfContained=true -o $payloadDir
if ($LASTEXITCODE -ne 0) {
    throw "dotnet publish failed with exit code $LASTEXITCODE"
}

Write-Host "[2/4] Verifying embedded .NET 8 and Windows App SDK runtime..."
$requiredPayloadFiles = @(
    "DynamicNotifier.exe",
    "DynamicNotifier.dll",
    "DynamicNotifier.deps.json",
    "DynamicNotifier.runtimeconfig.json",
    "hostfxr.dll",
    "hostpolicy.dll",
    "coreclr.dll",
    "Microsoft.ui.xaml.dll",
    "Microsoft.WindowsAppRuntime.dll"
)
foreach ($reqFile in $requiredPayloadFiles) {
    $reqPath = Join-Path $payloadDir $reqFile
    if (-not (Test-Path $reqPath)) {
        throw "Self-contained verification failed: missing $reqFile in $payloadDir"
    }
}
$runtimeConfigJson = Get-Content (Join-Path $payloadDir "DynamicNotifier.runtimeconfig.json") -Raw | ConvertFrom-Json
if ($null -ne $runtimeConfigJson.runtimeOptions.framework -or $null -eq $runtimeConfigJson.runtimeOptions.includedFrameworks) {
    throw "Self-contained verification failed: DynamicNotifier.runtimeconfig.json is framework-dependent instead of self-contained."
}

Write-Host "[3/4] Compressing payload zip..."
Add-Type -AssemblyName System.IO.Compression
Add-Type -AssemblyName System.IO.Compression.FileSystem
[System.IO.Compression.ZipFile]::CreateFromDirectory($payloadDir, $payloadZip, [System.IO.Compression.CompressionLevel]::Optimal, $false)

Write-Host "[4/4] Compiling standalone DynamicNotifier-Setup.exe and DynamicNotifier-Setup.zip..."
$cscPath = "C:\Windows\Microsoft.NET\Framework64\v4.0.30319\csc.exe"
if (-not (Test-Path $cscPath)) {
    throw "csc.exe not found at $cscPath"
}

$frameworkDir = "C:\Windows\Microsoft.NET\Framework64\v4.0.30319"
& $cscPath `
    /nologo `
    /target:winexe `
    /platform:x64 `
    /optimize+ `
    "/out:$installerExe" `
    "/win32icon:$iconPath" `
    "/win32manifest:$setupManifest" `
    "/resource:$payloadZip,DynamicNotifierPayload.zip" `
    "/r:$frameworkDir\System.Windows.Forms.dll" `
    "/r:$frameworkDir\System.Drawing.dll" `
    "/r:$frameworkDir\System.IO.Compression.dll" `
    "/r:$frameworkDir\System.IO.Compression.FileSystem.dll" `
    $setupCs

if ($LASTEXITCODE -ne 0) {
    throw "csc.exe failed with exit code $LASTEXITCODE"
}

$zipArchive = [System.IO.Compression.ZipFile]::Open($installerZip, [System.IO.Compression.ZipArchiveMode]::Create)
try {
    [System.IO.Compression.ZipFileExtensions]::CreateEntryFromFile(
        $zipArchive,
        $installerExe,
        "DynamicNotifier-Setup.exe",
        [System.IO.Compression.CompressionLevel]::Optimal) | Out-Null
}
finally {
    $zipArchive.Dispose()
}

# Remove temporary staging artifacts so dist/ only contains the clean final setup files
Remove-Item $payloadDir -Recurse -Force -ErrorAction SilentlyContinue
Remove-Item $payloadZip -Force -ErrorAction SilentlyContinue

$sizeMb = [Math]::Round((Get-Item $installerExe).Length / 1MB, 2)
$zipSizeMb = [Math]::Round((Get-Item $installerZip).Length / 1MB, 2)
Write-Host "INSTALLER_BUILT=$installerExe SIZE_MB=$sizeMb ZIP=$installerZip ZIP_SIZE_MB=$zipSizeMb"
