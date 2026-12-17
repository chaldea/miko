# Run from the main checkout. ReleaseRoot is a separate checkout of the tagged commit.
param(
    [string] $Tag,
    [switch] $ResolveOnly,
    [string] $ReleaseRoot,
    [string] $BasePath = '/',
    [string] $SiteUrl = "",
    [string] $Previous = 'artifacts/previous',
    [string] $Output = 'artifacts/dist'
)
$ErrorActionPreference = 'Stop'
$config = Get-Content -Raw -LiteralPath "$PSScriptRoot/Miko.Docs.Web/miko.docs.json" | ConvertFrom-Json
$enabled = @($config.versions | Where-Object { $_.enable -ne $false })
$target = 'latest'
if ($Tag) {
    $matching = @($enabled | Where-Object { $Tag -clike $_.tag })
    if (!$matching.Count) { Write-Host "Skipping unsupported tag $Tag"; return }
    if ($matching.Count -gt 1) { throw "Ambiguous documentation version for tag $Tag." }
    $target = $matching[0].version
}
foreach ($entry in $config.versions) {
    if ($entry.version -cnotmatch '\A[A-Za-z0-9][A-Za-z0-9_-]*\z' -or
        $entry.version -in (@('latest', 'demo', 'assets') + $config.locales)) {
        throw "Invalid version directory: $($entry.version)"
    }
}
if ($ResolveOnly) { return $target }

$Previous = [IO.Path]::GetFullPath($Previous)
$Output = [IO.Path]::GetFullPath($Output)
if (Test-Path -LiteralPath $Output) { throw "Use a fresh output directory: $Output" }
$cacheName = 'miko-dos-translation.zip'
$SiteUrl = $SiteUrl.TrimEnd('/')

function Get-PublishedFile([string] $Path, [string] $Destination) {
    if (!$SiteUrl) { return }
    $response = Invoke-WebRequest "$SiteUrl/$Path" -OutFile $Destination -PassThru -SkipHttpErrorCheck -MaximumRetryCount 2
    if ($response.StatusCode -eq 404) { Remove-Item -LiteralPath $Destination; return }
    if ($response.StatusCode -ne 200) { throw "Could not download $Path (HTTP $($response.StatusCode))." }
}

# Restore only the files owned by each retained version. Never overlay an older
# build onto a fresh one: a removed page or fingerprinted runtime must stay gone.
[IO.Directory]::CreateDirectory($Previous) | Out-Null
$inventory = "$Previous/site-files.json"
if (!(Test-Path -LiteralPath $inventory)) { Get-PublishedFile 'site-files.json' $inventory }
$old = if (Test-Path -LiteralPath $inventory) {
    Get-Content -Raw -LiteralPath $inventory | ConvertFrom-Json -AsHashtable
} else { @{} }

function Copy-PublishedVersion([string] $Prefix, [hashtable] $Files) {
    $source = "$Previous/$Prefix"
    $destination = "$Output/$Prefix"
    foreach ($path in $Files.Keys) {
        if ($path -match '(^|/)\.{1,2}(/|$)|^/|[\\:?#]') { throw "Invalid published path: $path" }
        [IO.Directory]::CreateDirectory([IO.Path]::GetDirectoryName("$destination$path")) | Out-Null
    }
    $Files.Keys | ForEach-Object -Parallel {
        $ErrorActionPreference = 'Stop'
        $file = "$using:destination$_"
        if (Test-Path -LiteralPath "$using:source$_" -PathType Leaf) {
            [IO.File]::Copy("$using:source$_", $file)
        } else {
            $url = "$using:SiteUrl/$using:Prefix" + (($_.Split('/') | ForEach-Object { [uri]::EscapeDataString($_) }) -join '/')
            Invoke-WebRequest $url -OutFile $file -MaximumRetryCount 2
        }
        if ((Get-FileHash -LiteralPath $file).Hash -ne ($using:Files)[$_]) { throw "Published file changed: $file" }
    } -ThrottleLimit 8
}

function Publish-DocsVersion([string] $Name, [string] $Prefix, [string] $Project) {
    $cache = "$Project/obj/miko-translations/$Name"
    $archive = "$Previous/$Prefix$cacheName"
    [IO.Directory]::CreateDirectory([IO.Path]::GetDirectoryName($archive)) | Out-Null
    if (!(Test-Path -LiteralPath $archive)) { Get-PublishedFile "$Prefix$cacheName" $archive }
    if (Test-Path -LiteralPath $archive) {
        if ($old.Contains($Name) -and $old[$Name].Contains($cacheName) -and
            (Get-FileHash -LiteralPath $archive).Hash -ne $old[$Name][$cacheName]) {
            throw "Translation archive does not match the published inventory for $Name."
        }
        [IO.Compression.ZipFile]::ExtractToDirectory($archive, $cache, $true)
    }
    $build = "$Output-build/$Name"
    if (Test-Path -LiteralPath "$build/wwwroot") { throw "Use a fresh publish directory: $build" }
    dotnet publish "$Project/Miko.Docs.Web.csproj" -c Release -o $build "-p:MikoDocsBasePath=$BasePath" "-p:MikoDocsVersion=$Name"
    if ($LASTEXITCODE) { throw "Failed to publish $Name." }
    $site = "$build/wwwroot"
    if (!(Test-Path -LiteralPath $cache) -and $env:MIKO_DOCS_TRANSLATE -eq '1') { throw "Missing translation cache for $Name." }
    if (Test-Path -LiteralPath $cache) {
        [IO.Compression.ZipFile]::CreateFromDirectory($cache, "$site/$cacheName")
    }
    [IO.Directory]::Move($site, "$Output/$Prefix")
}

$files = [ordered]@{}
$menu = foreach ($name in @('latest') + @($enabled | ForEach-Object { $_.version })) {
    $prefix = if ($name -eq 'latest') { '' } else { "$name/" }
    $directory = "$Output/$prefix"
    if ($name -eq $target -or ($name -eq 'latest' -and !$old.Contains('latest'))) {
        # A first deployment triggered by a tag must still build latest from main.
        $project = if ($name -eq 'latest') { "$PSScriptRoot/Miko.Docs.Web" } else {
            (Resolve-Path -LiteralPath "$ReleaseRoot/docs/Miko.Docs.Web").Path
        }
        Publish-DocsVersion $name $prefix $project | Out-Host
        $hashes = [ordered]@{}
        foreach ($file in Get-ChildItem -LiteralPath $directory -Recurse -File) {
            $path = [IO.Path]::GetRelativePath($directory, $file.FullName).Replace('\', '/')
            if ($path -eq 'versions.json') { continue }
            $hashes[$path] = (Get-FileHash -LiteralPath $file.FullName).Hash
        }
        $files[$name] = $hashes
    } elseif ($old.Contains($name)) {
        Copy-PublishedVersion $prefix $old[$name]
        $files[$name] = $old[$name]
    } else {
        continue
    }
    $info = Get-Content -Raw -LiteralPath "$directory/site-info.json" | ConvertFrom-Json
    if ($info.version -cne $name -or $info.base -cne "$BasePath$prefix") { throw "Unexpected version or base path for $name." }
    [pscustomobject]@{version = $name; pages = $info.pages}
}
ConvertTo-Json -InputObject @($menu) -Depth 4 -Compress | Set-Content -LiteralPath "$Output/versions.json"
ConvertTo-Json -InputObject $files -Depth 4 -Compress | Set-Content -LiteralPath "$Output/site-files.json"
New-Item -ItemType File -Force -Path "$Output/.nojekyll" | Out-Null
