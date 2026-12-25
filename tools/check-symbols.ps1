#requires -Version 7.4
<#
.SYNOPSIS
Fails unless every managed assembly in the OpenAvalon packages has its symbols in the .snupkg beside the package.
.DESCRIPTION
nuget.org takes a .snupkg only when each .pdb in it belongs to the .dll of the same path in the .nupkg, and a published
version cannot be repaired. So each assembly needs a portable .pdb with its own id, and each source file that .pdb names
must be inside it or linked to a file that exists in the commit checked out here (openavalon, LibreWPF, LibreWinForms,
ProGPU, PrintingTools or microsoft-ui-xaml). Reference assemblies (ref/), satellites and native libraries have no symbols. Assemblies we do
not compile from source are named below; any other one without symbols is an error.
.EXAMPLE
pwsh tools/check-symbols.ps1 artifacts/openavalon-feed 12.0.0-preview.218
#>
param(
    [Parameter(Mandatory)] [string] $Folder,
    [Parameter(Mandatory)] [string] $Version
)
$ErrorActionPreference = 'Stop'
$root = Split-Path $PSScriptRoot -Parent

# <package id>/<path in the package>: why it has no symbols here. An entry that matches nothing is an error too.
$withoutSymbols = @{
    'OpenAvalon.Runtime/lib/net10.0/Accessibility.dll' = 'assembled from IL, no code'
    'OpenAvalon.Sdk/tools/xsg-fsharp/Microsoft.CodeAnalysis.dll' = 'from the NuGet package of the same name'
    'OpenAvalon.Sdk/tools/xsg-fsharp/Microsoft.CodeAnalysis.CSharp.dll' = 'from the NuGet package of the same name'
}
# WPF's markup compiler writes #line directives that keep the compiler from embedding its .g.cs files (dotnet/wpf#1718).
$markupOutput = '/artifacts/wpf/obj/.+\.g\.cs$'
# Packages without assemblies (native libraries or templates only), and so without a .snupkg.
$nativeOnly = 'OpenAvalon.iOS', 'OpenAvalon.Android', 'OpenAvalon.Templates'

$sourceLinkKind = [guid] 'CC110556-A091-4D38-9FEC-25AB9A351A6A'
$embeddedSourceKind = [guid] '0E8A571B-6926-466E-B4AD-8AB04611F5FE'

# The files of each repository at the commit checked out, by the start of their raw URL.
$sources = @{}
foreach ($pair in @(
        @('lextudio/openavalon', '.'), @('lextudio/LibreWPF', 'LibreWPF'), @('lextudio/ProGPU', 'LibreWPF/external/ProGPU'),
        @('lextudio/librewinforms', 'LibreWPF/external/LibreWinForms'), @('lextudio/PrintingTools', 'LibreWPF/external/PrintingTools'),
        @('wieslawsoltes/microsoft-ui-xaml', 'LibreWPF/external/ProGPU/external/microsoft-ui-xaml'))) {
    $checkout = Join-Path $root $pair[1]
    $commit = git -C $checkout rev-parse HEAD
    if ($LASTEXITCODE -ne 0) { throw "No commit in $checkout." }
    $files = [Collections.Generic.HashSet[string]]::new([StringComparer]::Ordinal)
    foreach ($file in git -C $checkout -c core.quotePath=false ls-tree -r --name-only HEAD) { [void] $files.Add($file) }
    $sources["https://raw.githubusercontent.com/$($pair[0])/$commit/".ToLowerInvariant()] = $files
}

function Read-Entry([IO.Compression.ZipArchiveEntry] $Entry) {
    $memory = [IO.MemoryStream]::new()
    $stream = $Entry.Open()
    try { $stream.CopyTo($memory) } finally { $stream.Dispose() }
    $memory.Position = 0
    , $memory
}

