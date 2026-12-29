# Builds, checks, uploads and publishes the version set in ValleyDuo.Android.csproj.
# Run it with "Release Valley Duo.cmd". Nothing goes public until every check passes and you type YES.
param(
    [string]$Repo = "1738cordless/ValleyDuo",
    [string]$AndroidSdk = "D:\Orginized\MintAndroidSDK\sdk",
    [string]$JavaHome = "D:\Orginized\jdk-21\jdk-21.0.13.1+2",
    [switch]$SkipBuild,
    [switch]$Yes   # the go-ahead was already given, so don't ask
)
$ErrorActionPreference = "Continue"
$root = Split-Path -Parent $PSScriptRoot
Set-Location $root

# The certificate every public release since 0.12 is signed with. Android refuses an update signed by any other.
$PermanentCert = "F16BEAB22009B44136BEF8C3C667F334569778D1D9BDA08746A1CF019150536B"
$PackageId = "com.cordless.valleyduo"

function Stop-Release([string]$why) {
    Write-Host ""
    Write-Host "STOPPED: $why" -ForegroundColor Red
    Write-Host "Nothing was published. Copy the text in this window and send it to Claude."
    exit 1
}
function Step([string]$text) { Write-Host ""; Write-Host "== $text" -ForegroundColor Cyan }
function Find-Tool([string]$folder, [string]$name) {
    foreach ($n in @("$name.exe", $name)) {
        $hit = Get-ChildItem -Path $folder -Recurse -File -Filter $n -ErrorAction SilentlyContinue | Sort-Object FullName | Select-Object -Last 1
        if ($hit) { return $hit.FullName }
    }
    return $null
}

# ---- 1. Is everything in place? ----
Step "Checking your PC"
$csproj = [IO.File]::ReadAllText((Join-Path $root "src/ValleyDuo.Android/ValleyDuo.Android.csproj"))
if ($csproj -notmatch '<ApplicationDisplayVersion>([0-9.]+)</ApplicationDisplayVersion>') { Stop-Release "Could not read the version number." }
$version = $Matches[1]
$parts = $version.Split('.')
$expectedCode = ([int]$parts[0] * 1000) + [int]$parts[1]
$notesFile = Join-Path $root "scripts/release-notes/$version.md"
if (-not (Test-Path $notesFile)) { Stop-Release "Release notes for $version are missing." }
if (-not (Get-Command git -ErrorAction SilentlyContinue)) { Stop-Release "Git was not found." }
$branch = (git rev-parse --abbrev-ref HEAD | Out-String).Trim()
if ($branch -ne "main") { Stop-Release "This folder is on branch '$branch', not main." }
$keytool = Find-Tool (Join-Path $JavaHome "bin") "keytool"
if (-not $keytool) { Stop-Release "keytool was not found in $JavaHome." }
$aapt2 = Find-Tool (Join-Path $AndroidSdk "build-tools") "aapt2"
if (-not $aapt2) { Stop-Release "aapt2 was not found in $AndroidSdk." }
git fetch origin main
if ($LASTEXITCODE -ne 0) { Stop-Release "Could not reach GitHub." }
$behind = (git rev-list --count HEAD..origin/main | Out-String).Trim()
if ($behind -ne "0") { Stop-Release "GitHub has $behind change(s) this folder does not have." }
$tagOnline = (git ls-remote --tags origin "refs/tags/$version" | Out-String).Trim()
if ($tagOnline) { Stop-Release "Version $version is already released." }
Write-Host "Version $version, ready."

# ---- 2. Build ----
$apk = Join-Path $root "out/ValleyDuo-$version.apk"
$sha = "$apk.sha256"
if (-not $SkipBuild) {
    Step "Building Valley Duo $version (this takes a few minutes)"
    New-Item -ItemType Directory -Force -Path (Join-Path $root "out") | Out-Null
    foreach ($old in @($apk, $sha)) { if (Test-Path $old) { Remove-Item $old -Force } }
    cmd /c "powershell -NoProfile -ExecutionPolicy Bypass -File scripts\build-release.ps1 -Version $version > out\build-log.txt 2>&1"
    if ($LASTEXITCODE -ne 0) {
        Get-Content (Join-Path $root "out/build-log.txt") -Tail 25 | ForEach-Object { Write-Host $_ }
        Stop-Release "The build failed. The full details are in out\build-log.txt."
    }
}
if (-not (Test-Path $apk)) { Stop-Release "The build finished but there is no APK." }

# ---- 3. Will it install cleanly over what people have now? ----
Step "Checking the APK"
$cert = (& $keytool -printcert -jarfile $apk | Out-String)
if ($cert -notmatch 'SHA256:\s*([0-9A-Fa-f:]{95})') { Stop-Release "The APK is not signed." }
if (($Matches[1] -replace ':', '').ToUpperInvariant() -ne $PermanentCert) { Stop-Release "The APK is signed with a different key, so it could not update the installed app." }
Write-Host "  OK  same signing key as the current release"

