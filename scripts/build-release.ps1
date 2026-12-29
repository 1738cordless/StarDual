param(
    [string]$Version = "0.1",
    [string]$DotnetRoot = "D:\Orginized\dotnet-android-sdk",
    [string]$AndroidSdk = "D:\Orginized\MintAndroidSDK\sdk",
    [string]$JavaHome = "D:\Orginized\jdk-21\jdk-21.0.13.1+2"
)

$ErrorActionPreference = "Stop"
$repo = Split-Path -Parent $PSScriptRoot
$dotnet = Join-Path $DotnetRoot "dotnet.exe"

$env:DOTNET_ROOT = $DotnetRoot
$env:ANDROID_HOME = $AndroidSdk
$env:ANDROID_SDK_ROOT = $AndroidSdk
$env:JAVA_HOME = $JavaHome

# Compute monotonic Android versionCode from 0.1 -> 1, 0.2 -> 2, ..., 0.9 -> 9, 0.10 -> 10, 0.11 -> 11, 1.0 -> 1000
$cleanVer = $Version.TrimStart('v', 'V')
$parts = $cleanVer.Split('.')
$major = if ($parts.Length -ge 1) { [int]$parts[0] } else { 0 }
$minor = if ($parts.Length -ge 2) { [int]$parts[1] } else { 1 }
$versionCode = ($major * 1000) + $minor
Write-Host "Building Valley Duo version $cleanVer (versionCode=$versionCode)..."

Write-Host "=== 1. Building Stub Assemblies ==="
$stubsOut = "$repo\src\ValleyDuo.Android\Assets\stubs"
New-Item -ItemType Directory -Force -Path $stubsOut | Out-Null
foreach ($stub in @("TextCopy", "Steamworks.NET", "GalaxyCSharp")) {
    & $dotnet build "$repo\src\Stubs\$stub\$stub.csproj" -c Release -o "$repo\src\Stubs\$stub\bin\Release\out"
    if ($LASTEXITCODE -ne 0) { exit $LASTEXITCODE }
    Copy-Item "$repo\src\Stubs\$stub\bin\Release\out\$stub.dll" "$stubsOut\$stub.dll" -Force
}

if (Test-Path "$repo\.refs\mod\Stardew Valley.dll") {
    Write-Host "=== 2. Building Bundled Valley Duo Companion Mod ==="
    $modOut = "$repo\src\ValleyDuo.Mod\bin\Release\bundle"
    & $dotnet build "$repo\src\ValleyDuo.Mod\ValleyDuo.Mod.csproj" -c Release -o $modOut
    if ($LASTEXITCODE -ne 0) { exit $LASTEXITCODE }

    $stage = "$repo\src\ValleyDuo.Mod\bin\Release\stage\ValleyDuo"
    Remove-Item "$repo\src\ValleyDuo.Mod\bin\Release\stage" -Recurse -Force -ErrorAction SilentlyContinue
    New-Item -ItemType Directory -Force -Path $stage | Out-Null
    Copy-Item "$modOut\ValleyDuo.dll", "$repo\src\ValleyDuo.Mod\manifest.json", "$repo\src\ValleyDuo.Mod\LICENSE", "$repo\src\ValleyDuo.Mod\README.md" $stage -Force

    $bundleZip = "$repo\src\ValleyDuo.Android\Assets\bundled-mods\ValleyDuo.zip"
    New-Item -ItemType Directory -Force -Path (Split-Path $bundleZip) | Out-Null
    Remove-Item $bundleZip -Force -ErrorAction SilentlyContinue
    Add-Type -AssemblyName System.IO.Compression
    Add-Type -AssemblyName System.IO.Compression.FileSystem
    $zArchive = [System.IO.Compression.ZipFile]::Open($bundleZip, [System.IO.Compression.ZipArchiveMode]::Create)
    try {
        foreach ($f in Get-ChildItem $stage -File) {
            [System.IO.Compression.ZipFileExtensions]::CreateEntryFromFile($zArchive, $f.FullName, "ValleyDuo/$($f.Name)", [System.IO.Compression.CompressionLevel]::Optimal) | Out-Null
        }
    } finally {
        $zArchive.Dispose()
    }
}

Write-Host "=== 3. Building Signed Valley Duo Release APK ($cleanVer / code $versionCode) ==="
# Always start from an empty work folder. Leftovers from an earlier build can give an APK that builds fine but crashes
# as soon as it opens. The old folder is set aside, not deleted.
$work = "$repo\src\ValleyDuo.Android\obj\Release"
if (Test-Path $work) { Move-Item $work "$work-old-$(Get-Date -Format yyyyMMdd-HHmmss)" -ErrorAction Stop }
& $dotnet build "$repo\src\ValleyDuo.Android\ValleyDuo.Android.csproj" -c Release `
    -p:ApplicationDisplayVersion="$cleanVer" `
    -p:ApplicationVersion="$versionCode" `
    -p:AndroidSdkDirectory="$AndroidSdk" `
    -p:JavaSdkDirectory="$JavaHome"
if ($LASTEXITCODE -ne 0) { exit $LASTEXITCODE }

$apk = Get-ChildItem "$repo\src\ValleyDuo.Android\bin\Release" -Recurse -Filter "*-Signed.apk" | Select-Object -First 1
$outDir = "$repo\out"
New-Item -ItemType Directory -Force -Path $outDir | Out-Null
$destApk = "$outDir\ValleyDuo-$cleanVer.apk"
Copy-Item $apk.FullName $destApk -Force
$hash = (Get-FileHash $destApk -Algorithm SHA256).Hash.ToLowerInvariant()
Set-Content -Path "$destApk.sha256" -Value "$hash  ValleyDuo-$cleanVer.apk"

Write-Host ""
Write-Host "SUCCESS: $destApk"
Write-Host "SHA-256: $hash"
