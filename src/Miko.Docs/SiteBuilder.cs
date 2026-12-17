// The Chaldea licenses this file to you under the MIT license.
// See the LICENSE file in the project root for more information.
using System.Text;
using System.Text.RegularExpressions;
using System.Net;
using System.Text.Json;

namespace Miko.Docs;

public sealed record BuildResult(string OutputDirectory, int PageCount, SiteConfig Config);
internal sealed record SitePage(string Source, string Url, string Output, MarkdownPage Content);

public sealed class SiteBuilder(bool translate, string? endpoint, string? model, string version)
{
    public SiteBuilder() : this(false, null, null) { }
    public SiteBuilder(bool translate, string? endpoint, string? model) : this(translate, endpoint, model, "latest") { }

    private const string Manifest = ".miko-manifest.json";

    public BuildResult Build(string projectDirectory, string outputDirectory, string? basePath = null)
    {
        projectDirectory = Path.GetFullPath(projectDirectory);
        outputDirectory = Path.GetFullPath(outputDirectory);
        var config = SiteConfig.Load(projectDirectory);
        if (basePath is not null)
        {
            config.Base = basePath;
            config.Validate();
        }
        var root = config.Base;
        if (version != "latest")
        {
            if (!config.Versions.Any(entry => entry.Enable && entry.Version == version))
                throw new InvalidDataException($"Unknown or disabled documentation version: {version}");
            config.Base += version + "/";
        }
        var sourceDirectory = Paths.Within(projectDirectory, config.SrcDir);
        if (!Directory.Exists(sourceDirectory)) throw new DirectoryNotFoundException($"Documentation directory not found: {sourceDirectory}");
        if (Paths.Contains(sourceDirectory, outputDirectory) || Paths.Contains(outputDirectory, sourceDirectory) || Paths.Contains(outputDirectory, projectDirectory))
            throw new InvalidDataException("The output directory must be separate from source files and cannot contain the project directory.");
        Paths.NoLinks(sourceDirectory);
        Paths.NoLinks(outputDirectory);
        var renderer = new MarkdownRenderer();
        var files = EnumerateSource(sourceDirectory).OrderBy(path => path, StringComparer.Ordinal).ToArray();
        var pages = new List<SitePage>();
        foreach (var file in files.Where(file => file.EndsWith(".md", StringComparison.OrdinalIgnoreCase)))
        {
            var source = Path.GetRelativePath(sourceDirectory, file).Replace('\\', '/');
            if (source.StartsWith("public/", StringComparison.Ordinal)) continue;
            try
            {
                var content = renderer.Render(File.ReadAllText(file), config, source);
                var stem = source[..^3];
                var output = source == "404.md" ? "404.html" : config.CleanUrls && Path.GetFileName(stem) != "index" ? stem + "/index.html" : stem + ".html";
                pages.Add(new SitePage(source, Urls.Resolve("/" + source, config), output, content));
            }
            catch (Exception ex) when (ex is InvalidDataException or JsonException)
            { throw new InvalidDataException($"{source}: {ex.Message}", ex); }
        }
        if (pages.Count == 0) throw new InvalidDataException($"No Markdown pages found in {sourceDirectory}.");

        // Build everything in memory first: invalid input must leave the previous working site intact.
        var generated = new System.Collections.Concurrent.ConcurrentDictionary<string, byte[]>(StringComparer.OrdinalIgnoreCase);
        void Add(string path, byte[] data)
        {
            if (!generated.TryAdd(path, data)) throw new InvalidDataException($"Output collision: {path}. Check page names and public assets.");
        }
        void Text(string path, string data) => Add(path, Encoding.UTF8.GetBytes(data));
        var locales = translate || config.Translation.Enabled || Environment.GetEnvironmentVariable("MIKO_DOCS_TRANSLATE") == "1"
            ? config.Locales : [];
        var cache = config.Versions.Length == 0 ? "obj/miko-translations" : $"obj/miko-translations/{version}";
        var translator = new SiteTranslation(Paths.Within(projectDirectory, cache), config.Translation, endpoint, model);
        var labels = SiteConfig.Flatten(config.ThemeConfig.Nav.Concat(config.ThemeConfig.Sidebar))
            .Select(item => item.Text.Trim()).Where(label => label.Any(char.IsLetter)).ToArray();
        var navigation = locales.ToDictionary(locale => locale, locale => translator.TranslateNavigation(labels, config.Lang, locale));
        var routes = pages.Select(page => page.Url).ToHashSet(StringComparer.Ordinal);
        var sidebarRoutes = pages.Where(page => page.Content.Layout == "doc" && page.Content.Sidebar)
            .Select(page => page.Url).ToHashSet(StringComparer.Ordinal);
        var search = new System.Collections.Concurrent.ConcurrentBag<(string Locale, string Title, string Url, string Body)>();
        // Insert version labels after translation and link rewriting, including on the default 404.
        string WithVersion(string html, string language)
        {
            var label = language.StartsWith("zh", StringComparison.OrdinalIgnoreCase) ? "文档版本" : "Documentation version";
            var menu = config.Versions.Length == 0 ? "" : $$"""
                <details class="version-menu" data-root="{{root}}" data-version="{{version}}"><summary aria-label="{{label}} {{version}}">{{version}}<span class="caret-icon" aria-hidden="true"></span></summary><div><a href="{{root}}">latest</a></div></details>
                """;
            return html.Replace("<!--version-menu-->", menu, StringComparison.Ordinal);
        }

        void RenderPage(SitePage page)
        {
            var original = HtmlTemplate.Render(page, pages, config, sidebarRoutes);
            string WithSwitcher(string html, string current)
            {
                var menu = new StringBuilder();
                if (locales.Length > 0)
                {
                    menu.Append("<details class=\"language-menu\"><summary aria-label=\"")
                        .Append(MarkdownRenderer.E(LanguageName(current)))
                        .Append("\"><svg width=\"20\" height=\"20\" viewBox=\"0 0 24 24\" fill=\"none\" stroke=\"currentColor\" stroke-width=\"1.7\" aria-hidden=\"true\"><path d=\"M2 5h13M8 2v3M12 5c-1 5-4 9-9 12M4 8c1 3 4 6 7 8M13 21l4.5-12L22 21M15 17h5\"/></svg><span class=\"caret-icon\" aria-hidden=\"true\"></span></summary><div>");
                    foreach (var language in locales.Prepend(config.Lang).OrderByDescending(language => language == current))
                    {
                        var url = config.Base + (language == config.Lang ? "" : language + "/") + page.Url[config.Base.Length..];
                        var tag = MarkdownRenderer.E(language);
                        menu.Append($"<a lang=\"{tag}\" hreflang=\"{tag}\" href=\"{MarkdownRenderer.E(url)}\"")
                            .Append(language == current ? " aria-current=\"page\"" : "")
                            .Append('>').Append(MarkdownRenderer.E(LanguageName(language))).Append("</a>");
                    }
                    menu.Append("</div></details>");
                }
                return WithVersion(html, current).Replace("<!--language-menu-->", menu.ToString(), StringComparison.Ordinal);
            }
            Text(page.Output, WithSwitcher(original, config.Lang));
            foreach (var locale in locales)
            {
                var localized = translator.Translate(original, page.Source, config.Lang, locale, navigation[locale]);
                localized = localized.Replace($"<html lang=\"{MarkdownRenderer.E(config.Lang)}\">", $"<html lang=\"{locale}\">");
                localized = Regex.Replace(localized, "href=\"([^\"#?]+)([#?][^\"]*)?\"", match =>
                {
                    var url = match.Groups[1].Value;
                    return routes.Contains(System.Net.WebUtility.HtmlDecode(url))
                        ? $"href=\"{config.Base}{locale}/{url[config.Base.Length..]}{match.Groups[2].Value}\"" : match.Value;
                });
                localized = localized.Replace($"name=\"miko-base\" content=\"{config.Base}\"", $"name=\"miko-base\" content=\"{config.Base}{locale}/\"");
                if (config.ThemeConfig.Search && page.Source != "404.md")
                {
                    var title = WebUtility.HtmlDecode(Regex.Match(localized, @"<title>(.*?)</title>", RegexOptions.Singleline).Groups[1].Value);
                    var body = Regex.Match(localized, @"<main\b[^>]*>(.*?)</main>", RegexOptions.Singleline).Groups[1].Value;
                    search.Add((locale, title, config.Base + locale + "/" + page.Url[config.Base.Length..],
                        WebUtility.HtmlDecode(Regex.Replace(body, "<[^>]*>", " "))));
                }
                Text(locale + "/" + page.Output, WithSwitcher(localized, locale));
            }
        }
        if (locales.Length == 0)
            foreach (var page in pages) RenderPage(page);
        else
        {
            try { Parallel.ForEach(pages, new ParallelOptions { MaxDegreeOfParallelism = config.Translation.MaxParallelPages }, RenderPage); }
            catch (AggregateException ex) { throw new InvalidDataException(ex.GetBaseException().Message, ex); }
            translator.ReportCacheUsage();
        }
        foreach (var locale in locales)
            Text(locale + "/assets/search-index.json", JsonSerializer.Serialize(search.Where(entry => entry.Locale == locale)
                .OrderBy(entry => entry.Url, StringComparer.Ordinal)
                .Select(entry => new { title = entry.Title, url = entry.Url, text = entry.Body }), SiteConfig.JsonOptions));
        if (!pages.Any(page => page.Output == "404.html"))
        {
            var missing = renderer.Render("# 404\n\n页面不存在。\n\n[返回首页](/)", config, "404.md");
            var html = HtmlTemplate.Render(new SitePage("404.md", config.Base + "404.html", "404.html", missing), pages, config, sidebarRoutes);
            Text("404.html", WithVersion(html, config.Lang).Replace("<!--language-menu-->", "", StringComparison.Ordinal));
        }
        var assembly = typeof(SiteBuilder).Assembly;
        foreach (var name in assembly.GetManifestResourceNames().Where(name => name.StartsWith("Miko.Docs.Assets.", StringComparison.Ordinal)))
        {
            using var stream = assembly.GetManifestResourceStream(name)!;
            using var buffer = new MemoryStream(); stream.CopyTo(buffer);
            Add("assets/" + name["Miko.Docs.Assets.".Length..], buffer.ToArray());
        }
        foreach (var file in files)
        {
            var relative = Path.GetRelativePath(sourceDirectory, file).Replace('\\', '/');
            var isPublic = relative.StartsWith("public/", StringComparison.Ordinal);
            if (!isPublic && file.EndsWith(".md", StringComparison.OrdinalIgnoreCase)) continue;
            if (isPublic) relative = relative[7..];
            if (relative == Manifest || relative.StartsWith("__miko/", StringComparison.Ordinal))
                throw new InvalidDataException($"Reserved output path: {relative}");
            Add(relative, File.ReadAllBytes(file));
        }
        Text("assets/search-index.json", JsonSerializer.Serialize(config.ThemeConfig.Search ? pages.Where(page => page.Source != "404.md")
            .Select(page => new { title = page.Content.Title, url = page.Url, text = page.Content.PlainText }).ToArray() : [], SiteConfig.JsonOptions));
        if (config.Versions.Length > 0)
        {
            var prefixes = locales.Select(locale => locale + "/").Prepend("").ToArray();
            var paths = pages.Where(page => page.Source != "404.md")
                .SelectMany(page => prefixes.Select(prefix => prefix + page.Url[config.Base.Length..]));
            Text("site-info.json", JsonSerializer.Serialize(new { config.Base, version, pages = paths }, SiteConfig.JsonOptions));
            if (version == "latest")
            {
                var names = config.Versions.Where(entry => entry.Enable).Select(entry => entry.Version).Prepend("latest");
                Text("versions.json", JsonSerializer.Serialize(names.Select(name => new { version = name }), SiteConfig.JsonOptions));
                foreach (var entry in config.Versions)
                    if (generated.Keys.Any(path => path.StartsWith(entry.Version + "/", StringComparison.OrdinalIgnoreCase)))
                        throw new InvalidDataException($"Reserved version directory: {entry.Version}");
            }
        }
        else Text("site-info.json", JsonSerializer.Serialize(new { config.Base }, SiteConfig.JsonOptions));

        var oldManifest = Path.Combine(outputDirectory, Manifest);
        var oldFiles = File.Exists(oldManifest) ? JsonSerializer.Deserialize<string[]>(File.ReadAllText(oldManifest)) ?? [] : [];
        // Validate all paths (including a previous manifest) before writing or removing anything.
        foreach (var file in generated.Keys.Concat(oldFiles)) Paths.NoLinks(Paths.Within(outputDirectory, file));
        Directory.CreateDirectory(outputDirectory);
        foreach (var (file, data) in generated)
        {
            var destination = Paths.Within(outputDirectory, file);
            Directory.CreateDirectory(Path.GetDirectoryName(destination)!);
            if (!File.Exists(destination) || !File.ReadAllBytes(destination).AsSpan().SequenceEqual(data))
            {
                var temporary = destination + "." + Guid.NewGuid().ToString("N") + ".tmp";
                File.WriteAllBytes(temporary, data);
                File.Move(temporary, destination, true);
            }
        }
        foreach (var old in oldFiles.Where(file => !generated.ContainsKey(file))) File.Delete(Paths.Within(outputDirectory, old));
        File.WriteAllText(oldManifest, JsonSerializer.Serialize(generated.Keys.Order(), SiteConfig.JsonOptions));
        return new BuildResult(outputDirectory, pages.Count * (1 + locales.Length), config);
    }

