using System.IO.Compression;
using System.Net;
using System.Text.Json;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Http;

namespace Miko.Docs.Tests;

[CollectionDefinition("Translation environment", DisableParallelization = true)]
public class TranslationEnvironment { }

[Collection("Translation environment")]
public class TranslationTests
{
    [Fact]
    public async Task Restored_cache_only_requests_changed_text_after_a_sidebar_edit()
    {
        using var first = new DocsTestDirectory();
        using var next = new DocsTestDirectory();
        var builder = WebApplication.CreateBuilder();
        builder.WebHost.UseUrls("http://127.0.0.1:0");
        await using var server = builder.Build();
        var requested = new System.Collections.Concurrent.ConcurrentBag<string>();
        server.MapPost("/chat/completions", (JsonElement body) =>
        {
            var messages = body.GetProperty("messages");
            using var payload = JsonDocument.Parse(messages[1].GetProperty("content").GetString()!);
            var texts = payload.RootElement.GetProperty("texts").Deserialize<string[]>()!;
            foreach (var text in texts) requested.Add(text);
            var content = JsonSerializer.Serialize(new { texts = texts.Select(text => "Translated " + text) });
            return Results.Json(new { choices = new[] { new { message = new { content } } } });
        });
        await server.StartAsync();

        void Build(string root, bool edited, bool removeGuideLabel = false, string version = "latest")
        {
            var docs = Directory.CreateDirectory(Path.Combine(root, "docs")).FullName;
            List<string> labels = edited ? ["Added label"] : [];
            if (!removeGuideLabel) labels.Add("Guide");
            File.WriteAllText(Path.Combine(root, "miko.docs.json"), JsonSerializer.Serialize(new
            {
                lang = "en-US", locales = new[] { "zh-CN" },
                versions = new[] { new { version = "v1", tag = "v1.*" } },
                themeConfig = new { sidebar = labels.Select(text => new { text, link = "/guide.md" }) }
            }));
            var paragraphs = string.Join("\n\n", Enumerable.Range(1, 80).Select(i => $"Stable paragraph {i}"));
            File.WriteAllText(Path.Combine(docs, "index.md"), "# Home\n\n" + paragraphs);
            File.WriteAllText(Path.Combine(docs, "guide.md"), "# Guide\n\n" +
                (edited ? "Updated paragraph" : "Original paragraph") + "\n\n" + paragraphs);
            new SiteBuilder(true, server.Urls.Single(), "test", version).Build(root, Path.Combine(root, "site"));
        }

        var previous = Environment.GetEnvironmentVariable("MIKO_DOCS_API_KEY");
        try
        {
            Environment.SetEnvironmentVariable("MIKO_DOCS_API_KEY", "local-test");
            Build(first.Root, false);
            Assert.Contains("Original paragraph", requested);
            requested.Clear();
            Build(first.Root, false, version: "v1");
            Assert.Contains("Original paragraph", requested);
            Assert.DoesNotContain("v1", requested);
            Assert.DoesNotContain("latest", requested);
            var release = File.ReadAllText(Path.Combine(first.Root, "site", "zh-CN", "guide", "index.html"));
            Assert.Contains("data-version=\"v1\"", release);
            Assert.Contains("href=\"/v1/zh-CN/guide/\"", release);
            Assert.Contains("href=\"/v1/guide/\"", release);
            var cache = Path.Combine("obj", "miko-translations", "latest");
            var zip = Path.Combine(first.Root, "miko-dos-translation.zip");
            ZipFile.CreateFromDirectory(Path.Combine(first.Root, cache), zip);
            ZipFile.ExtractToDirectory(zip, Path.Combine(next.Root, cache));
            requested.Clear();
            Build(next.Root, true);
            Assert.Equal(new[] { "Added label", "Updated paragraph" }, requested.Order().ToArray());
            var guide = File.ReadAllText(Path.Combine(next.Root, "site", "zh-CN", "guide", "index.html"));
            Assert.Contains("Translated Stable paragraph 80", guide);
            Assert.Contains("Translated Updated paragraph", guide);
            Assert.DoesNotContain("Translated Original paragraph", guide);
            requested.Clear();
            Build(next.Root, true);
            Assert.Empty(requested);
            Build(next.Root, true, removeGuideLabel: true);
            Assert.Equal(new[] { "Guide" }, requested.ToArray());

            requested.Clear();
            var site = Path.Combine(next.Root, "site");
            var removedPage = Path.Combine(next.Root, "docs", "guide.md");
            var englishGuide = Path.Combine(site, "guide", "index.html");
            var chineseGuide = Path.Combine(site, "zh-CN", "guide", "index.html");
            Assert.True(File.Exists(englishGuide));
            Assert.True(File.Exists(chineseGuide));

            File.Delete(removedPage);
            new SiteBuilder(true, server.Urls.Single(), "test").Build(next.Root, site);

            Assert.Empty(requested);
            Assert.False(File.Exists(englishGuide));
            Assert.False(File.Exists(chineseGuide));
            Assert.True(File.Exists(Path.Combine(site, "zh-CN", "index.html")));
        }
        finally { Environment.SetEnvironmentVariable("MIKO_DOCS_API_KEY", previous); }
    }

