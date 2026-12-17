// The Chaldea licenses this file to you under the MIT license.
// See the LICENSE file in the project root for more information.
using System.Text.Json;

namespace Miko.Docs.Tests;

public class VersionTests
{
    private static string CreateProject(string root)
    {
        File.WriteAllText(Path.Combine(root, "miko.docs.json"), """
            {
              "versions": [
                { "version": "v1", "tag": "v1.*", "enable": true },
                { "version": "v2", "tag": "v2.*", "enable": false }
              ],
              "themeConfig": { "nav": [{ "text": "Demo", "link": "/demo/" }] }
            }
            """);
        var docs = Directory.CreateDirectory(Path.Combine(root, "docs"));
        File.WriteAllText(Path.Combine(docs.FullName, "index.md"), "# Home\n\n[Guide](/guide.md)");
        File.WriteAllText(Path.Combine(docs.FullName, "guide.md"), "# Guide");
        return Path.Combine(root, "site");
    }

    [Theory]
    [InlineData("/")]
    [InlineData("/miko/")]
    public async Task Latest_and_release_share_a_menu_but_have_separate_urls(string siteBase)
    {
        using var temporary = new DocsTestDirectory();
        var output = CreateProject(temporary.Root);
        var version = Path.Combine(output, "v1");
        var builder = new SiteBuilder();
        builder.Build(temporary.Root, output, siteBase);
        var menu = File.ReadAllText(Path.Combine(output, "versions.json"));
        Assert.Contains("latest", menu);
        Assert.Contains("v1", menu);
        Assert.DoesNotContain("v2", menu);
        Assert.Equal(0, await DocsApplication.RunAsync(["build", "--project", temporary.Root, "--output", version,
            "--base", siteBase, "--version", "v1"]));
        Assert.False(File.Exists(Path.Combine(version, "versions.json")));
        foreach (var (folder, current, prefix) in new[] { (output, "latest", siteBase), (version, "v1", siteBase + "v1/") })
        {
            var home = File.ReadAllText(Path.Combine(folder, "index.html"));
            Assert.Contains($"data-version=\"{current}\"", home);
            Assert.Contains($"data-root=\"{siteBase}\"", home);
            Assert.Contains($"href=\"{prefix}guide/\"", home);
            Assert.Contains($"href=\"{prefix}demo/\"", home);
            Assert.Contains($"src=\"{prefix}assets/miko.js\"", home);
            Assert.Contains($"data-version=\"{current}\"", File.ReadAllText(Path.Combine(folder, "404.html")));
            Assert.Contains(prefix + "guide/", File.ReadAllText(Path.Combine(folder, "assets/search-index.json")));
        }
        builder.Build(temporary.Root, output, siteBase);
        Assert.True(File.Exists(Path.Combine(version, "index.html")));
    }

    [Theory]
    [InlineData("../v1")]
    [InlineData("v1/other")]
    [InlineData("latest")]
    [InlineData("assets")]
    [InlineData("demo")]
    [InlineData("zh-CN")]
    [InlineData("v2")]
    public void Rejects_invalid_or_duplicate_version_directories(string name)
    {
        using var temporary = new DocsTestDirectory();
        File.WriteAllText(Path.Combine(temporary.Root, "miko.docs.json"), JsonSerializer.Serialize(new
        {
            lang = "en-US", locales = new[] { "zh-CN" },
            versions = new[] { new { version = name, tag = "v1.*" }, new { version = "v2", tag = "v2.*" } }
        }));
        Assert.Throws<InvalidDataException>(() => SiteConfig.Load(temporary.Root));
    }

    [Fact]
    public void Version_folders_cannot_overlap_documentation_pages()
    {
        using var temporary = new DocsTestDirectory();
        var output = CreateProject(temporary.Root);
        File.WriteAllText(Path.Combine(temporary.Root, "docs", "v1.md"), "# Collision");
        Assert.Throws<InvalidDataException>(() => new SiteBuilder().Build(temporary.Root, output));
        Assert.False(Directory.Exists(output));
    }

    [Fact]
    public async Task Disabled_version_cannot_be_built()
    {
        using var temporary = new DocsTestDirectory();
        var output = CreateProject(temporary.Root);
        Assert.Equal(1, await DocsApplication.RunAsync(["build", "--project", temporary.Root, "--output", output, "--version", "v2"]));
        Assert.False(Directory.Exists(output));
    }

    [Fact]
    public void No_version_config_keeps_the_single_site_layout()
    {
        using var temporary = new DocsTestDirectory();
        var output = CreateProject(temporary.Root);
        File.Delete(Path.Combine(temporary.Root, "miko.docs.json"));
        new SiteBuilder().Build(temporary.Root, output);
        Assert.DoesNotContain("version-menu", File.ReadAllText(Path.Combine(output, "index.html")));
        Assert.False(File.Exists(Path.Combine(output, "versions.json")));
    }
}