# The URL Source Link gives a document: the longest matching path wins.
function Get-SourceUrl([Collections.IDictionary] $Map, [string] $Document) {
    $best = $null
    foreach ($pattern in $Map.Keys) {
        $start = $pattern.TrimEnd('*')
        if ($Document.StartsWith($start, [StringComparison]::OrdinalIgnoreCase) -and ($null -eq $best -or $start.Length -gt $best.Length)) { $best = $start }
    }
    if ($null -ne $best) { $Map["$best*"].TrimEnd('*') + $Document.Substring($best.Length).Replace('\', '/') }
}

function Test-SourceExists([string] $Url) {
    foreach ($start in $sources.Keys) {
        if ($Url.StartsWith($start, [StringComparison]::OrdinalIgnoreCase)) {
            return $sources[$start].Contains([Uri]::UnescapeDataString($Url.Substring($start.Length)))
        }
    }
    return $false
}

$problems = [Collections.Generic.List[string]]::new()
$used = [Collections.Generic.HashSet[string]]::new()
$packages = @(Get-ChildItem -LiteralPath $Folder -Filter "OpenAvalon.*.$Version.nupkg" | Sort-Object Name)
if ($packages.Count -eq 0) { throw "No OpenAvalon packages at $Version in $Folder." }
foreach ($package in $packages) {
    $id = $package.Name.Substring(0, $package.Name.Length - ".$Version.nupkg".Length)
    $symbolFile = [IO.Path]::ChangeExtension($package.FullName, '.snupkg')
    $hasSymbols = Test-Path -LiteralPath $symbolFile
    if ($id -in $nativeOnly) {
        if ($hasSymbols) { $problems.Add("${id}: a .snupkg, but it is listed as without assemblies") }
    } elseif (-not $hasSymbols) { $problems.Add("${id}: no .snupkg") }

    $zip = [IO.Compression.ZipFile]::OpenRead($package.FullName)
    $symbols = $hasSymbols ? [IO.Compression.ZipFile]::OpenRead($symbolFile) : $null
    try {
        $expected = [Collections.Generic.HashSet[string]]::new([StringComparer]::Ordinal)
        $checked = $linked = $embedded = $markup = 0
        foreach ($entry in $zip.Entries) {
            $path = $entry.FullName
            if ($path.EndsWith('.pdb')) { $problems.Add("${id}: $path is in the .nupkg") }
            if (-not $path.EndsWith('.dll') -or $path.EndsWith('.resources.dll') -or $path -match '^(ref|runtimes)/') { continue }
            if ($withoutSymbols.ContainsKey("$id/$path")) { [void] $used.Add("$id/$path"); continue }

            $image = [Reflection.PortableExecutable.PEReader]::new((Read-Entry $entry))
            if (-not $image.HasMetadata) { $problems.Add("${id}: $path is not a managed assembly"); continue }
            $directory = $image.ReadDebugDirectory()
            if ($directory | Where-Object Type -eq 'EmbeddedPortablePdb') { $problems.Add("${id}: the symbols of $path are embedded in it") }
            $codeView = $directory | Where-Object Type -eq 'CodeView' | Select-Object -First 1
            $pdbPath = [IO.Path]::ChangeExtension($path, '.pdb')
            [void] $expected.Add($pdbPath)
            $pdb = $symbols ? $symbols.GetEntry($pdbPath) : $null
            if (-not $pdb) { $problems.Add("${id}: no symbols for $path"); continue }
            if (-not $codeView) { $problems.Add("${id}: $path names no symbols"); continue }

            $reader = [Reflection.Metadata.MetadataReaderProvider]::FromPortablePdbStream((Read-Entry $pdb)).GetMetadataReader()
            # The id is the guid and the time stamp that the assembly's CodeView entry names.
            $pdbId = [byte[]] [Linq.Enumerable]::ToArray($reader.DebugMetadataHeader.Id)
            if ([guid]::new([byte[]] $pdbId[0..15]) -ne $image.ReadCodeViewDebugDirectoryData($codeView).Guid -or
                [BitConverter]::ToUInt32($pdbId, 16) -ne $codeView.Stamp) {
                $problems.Add("${id}: the symbols of $path belong to another build")
                continue
            }

            $map = @{}
            $inside = [Collections.Generic.HashSet[int]]::new()
            foreach ($handle in $reader.CustomDebugInformation) {
                $information = $reader.GetCustomDebugInformation($handle)
                $kind = $reader.GetGuid($information.Kind)
                if ($kind -eq $sourceLinkKind) {
                    $map = ([Text.Encoding]::UTF8.GetString($reader.GetBlobBytes($information.Value)) | ConvertFrom-Json -AsHashtable).documents
                } elseif ($kind -eq $embeddedSourceKind) {
                    [void] $inside.Add([Reflection.Metadata.Ecma335.MetadataTokens]::GetRowNumber($information.Parent))
                }
            }
            $lost = [Collections.Generic.List[string]]::new()
            foreach ($handle in $reader.Documents) {
                if ($inside.Contains([Reflection.Metadata.Ecma335.MetadataTokens]::GetRowNumber([Reflection.Metadata.EntityHandle] $handle))) { $embedded++; continue }
                $document = $reader.GetString($reader.GetDocument($handle).Name)
                if ($document -match $markupOutput) { $markup++; continue }
                $url = Get-SourceUrl $map $document
                if ($url -and (Test-SourceExists $url)) { $linked++ } else { $lost.Add("$document -> $($url ?? 'no link')") }
            }
            if ($lost.Count) { $problems.Add("${id}: $path has $($lost.Count) source files that are neither inside its symbols nor in a commit: $(($lost | Select-Object -First 3) -join '; ')") }
            $checked++
        }
        if ($symbols) {
            foreach ($entry in $symbols.Entries) {
                if ($entry.FullName.EndsWith('.pdb') -and -not $expected.Contains($entry.FullName)) { $problems.Add("${id}: $($entry.FullName) in the .snupkg has no assembly") }
            }
        }
        Write-Host "${id}: $checked assemblies with symbols, $linked sources linked, $embedded inside, $markup from the markup compiler left out"
    } finally { $zip.Dispose(); if ($symbols) { $symbols.Dispose() } }
}
foreach ($entry in $withoutSymbols.Keys) { if (-not $used.Contains($entry)) { $problems.Add("$entry is listed as an assembly without symbols, but no package has it") } }
if ($problems.Count) { $problems | ForEach-Object { Write-Host "ERROR: $_" }; exit 1 }
Write-Host "All $($packages.Count) packages have their symbols."
