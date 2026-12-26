#requires -Version 7.0
<#
.SYNOPSIS
    Signs the OpenAvalon packages and symbol packages of a publish run and pushes them to nuget.org.

.DESCRIPTION
    Nothing is built here. The script
      1. downloads the .nupkg and .snupkg files of one publish run from its artifact openavalon-feed (GitHub Packages keeps
         no symbol packages; the artifact is kept for 90 days, and those of the runs before 218 have no .snupkg),
      2. author-signs copies of them with the code signing certificate in CurrentUser\My,
      3. checks that signing added the signature and changed nothing else,
      4. checks that every dependency is on nuget.org,
      5. with -Push, pushes them to nuget.org, each symbol package after its package, OpenAvalon.Sdk last.

    Without -Push it stops after step 4. A nuget.org version cannot be replaced or deleted, only unlisted.
    Running it again is safe: packages already signed from the same bits are reused, and packages already
    on nuget.org are skipped.

    Downloading needs the GitHub CLI, signed in (gh auth login).
    Pushing uses NUGET_API_KEY, else the key stored with nuget setapikey (as Obfuscar does), else asks for one. The first push of a new package id needs a key
    that may push new packages.

.EXAMPLE
    ./dist.publish2nugetdotorg.ps1 -Run 188
    Downloads, signs and checks 12.0.0-preview.188.

.EXAMPLE
    ./dist.publish2nugetdotorg.ps1 -Run 188 -Push
    Does the same, then pushes to nuget.org.
#>
[CmdletBinding()]
param(
    # Run number of "Publish LibreWPF GitHub Packages" (the 188 in 12.0.0-preview.188).
    [Parameter(Mandatory)] [int]$Run,
    # The full package version, once it is no longer 12.0.0-preview.<run>.
    [string]$Version = "12.0.0-preview.$Run",
    # Common name of the signing certificate; needed only when CurrentUser\My holds more than one valid one.
    [string]$CertificateSubject,
    # Download and check only; needs no certificate.
    [switch]$SkipSign,
    [switch]$Push
)

$ErrorActionPreference = 'Stop'
$PSNativeCommandUseErrorActionPreference = $false
$ProgressPreference = 'SilentlyContinue'

if ($SkipSign -and $Push) { throw '-SkipSign and -Push exclude each other: only signed packages are pushed.' }

# In push order: a package comes after the ones it depends on, then the SDK, which references them all, and last the
# templates, which name the SDK.
# Keep in step with tools/publish-openavalon-packages.sh.
$packageIds = @(
    'OpenAvalon.Runtime', 'OpenAvalon.Wpf', 'OpenAvalon.WinForms', 'OpenAvalon.WindowsFormsIntegration',
    'OpenAvalon.Xaml.SourceGenerator', 'OpenAvalon.iOS', 'OpenAvalon.Android', 'OpenAvalon.Browser', 'OpenAvalon.Sdk',
    'OpenAvalon.Templates'
)
# Native libraries or templates only: no symbol package.
$nativeOnly = @('OpenAvalon.iOS', 'OpenAvalon.Android', 'OpenAvalon.Templates')
$files = @(foreach ($id in $packageIds) {
    "$id.$Version.nupkg"
    if ($id -notin $nativeOnly) { "$id.$Version.snupkg" }
})
$timestamper = 'http://timestamp.digicert.com'
$nugetOrg = 'https://api.nuget.org/v3/index.json'
$root = Join-Path $PSScriptRoot "artifacts/nugetdotorg/$Version"
$unsignedDir = Join-Path $root 'unsigned'
$signedDir = Join-Path $root 'signed'

function Read-Manifest([string]$Path) {
    $archive = [IO.Compression.ZipFile]::OpenRead($Path)
    try {
        $entry = $archive.Entries | Where-Object { $_.FullName -like '*.nuspec' -and $_.FullName -notlike '*/*' } | Select-Object -First 1
        if (-not $entry) { throw "$Path has no nuspec." }
        $reader = [IO.StreamReader]::new($entry.Open())
        try { return ([xml]$reader.ReadToEnd()).package.metadata } finally { $reader.Dispose() }
    } finally { $archive.Dispose() }
}

# Name and SHA-256 of every file in the package except the signature.
function Get-ContentList([string]$Path) {
    $archive = [IO.Compression.ZipFile]::OpenRead($Path)
    try {
        $archive.Entries | Where-Object FullName -ne '.signature.p7s' | ForEach-Object {
            $stream = $_.Open()
            try { "$($_.FullName) $([Convert]::ToHexString([Security.Cryptography.SHA256]::HashData($stream)))" }
            finally { $stream.Dispose() }
        } | Sort-Object -CaseSensitive
    } finally { $archive.Dispose() }
}

function Test-SameContent([string]$Left, [string]$Right) {
    ((Get-ContentList $Left) -join "`n") -ceq ((Get-ContentList $Right) -join "`n")
}