$badge = (& $aapt2 dump badging $apk | Out-String)
if ($badge -notmatch "package: name='([^']+)' versionCode='(\d+)' versionName='([^']+)'") { Stop-Release "Could not read the APK's version." }
if ($Matches[1] -ne $PackageId) { Stop-Release "Wrong app ID: $($Matches[1])." }
if ($Matches[3] -ne $version) { Stop-Release "The APK says it is $($Matches[3]), not $version." }
if ([int]$Matches[2] -ne $expectedCode) { Stop-Release "Wrong version code: $($Matches[2]), expected $expectedCode." }
Write-Host "  OK  $PackageId $version (code $expectedCode)"

Add-Type -AssemblyName System.IO.Compression.FileSystem
$zip = [System.IO.Compression.ZipFile]::OpenRead($apk)
try {
    $names = @($zip.Entries | ForEach-Object { $_.FullName })
} finally { $zip.Dispose() }
$deps = @($names | Where-Object { $_ -like "assets/smapi-internal/patch-deps/*.dll" }).Count
if ($deps -lt 28) { Stop-Release "The APK has only $deps of 28 mod helper files." }
foreach ($need in @("assets/bundled-mods/ValleyDuo.zip", "assets/smapi-internal.zip", "assets/cinderbox-pack.zip", "assets/licenses/THIRD-PARTY-NOTICES.txt", "assets/licenses/LGPL-3.0.txt", "lib/arm64-v8a/libassembly-store.so", "lib/arm64-v8a/libmonosgen-2.0.so", "lib/arm64-v8a/libopenal.so")) {
    if ($names -notcontains $need) { Stop-Release "The APK is missing $need." }
}
Write-Host "  OK  the dual-screen mod, SMAPI and all $deps helper files are inside"

$hash = (Get-FileHash $apk -Algorithm SHA256).Hash.ToLowerInvariant()
if (-not (Test-Path $sha) -or -not ([IO.File]::ReadAllText($sha).StartsWith($hash))) { Stop-Release "The checksum file does not match the APK." }
Write-Host "  OK  checksum matches"

# ---- 4. Last look ----
Write-Host ""
Write-Host "Valley Duo $version is built and passed every check." -ForegroundColor Green
if ($Yes) { $answer = "YES" }
else {
    Write-Host "Best to try it now: install out\ValleyDuo-$version.apk on your handheld, then come back to this window."
    Write-Host "Publishing offers it to everyone who has the app."
    $answer = Read-Host "Type YES to upload the code and publish the release (anything else stops here)"
}
if ("$answer".Trim().ToUpperInvariant() -ne "YES") {
    Write-Host "Nothing was published. Run this again whenever you are ready."
    exit 0
}

# ---- 5. Upload the code ----
Step "Uploading the code to GitHub"
git add src scripts README.md "Build Valley Duo.cmd" "Release Valley Duo.cmd"
if ($LASTEXITCODE -ne 0) { Stop-Release "Git could not add the changes." }
git diff --cached --quiet
if ($LASTEXITCODE -ne 0) {
    $title = (Get-Content $notesFile -TotalCount 1) -replace '^#+\s*', ''
    # From a file, because Windows PowerShell breaks a title that contains quotes.
    $titleFile = Join-Path $root "out/commit-title.txt"
    [IO.File]::WriteAllText($titleFile, "$title`n")
    git commit -q -F "$titleFile"
    if ($LASTEXITCODE -ne 0) { Stop-Release "Git could not save the changes." }
}
git push origin main
if ($LASTEXITCODE -ne 0) { Stop-Release "The upload failed. If a sign-in window opened, sign in and run this again." }

# ---- 6. Publish ----
Step "Publishing release $version"
$page = "https://github.com/$Repo/releases"
$gh = Get-Command gh -ErrorAction SilentlyContinue
if ($gh) {
    gh release create $version $apk $sha --repo $Repo --target main --title "Valley Duo $version" --notes-file $notesFile
    if ($LASTEXITCODE -eq 0) {
        Write-Host ""
        Write-Host "Done. Valley Duo $version is live: $page/tag/$version" -ForegroundColor Green
        exit 0
    }
    Write-Host "GitHub's own tool could not publish it, so finish in the browser."
}
$body = [Uri]::EscapeDataString([IO.File]::ReadAllText($notesFile))
$url = "$page/new?tag=$version&target=main&title=" + [Uri]::EscapeDataString("Valley Duo $version") + "&body=$body"
Write-Host ""
Write-Host "The code is uploaded. One step left, in the two windows that just opened:" -ForegroundColor Yellow
Write-Host "  1. Drag BOTH of these files from the folder onto the GitHub page:"
Write-Host "       ValleyDuo-$version.apk"
Write-Host "       ValleyDuo-$version.apk.sha256"
Write-Host "  2. Wait for both to finish uploading, then press 'Publish release'."
Start-Process $url
Start-Process (Join-Path $root "out")
exit 0