    [Fact]
    public async Task Adding_locale_translates_only_the_new_language()
    {
        using var project = new DocsTestDirectory();
        var docs = Directory.CreateDirectory(Path.Combine(project.Root, "docs"));
        File.WriteAllText(Path.Combine(docs.FullName, "index.md"), "# Overview");
        File.WriteAllText(Path.Combine(docs.FullName, "guide.md"), "# Other page");
        var builder = WebApplication.CreateBuilder();
        builder.WebHost.UseUrls("http://127.0.0.1:0");
        await using var server = builder.Build();
        var prompts = new System.Collections.Concurrent.ConcurrentBag<string>();
        var menuRequests = new System.Collections.Concurrent.ConcurrentBag<bool>();
        var attempts = 0;
        server.MapPost("/chat/completions", (JsonElement body) =>
        {
            if (Interlocked.Increment(ref attempts) == 1)
                return Results.StatusCode(StatusCodes.Status503ServiceUnavailable);
            var messages = body.GetProperty("messages");
            prompts.Add(messages[0].GetProperty("content").GetString()!);
            using var payload = JsonDocument.Parse(messages[1].GetProperty("content").GetString()!);
            var texts = payload.RootElement.GetProperty("texts").Deserialize<string[]>()!;
            if (texts.Contains("Engine API"))
            {
                menuRequests.Add(true);
                Assert.Contains("navigation labels", messages[0].GetProperty("content").GetString());
                Assert.Equal(1, texts.Count(text => text == "Engine API"));
                texts = texts.Select(text => text == "Engine API" ? "Shared API label" : text).ToArray();
            }
            return Results.Json(new { choices = new[] { new { message = new { content = JsonSerializer.Serialize(new { texts }) } } } });
        });
        await server.StartAsync();
        var previous = Environment.GetEnvironmentVariable("MIKO_DOCS_API_KEY");
        try
        {
            Environment.SetEnvironmentVariable("MIKO_DOCS_API_KEY", "local-test");
            var generator = new SiteBuilder(true, server.Urls.Single(), "test");
            var output = Path.Combine(project.Root, "site");
            void Build(params string[] locales)
            {
                File.WriteAllText(Path.Combine(project.Root, "miko.docs.json"), JsonSerializer.Serialize(new { lang = "en-US", locales, themeConfig = new {
                    nav = new[] { new { text = "Engine API", link = "/guide.md" } },
                    sidebar = new[] { new { text = "Engine API", link = "/guide.md" } }
                } }));
                generator.Build(project.Root, output, "/docs/");
            }

            Build("zh-CN");
            Assert.Single(menuRequests);
            Assert.Equal(prompts.Count + 1, attempts);
            foreach (var file in new[] { "index.html", "guide/index.html" })
            {
                var localized = File.ReadAllText(Path.Combine(output, "zh-CN", file));
                Assert.Contains(">Shared API label</a>", localized);
                Assert.DoesNotContain(">Engine API</a>", localized);
            }
            Assert.NotEmpty(prompts);
            Assert.All(prompts, prompt => Assert.Contains("to zh-CN", prompt));
            prompts.Clear();
            Build("zh-CN", "ja-JP");
            Assert.NotEmpty(prompts);
            Assert.All(prompts, prompt => Assert.Contains("to ja-JP", prompt));
            var html = WebUtility.HtmlDecode(File.ReadAllText(Path.Combine(output, "ja-JP", "index.html")));
            Assert.Contains("<details class=\"language-menu\">", html);
            Assert.Contains("href=\"/docs/zh-CN/\"", html);
            Assert.Contains("href=\"/docs/ja-JP/\" aria-current=\"page\"", html);
            prompts.Clear();
            Build("zh-CN", "ja-JP");
            Assert.Empty(prompts);
            Assert.Equal(2, menuRequests.Count);
        }
        finally { Environment.SetEnvironmentVariable("MIKO_DOCS_API_KEY", previous); }
    }
}