# Verifies the signature and that it was made with the given certificate.
function Test-Signature([string]$Path, [string]$Fingerprint) {
    $script:verifyOutput = & dotnet nuget verify --all $Path --certificate-fingerprint $Fingerprint 2>&1 | Out-String
    return $LASTEXITCODE -eq 0
}

function Test-OnNuGetOrg([string]$Id, [string]$PackageVersion) {
    $uri = "https://api.nuget.org/v3-flatcontainer/$($Id.ToLowerInvariant())/$($PackageVersion.ToLowerInvariant())/$($Id.ToLowerInvariant()).nuspec"
    $response = Invoke-WebRequest $uri -Method Head -SkipHttpErrorCheck -MaximumRetryCount 3 -RetryIntervalSec 2
    if ($response.StatusCode -notin 200, 404) { throw "nuget.org answered $($response.StatusCode) for $uri." }
    return $response.StatusCode -eq 200
}

# --- 1. Download --------------------------------------------------------------------------------------------------
$workflow = 'publish-librewpf-github-packages.yml'
$runs = gh run list --repo lextudio/openavalon --workflow $workflow --limit 200 --json number,databaseId,conclusion,headSha
if ($LASTEXITCODE -ne 0) { throw 'The GitHub CLI could not list the publish runs: is it signed in (gh auth login)?' }
$publishRun = $runs | ConvertFrom-Json | Where-Object number -eq $Run
if (-not $publishRun) { throw "Run #$Run is not among the last 200 runs of $workflow." }
if ($publishRun.conclusion -ne 'success') { throw "Run #$Run did not succeed: '$($publishRun.conclusion)'." }

# Always a fresh download: re-running a publish run replaces its packages under the same version.
if (Test-Path -LiteralPath $unsignedDir) { Remove-Item -LiteralPath $unsignedDir -Recurse -Force }
New-Item -ItemType Directory -Force -Path $unsignedDir, $signedDir | Out-Null
Write-Host "Downloading $($files.Count) packages at $Version from run #$Run."
gh run download $publishRun.databaseId --repo lextudio/openavalon --name openavalon-feed --dir $unsignedDir
if ($LASTEXITCODE -ne 0) { throw "Could not download the artifact openavalon-feed of run #$Run (it is kept for 90 days)." }
$difference = Compare-Object $files @(Get-ChildItem -LiteralPath $unsignedDir -File -Recurse | ForEach-Object Name)
if ($difference) { throw "The artifact does not hold the expected files: $(($difference | ForEach-Object { "$($_.SideIndicator) $($_.InputObject)" }) -join ', ')." }

$commits = @($publishRun.headSha)
$dependencies = @()
foreach ($file in $files) {
    $path = Join-Path $unsignedDir $file
    $manifest = Read-Manifest $path
    if ("$($manifest.id).$($manifest.version)" -ne [IO.Path]::GetFileNameWithoutExtension($file)) { throw "$path contains $($manifest.id) $($manifest.version)." }
    $commits += $manifest.repository.commit
    $dependencies += $manifest.SelectNodes("//*[local-name()='dependency']") |
        ForEach-Object { [pscustomobject]@{ Id = $_.id; Version = $_.version.Trim('[', ']', '(', ')').Split(',')[0].Trim() } }
    Write-Host ("  {0} ({1:n1} MB)" -f $file, ((Get-Item -LiteralPath $path).Length / 1MB))
}

$commits = @($commits | Sort-Object -Unique)
if ($commits.Count -ne 1) { throw "The packages come from different commits: $($commits -join ', ')." }
Write-Host "All packages were built from openavalon $($commits[0])."

# --- 2. Dependencies ----------------------------------------------------------------------------------------------
# A dependency that exists only on GitHub Packages would leave the nuget.org packages impossible to restore.
$missing = foreach ($dependency in $dependencies | Sort-Object Id, Version -Unique) {
    if ($dependency.Id -in $packageIds) {
        if ($dependency.Version -ne $Version) { "$($dependency.Id) $($dependency.Version) (this set is $Version)" }
    } elseif (-not (Test-OnNuGetOrg $dependency.Id $dependency.Version)) { "$($dependency.Id) $($dependency.Version)" }
}
if ($missing) { throw "Dependencies missing from nuget.org: $($missing -join '; ')." }
Write-Host 'Every dependency is in this set or on nuget.org.'

if ($SkipSign) { Write-Host "Unsigned packages: $unsignedDir"; return }

# --- 3. Sign ------------------------------------------------------------------------------------------------------
$now = Get-Date
$certificates = @(Get-ChildItem Cert:\CurrentUser\My -CodeSigningCert |
    Where-Object { $_.HasPrivateKey -and $_.NotBefore -le $now -and $_.NotAfter -gt $now -and
        (-not $CertificateSubject -or $_.GetNameInfo('SimpleName', $false) -eq $CertificateSubject) })
