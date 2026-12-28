param(
    [Parameter(Mandatory = $true)][string] $SiteRoot,
    [string] $BasePath = '/'
)
$ErrorActionPreference = 'Stop'
$site = (Resolve-Path -LiteralPath $SiteRoot).Path
$info = Get-Content -Raw -Encoding UTF8 -LiteralPath (Join-Path $site 'site-info.json') | ConvertFrom-Json
if ($info.base -ne $BasePath) { throw "Expected base '$BasePath', got '$($info.base)'." }
foreach ($file in @('index.html', '404.html', 'logo.svg', 'favicon.ico', 'apple-touch-icon.png', 'assets/miko.js', 'assets/highlight.js', 'assets/search-index.json', 'demo/index.html', 'demo/logo.svg', 'demo/favicon.ico', 'demo/apple-touch-icon.png', 'demo/_content/Miko.Browser/miko-browser.js', 'demo/_framework/dotnet.js', '.nojekyll')) {
    if (-not (Test-Path -LiteralPath (Join-Path $site $file) -PathType Leaf)) { throw "Missing $file" }
}
# A tag deployment can retain an older playground that only uses Canvas 2D.
$browser = Join-Path $site 'demo/_content/Miko.Browser'
$bootstrap = Get-Content -Raw -LiteralPath (Join-Path $browser 'miko-browser.js')
if ($bootstrap.Contains('./miko-webgl.js') -and !(Test-Path -LiteralPath (Join-Path $browser 'miko-webgl.js') -PathType Leaf)) {
    throw 'The browser host is missing its WebGL module.'
}
$homeHtml = Get-Content -Raw -Encoding UTF8 -LiteralPath (Join-Path $site 'index.html')
if (-not $homeHtml.Contains('href="' + $BasePath + 'demo/"')) { throw 'The homepage must link to the demo under the deployment base.' }
$demoHtml = Get-Content -Raw -Encoding UTF8 -LiteralPath (Join-Path $site 'demo/index.html')
if (-not $demoHtml.Contains('src="_content/Miko.Browser/miko-browser.js"')) { throw 'The demo must load its bootstrap relative to /demo/.' }
if ($demoHtml -match '(?:href|src)="/') { throw 'The demo must not use root-relative URLs; it is deployed under a base path.' }
$framework = Join-Path $site 'demo/_framework'
foreach ($pattern in @('dotnet.native*.wasm', 'dotnet.runtime*.js')) {
    if (-not (Get-ChildItem -LiteralPath $framework -Filter $pattern -File)) {
        throw "The WebAssembly runtime is incomplete: missing $pattern."
    }
}
# An interrupted AOT publish can leave a truncated compressed runtime in the SDK cache.
foreach ($runtime in Get-ChildItem -LiteralPath $framework -Filter 'dotnet.native*.wasm' -File) {
    $compressed = $runtime.FullName + '.br'
    if (![IO.File]::Exists($compressed)) { continue }
    $stream = [IO.Compression.BrotliStream]::new([IO.File]::OpenRead($compressed), [IO.Compression.CompressionMode]::Decompress)
    try {
        if ((Get-FileHash -InputStream $stream).Hash -ne (Get-FileHash -LiteralPath $runtime.FullName).Hash) {
            throw "The compressed WebAssembly runtime is incomplete: $compressed"
        }
    } finally { $stream.Dispose() }
}
if (Test-Path -LiteralPath (Join-Path $site '_framework')) { throw 'Demo runtime files leaked into the documentation root.' }
# A merged deployment must advertise only complete versions with the intended URL prefix.
if (Test-Path -LiteralPath "$site/site-files.json") {
    $versions = @(Get-Content -Raw -LiteralPath "$site/versions.json" | ConvertFrom-Json)
    if ($versions[0].version -cne 'latest') { throw 'Missing latest version.' }
    foreach ($entry in $versions) {
        $prefix = if ($entry.version -eq 'latest') { '' } else { "$($entry.version)/" }
        $directory = "$site/$prefix"
        $metadata = Get-Content -Raw -LiteralPath "${directory}site-info.json" | ConvertFrom-Json
        if ($metadata.version -cne $entry.version -or $metadata.base -cne "$BasePath$prefix" -or
            (Compare-Object $metadata.pages $entry.pages -CaseSensitive)) {
            throw "Invalid version index for $($entry.version)."
        }
        foreach ($path in @('index.html', 'assets/search-index.json', 'demo/index.html', 'demo/_framework/dotnet.js')) {
            if (![IO.File]::Exists("$directory$path")) { throw "Missing $prefix$path" }
        }
        if ($env:MIKO_DOCS_TRANSLATE -eq '1' -and ![IO.File]::Exists("${directory}miko-dos-translation.zip")) {
            throw "Missing translation archive for $($entry.version)."
        }
    }
}
$checked = [Collections.Generic.HashSet[string]]::new([StringComparer]::Ordinal)
foreach ($page in (Get-ChildItem -LiteralPath $site -Filter '*.html' -Recurse | Where-Object { -not $_.FullName.StartsWith((Join-Path $site 'demo') + [IO.Path]::DirectorySeparatorChar) })) {
    $html = Get-Content -Raw -Encoding UTF8 -LiteralPath $page.FullName
    foreach ($match in [regex]::Matches($html, '(?:href|src)="(/[^"#?]*)(?:[?#][^"]*)?"')) {
        $url = [System.Net.WebUtility]::HtmlDecode($match.Groups[1].Value)
        if (!$checked.Add($url)) { continue }
        if (-not $url.StartsWith($BasePath, [StringComparison]::Ordinal)) { throw "URL escaped deployment base in $($page.Name): $url" }
        $relative = [Uri]::UnescapeDataString($url.Substring($BasePath.Length))
        $target = Join-Path $site $relative
        if (Test-Path -LiteralPath $target -PathType Container) { $target = Join-Path $target 'index.html' }
        if (-not (Test-Path -LiteralPath $target -PathType Leaf)) { throw "Broken local URL in $($page.Name): $url" }
    }
}
Write-Output "Verified documentation and WebAssembly deployment at $BasePath ($site)."
