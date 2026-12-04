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