if (-not $certificates) { throw 'No matching valid code signing certificate in CurrentUser\My. Is the token plugged in?' }
# A renewed certificate sits beside the old one under the same name: take the one that lasts longest.
if (@($certificates | ForEach-Object { $_.GetNameInfo('SimpleName', $false) } | Sort-Object -Unique).Count -gt 1) {
    throw 'CurrentUser\My has code signing certificates with different names: choose one with -CertificateSubject.'
}
$certificate = $certificates | Sort-Object NotAfter -Descending | Select-Object -First 1
$fingerprint = $certificate.GetCertHashString([Security.Cryptography.HashAlgorithmName]::SHA256)
Write-Host "Signing with $($certificate.Subject), valid until $($certificate.NotAfter.ToString('yyyy-MM-dd'))."

$toSign = @(foreach ($file in $files) {
    $signed = Join-Path $signedDir $file
    if ((Test-Path -LiteralPath $signed) -and (Test-Signature $signed $fingerprint) -and
        (Test-SameContent (Join-Path $unsignedDir $file) $signed)) {
        Write-Host "  $file is already signed."
    } else {
        Remove-Item -LiteralPath $signed -Force -ErrorAction Ignore
        $file
    }
})
if ($toSign) {
    # One process signs them all: a hardware token asks for its PIN per process, not per package.
    $paths = @($toSign | ForEach-Object { Join-Path $unsignedDir $_ })
    & dotnet nuget sign @paths --output $signedDir --certificate-fingerprint $fingerprint --timestamper $timestamper | Out-Host
    if ($LASTEXITCODE -ne 0) { throw 'Signing failed. Run the same command again to continue: packages already signed are reused.' }
}
foreach ($file in $toSign) {
    $signed = Join-Path $signedDir $file
    if (-not (Test-Signature $signed $fingerprint)) { throw "The signature of $signed does not verify:`n$verifyOutput" }
    if (-not (Test-SameContent (Join-Path $unsignedDir $file) $signed)) { throw "Signing changed the contents of $file." }
    Write-Host "  $file signed and verified."
}
Write-Host "Signed packages: $signedDir"

# --- 4. Push ------------------------------------------------------------------------------------------------------
if (-not $Push) {
    Write-Host 'Nothing was pushed. Run again with -Push to publish these packages to nuget.org.'
    return
}

# dotnet finds the key itself, in NUGET_API_KEY or in the user's NuGet.Config (nuget setapikey stores it there,
# encrypted), so it never appears on the command line. Only the presence of a stored key is checked here.
$userConfig = Join-Path $env:APPDATA 'NuGet/NuGet.Config'
$hasStoredKey = (Test-Path -LiteralPath $userConfig) -and
    $null -ne ([xml](Get-Content -LiteralPath $userConfig -Raw)).SelectSingleNode("/configuration/apikeys/add[@key='https://www.nuget.org']")
$oldSymbolKey = $env:NUGET_SYMBOL_API_KEY
$askedForKey = [string]::IsNullOrWhiteSpace($env:NUGET_API_KEY) -and -not $hasStoredKey
try {
    if ($askedForKey) {
        $env:NUGET_API_KEY = Read-Host 'nuget.org API key' -MaskInput
        if ([string]::IsNullOrWhiteSpace($env:NUGET_API_KEY)) { throw 'No nuget.org API key.' }
    }
    # A symbol package is pushed with a variable of its own, else with the stored key, never with NUGET_API_KEY.
    if ($env:NUGET_API_KEY) { $env:NUGET_SYMBOL_API_KEY = $env:NUGET_API_KEY }
    foreach ($file in $files) {
        Write-Host "Pushing $file"
        # --no-symbols: the symbol package is pushed by its own turn, so a failure names the file that failed.
        $noSymbols = $file.EndsWith('.nupkg') ? @('--no-symbols') : @()
        # Not --skip-duplicate: it takes every 409 for a package that is already there, also a refused reserved ID.
        & dotnet nuget push (Join-Path $signedDir $file) --source $nugetOrg --timeout 1800 @noSymbols 2>&1 | Tee-Object -Variable output | Out-Host
        if ($LASTEXITCODE -ne 0) {
            if ("$output" -notmatch '\b409\b' -or "$output" -match 'reserved') {
                throw "Pushing $file failed. Run the same command again to continue: packages already pushed are skipped."
            }
            Write-Host "Skipped ${file}: nuget.org already has it."
        }
    }
} finally {
    if ($askedForKey) { Remove-Item Env:NUGET_API_KEY -ErrorAction Ignore }
    $env:NUGET_SYMBOL_API_KEY = $oldSymbolKey
}
Write-Host "Pushed $($files.Count) packages at $Version. nuget.org validates them before they are listed."