    private static string LanguageName(string language)
    {
        try
        {
            var culture = System.Globalization.CultureInfo.GetCultureInfo(language);
            while (!culture.IsNeutralCulture && culture.Parent.Name.Length > 0) culture = culture.Parent;
            return culture.Name switch
            {
                "zh-Hans" => "简体中文",
                "zh-Hant" => "繁體中文",
                _ => culture.NativeName
            };
        }
        catch (System.Globalization.CultureNotFoundException) { return language; }
    }

    private static IEnumerable<string> EnumerateSource(string root)
    {
        foreach (var entry in Directory.EnumerateFileSystemEntries(root))
        {
            var name = Path.GetFileName(entry);
            if (name.StartsWith('.') || name is "bin" or "obj" or "node_modules") continue;
            if (File.GetAttributes(entry).HasFlag(FileAttributes.ReparsePoint)) throw new InvalidDataException($"Symbolic links are not supported in documentation sources: {entry}");
            if (Directory.Exists(entry))
            {
                foreach (var file in EnumerateSource(entry)) yield return file;
            }
            else yield return entry;
        }
    }
}

internal static class Paths
{
    private static readonly StringComparison Comparison = OperatingSystem.IsWindows() ? StringComparison.OrdinalIgnoreCase : StringComparison.Ordinal;
    public static bool Contains(string root, string path) => path.Equals(root, Comparison) || path.StartsWith(Path.TrimEndingDirectorySeparator(root) + Path.DirectorySeparatorChar, Comparison);
    public static string Within(string root, string relative)
    {
        if (Path.IsPathRooted(relative)) throw new InvalidDataException($"Expected relative path: {relative}");
        var result = Path.GetFullPath(Path.Combine(root, relative));
        if (!Contains(root, result) || result.Equals(root, Comparison)) throw new InvalidDataException($"Path escapes directory: {relative}");
        return result;
    }
    public static void NoLinks(string path)
    {
        for (var current = path; current is not null; current = Path.GetDirectoryName(current))
            if ((File.Exists(current) || Directory.Exists(current)) && File.GetAttributes(current).HasFlag(FileAttributes.ReparsePoint))
                throw new InvalidDataException($"Symbolic links are not supported in build paths: {current}");
    }
}
