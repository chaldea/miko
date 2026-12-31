using System.Diagnostics;
using System.IO.Compression;
using System.Xml.Linq;
using Miko.DocGen;
using Shouldly;

namespace Miko.Docs.Demo.Tests;

/// <summary>
/// Packs <c>templates/Miko.Templates.csproj</c> once, then checks that the package carries the
/// agent assets and the docs exactly as <see cref="AgentPackageLayout"/> describes, and that an
/// app scaffolded from that package has the complete reference with every link resolving.
/// </summary>
public sealed class TemplatePackageFixture : IDisposable
{
    public TemplatePackageFixture()
    {
        Root = Directory.CreateTempSubdirectory("miko-templates-").FullName;
        Run("dotnet", "pack", Path.Combine(RepoPaths.Root, "templates", "Miko.Templates.csproj"),
            "-o", Path.Combine(Root, "pkg"), "-p:Version=1.0.0", "--nologo");
        PackagePath = Directory.GetFiles(Path.Combine(Root, "pkg"), "Miko.Templates.*.nupkg").Single();

        // A private template hive: installing here never touches the user's own templates.
        Hive = Path.Combine(Root, "hive");
        Run("dotnet", "new", "install", PackagePath, "--debug:custom-hive", Hive);
    }

    public string Root { get; }
    public string PackagePath { get; }
    public string Hive { get; }

    /// <summary>Scaffolds an app and returns its directory.</summary>
    public string Scaffold(string template, string agent)
    {
        var output = Path.Combine(Root, "apps", $"{template}-{agent}", "MyApp");
        if (!Directory.Exists(output))
            Run("dotnet", "new", template, "-n", "MyApp", "-o", output, "--agent", agent, "--debug:custom-hive", Hive);
        return output;
    }

    /// <summary>Scaffolds an app under the given project name and returns its directory.</summary>
    public string ScaffoldNamed(string template, string name, params string[] options)
    {
        var output = Path.Combine(Root, "named", $"{template}-{name}-{string.Join('-', options).Replace("--", "")}", "app");
        if (!Directory.Exists(output))
            Run("dotnet", ["new", template, "-n", name, "-o", output, .. options, "--debug:custom-hive", Hive]);
        return output;
    }

    public static string Run(string fileName, params string[] arguments)
    {
        var start = new ProcessStartInfo(fileName == "dotnet" ? Environment.GetEnvironmentVariable("DOTNET_HOST_PATH") ?? "dotnet" : fileName)
        {
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            WorkingDirectory = RepoPaths.Root,
        };
        foreach (var argument in arguments)
            start.ArgumentList.Add(argument);
        start.Environment["DOTNET_CLI_TELEMETRY_OPTOUT"] = "1";
        start.Environment["DOTNET_NOLOGO"] = "1";

        using var process = Process.Start(start)!;
        var stdout = process.StandardOutput.ReadToEndAsync();
        var stderr = process.StandardError.ReadToEndAsync();
        process.WaitForExit();
        var output = stdout.Result + stderr.Result;
        if (process.ExitCode != 0)
            throw new InvalidOperationException($"`{fileName} {string.Join(' ', arguments)}` failed ({process.ExitCode}):\n{output}");
        return output;
    }

    public void Dispose()
    {
        try { Directory.Delete(Root, recursive: true); } catch (IOException) { } catch (UnauthorizedAccessException) { }
    }
}

public partial class TemplatePackageTests(TemplatePackageFixture fixture) : IClassFixture<TemplatePackageFixture>
{
    private static readonly string[] TemplateRoots = ["MikoRazorApp", "MikoMultiplatformApp"];

    public static TheoryData<string> Templates() => new(TemplateRoots);

    [Theory]
    [InlineData("miko-razor", "AotApp.csproj")]
    [InlineData("miko-multiplatform", "AotApp.Desktop/AotApp.Desktop.csproj")]
    [InlineData("miko-multiplatform", "AotApp.Android/AotApp.Android.csproj")]
    [InlineData("miko-multiplatform", "AotApp.iOS/AotApp.iOS.csproj")]
    [InlineData("miko-multiplatform", "AotApp.HarmonyOS/AotApp.HarmonyOS.csproj")]
    public void Native_hosts_default_to_aot_for_release_only(string template, string project)
    {
        var app = template == "miko-multiplatform"
            ? fixture.ScaffoldNamed(template, "AotApp", "--harmonyos")
            : fixture.ScaffoldNamed(template, "AotApp");
        // Evaluate the scaffold's defaults without requiring mobile workloads or
        // inheriting their own PublishAot settings (HarmonyOS also uses AOT in Debug).
        string PublishAot(string configuration, params string[] options) => TemplatePackageFixture.Run("dotnet",
            ["msbuild", Path.Combine(app, project), "-nologo", "-getProperty:PublishAot",
                "-p:TargetFramework=net11.0", $"-p:Configuration={configuration}", .. options]).Trim();

        PublishAot("Release").ShouldBe("true");
        PublishAot("Debug").ShouldNotBe("true");
        PublishAot("Release", "-p:PublishAot=false").ShouldBe("false");
    }

    [Fact]
    public void HarmonyOS_template_uses_the_builtin_renderer_without_native_graphics_packages()
    {
        var app = fixture.ScaffoldNamed("miko-multiplatform", "HarmonyApp", "--harmonyos");
        var project = XDocument.Load(Path.Combine(app, "HarmonyApp.HarmonyOS", "HarmonyApp.HarmonyOS.csproj"));
        var packages = project.Descendants("PackageReference").Select(p => (string?)p.Attribute("Include")).ToArray();
        packages.ShouldContain("Miko.HarmonyOS");
        packages.ShouldNotContain("Chaldea.SkiaSharp.NativeAssets.HarmonyOS");
        packages.ShouldNotContain("Chaldea.HarfBuzzSharp.NativeAssets.HarmonyOS");
    }

    [Theory]
    [MemberData(nameof(Templates))]
    public void Should_pack_agent_assets_and_docs_into_template(string templateRoot)
    {
        using var package = ZipFile.OpenRead(fixture.PackagePath);
        var prefix = $"content/{templateRoot}/";
        var packed = package.Entries
            .Where(entry => entry.FullName.StartsWith(prefix, StringComparison.Ordinal))
            .ToDictionary(entry => Uri.UnescapeDataString(entry.FullName[prefix.Length..]), StringComparer.Ordinal);

        foreach (var (appPath, repoPath) in AgentPackageLayout.Files(RepoPaths.Root))
        {
            packed.TryGetValue(appPath, out var entry).ShouldBeTrue($"{repoPath} should ship as {templateRoot}/{appPath}");
            using var stream = entry!.Open();
            using var reader = new StreamReader(stream);
            reader.ReadToEnd().ShouldBe(File.ReadAllText(Path.Combine(RepoPaths.Root, repoPath)), $"{appPath} differs from {repoPath}");
        }

        // Nothing under .miko/ that the layout does not know about (e.g. a stale or a .razor file).
        var expected = AgentPackageLayout.Files(RepoPaths.Root).Keys.ToHashSet(StringComparer.Ordinal);
        packed.Keys.Where(path => path.StartsWith(".miko/", StringComparison.Ordinal))
            .Where(path => !expected.Contains(path))
            .ShouldBeEmpty();
    }

    private static readonly Dictionary<string, (string Entry, string Config)> AgentFiles = new()
    {
        ["claude"] = ("CLAUDE.md", ".claude/skills/miko/SKILL.md"),
        ["codex"] = ("AGENTS.md", ".codex/config.md"),
        ["cursor"] = ("AGENTS.md", ".cursor/rules/miko.mdc"),
        ["opencode"] = ("AGENTS.md", ".opencode/skills/miko/SKILL.md"),
        ["pi"] = ("AGENTS.md", ".pi/skills/miko/SKILL.md"),
        ["kimi"] = ("AGENTS.md", ".kimi-code/skills/miko/SKILL.md"),
        ["qwen"] = ("QWEN.md", ".qwen/skills/miko/SKILL.md"),
        ["gemini"] = ("GEMINI.md", ".gemini/skills/miko/SKILL.md"),
        ["grok"] = ("AGENTS.md", ".grok/skills/miko/SKILL.md"),
        ["copilot"] = ("AGENTS.md", ".github/copilot-instructions.md"),
    };

    public static TheoryData<string, string> AgentTemplates()
    {
        var cases = new TheoryData<string, string>();
        foreach (var template in new[] { "miko-razor", "miko-multiplatform" })
        foreach (var agent in AgentFiles.Keys)
            cases.Add(template, agent);
        return cases;
    }

    [Theory]
    [MemberData(nameof(AgentTemplates))]
    public void Should_scaffold_complete_agent_reference(string template, string agent)
    {
        var app = fixture.Scaffold(template, agent);

        var docs = AgentPackageLayout.ShippedDocs(RepoPaths.Root).ToList();
        docs.ShouldContain("components/ionic/button.md");
        foreach (var doc in docs)
        {
            var path = Path.Combine(app, ".miko", "docs", doc);
            File.Exists(path).ShouldBeTrue($".miko/docs/{doc} is missing from the scaffolded app");
            File.ReadAllText(path).ShouldBe(File.ReadAllText(Path.Combine(RepoPaths.Root, AgentPackageLayout.DocsSource, doc)), $".miko/docs/{doc} was altered by scaffolding");
        }
        File.Exists(Path.Combine(app, ".miko", "llms.txt")).ShouldBeTrue();
        File.Exists(Path.Combine(app, ".miko", "rules.md")).ShouldBeTrue();
        Directory.EnumerateFiles(Path.Combine(app, ".miko"), "*.razor", SearchOption.AllDirectories).ShouldBeEmpty(
            "doc examples must not ship: the app would compile them");

        var (entry, config) = AgentFiles[agent];
        foreach (var path in AgentFiles.Values.SelectMany(files => new[] { files.Entry, files.Config }).Distinct())
            File.Exists(Path.Combine(app, path)).ShouldBe(path == entry || path == config, path);

        File.ReadAllText(Path.Combine(app, entry)).ShouldContain(".miko/llms.txt");
        File.ReadAllText(Path.Combine(app, config)).ShouldContain(".miko/llms.txt");

        // Every relative link in every shipped Markdown file resolves inside the app.
        var broken = new List<string>();
        foreach (var file in Directory.EnumerateFiles(app, "*", SearchOption.AllDirectories)
                     .Where(f => Path.GetExtension(f) is ".md" or ".txt" or ".mdc")
                     .Where(f => !f.Contains($"{Path.DirectorySeparatorChar}bin{Path.DirectorySeparatorChar}") && !f.Contains($"{Path.DirectorySeparatorChar}obj{Path.DirectorySeparatorChar}")))
        {
            foreach (var target in DocsChecks.Links(File.ReadAllText(file)))
            {
                var resolved = Path.GetFullPath(Path.Combine(Path.GetDirectoryName(file)!, target));
                if (!File.Exists(resolved) && !File.Exists(Path.Combine(resolved, "index.md")) && !Directory.Exists(resolved))
                    broken.Add($"{Path.GetRelativePath(app, file)} → {target}");
            }
        }
        broken.ShouldBeEmpty();
    }

    // Release-1.0.0 D3: `-n my-app` produced the Android package name `com.miko.my-app`, which is
    // invalid, and head projects referencing a shared project that did not exist under that name.
    [Theory]
    [InlineData("my-app", "com.miko.myapp")]
    [InlineData("My.Cool_App", "com.miko.mycoolapp")]
    [InlineData("2048Game", "com.miko.app2048game")]
    public void Should_derive_a_valid_application_id_from_the_project_name(string name, string expected)
    {
        var app = fixture.ScaffoldNamed("miko-multiplatform", name);

        ApplicationIds(app).ShouldAllBe(id => id == expected);
    }

    [Fact]
    public void Should_use_the_app_id_option_for_android_and_ios()
    {
        var app = fixture.ScaffoldNamed("miko-multiplatform", "my-app", "--appId", "com.example.shop");

        ApplicationIds(app).ShouldAllBe(id => id == "com.example.shop");
    }

    [Theory]
    [InlineData("miko-multiplatform")]
    [InlineData("miko-razor")]
    public void Should_resolve_every_project_reference_when_the_name_is_not_an_identifier(string template)
    {
        var app = template == "miko-multiplatform"
            ? fixture.ScaffoldNamed(template, "my-app", "--browser", "--harmonyos")
            : fixture.ScaffoldNamed(template, "my-app");

        var projects = Directory.EnumerateFiles(app, "*.csproj", SearchOption.AllDirectories).ToList();
        projects.ShouldNotBeEmpty();
        foreach (var project in projects)
        {
            foreach (var reference in XDocument.Load(project).Descendants("ProjectReference"))
            {
                // Restore must see the same project root even when the host is opened via a symlink.
                var include = reference.Attribute("Include")!.Value;
                include.ShouldStartWith("$(MSBuildProjectDirectory)/");
                var path = include.Replace("$(MSBuildProjectDirectory)", Path.GetDirectoryName(project)!);
                File.Exists(Path.GetFullPath(path))
                    .ShouldBeTrue($"{Path.GetRelativePath(app, project)} references missing {include}");
            }
        }
    }

    // ISSUE-155 / Release-1.0.0 A5, A6: a solution over every head, store-ready Miko icons,
    // the iOS launch screen and scene lifecycle.
    [Theory]
    [InlineData("MyApp")]
    [InlineData("my-app")]
    public void Should_scaffold_a_solution_icons_and_ios_launch_setup(string name)
    {
        var app = fixture.ScaffoldNamed("miko-multiplatform", name);

        var solution = Directory.GetFiles(app, "*.slnx").ShouldHaveSingleItem();
        var listed = XDocument.Load(solution).Descendants("Project")
            .Select(p => Path.GetFullPath(Path.Combine(app, p.Attribute("Path")!.Value)))
            .Order().ToList();
        listed.ShouldBe(Directory.GetFiles(app, "*.csproj", SearchOption.AllDirectories).Select(Path.GetFullPath).Order().ToList());

        var android = Path.GetDirectoryName(Directory.GetFiles(app, "*.Android.csproj", SearchOption.AllDirectories).Single())!;
        foreach (var density in new[] { "mdpi", "hdpi", "xhdpi", "xxhdpi", "xxxhdpi" })
            File.Exists(Path.Combine(android, "Resources", $"mipmap-{density}", "appicon.png")).ShouldBeTrue(density);
        File.Exists(Path.Combine(android, "Resources", "mipmap-anydpi-v26", "appicon.xml")).ShouldBeTrue();
        File.ReadAllText(Path.Combine(android, "MainActivity.cs")).ShouldContain("Icon = \"@mipmap/appicon\"");

        var ios = Path.GetDirectoryName(Directory.GetFiles(app, "*.iOS.csproj", SearchOption.AllDirectories).Single())!;
        var iconSet = Path.Combine(ios, "Assets.xcassets", "AppIcon.appiconset");
        var images = System.Text.Json.Nodes.JsonNode.Parse(File.ReadAllText(Path.Combine(iconSet, "Contents.json")))!["images"]!.AsArray();
        images.Select(i => i!["filename"]!.GetValue<string>()).Distinct()
            .ShouldAllBe(file => File.Exists(Path.Combine(iconSet, file)));
        File.Exists(Path.Combine(ios, "Resources", "LaunchScreen.storyboard")).ShouldBeTrue();
        var plist = File.ReadAllText(Path.Combine(ios, "Info.plist"));
        plist.ShouldContain("<key>UILaunchStoryboardName</key>");
        plist.ShouldContain("<key>UIApplicationSceneManifest</key>");
        plist.ShouldContain("<string>Assets.xcassets/AppIcon.appiconset</string>");
    }

    /// <summary>Android ApplicationId, iOS ApplicationId and iOS CFBundleIdentifier, in that order.</summary>
    private static string[] ApplicationIds(string app)
    {
        static string Single(string root, string pattern) => Directory.GetFiles(root, pattern, SearchOption.AllDirectories).Single();

        var android = XDocument.Load(Single(app, "*.Android.csproj")).Descendants("ApplicationId").Single().Value;
        var ios = XDocument.Load(Single(app, "*.iOS.csproj")).Descendants("ApplicationId").Single().Value;
        var plistKeys = XDocument.Load(Single(app, "Info.plist")).Descendants("key").ToList();
        var bundleId = ((XElement)plistKeys.Single(k => k.Value == "CFBundleIdentifier").NextNode!).Value;
        string[] ids = [android, ios, bundleId];
        ids.ShouldAllBe(id => AndroidPackageName().IsMatch(id), $"invalid application id in [{string.Join(", ", ids)}]");
        return ids;
    }

    // Android package names: two or more dot-separated segments, each starting with a letter.
    [System.Text.RegularExpressions.GeneratedRegex("^[a-zA-Z][a-zA-Z0-9_]*(\\.[a-zA-Z][a-zA-Z0-9_]*)+$")]
    private static partial System.Text.RegularExpressions.Regex AndroidPackageName();

    // Release-1.0.0 D4: the multiplatform template used to grant Bash(*)/Edit(*)/Write(*) with
    // acceptEdits. Scaffolding may pre-approve the Miko MCP server only; the rest is the user's call.
    [Fact]
    public void Should_only_pre_approve_the_miko_mcp_server()
    {
        var multiplatform = fixture.Scaffold("miko-multiplatform", "claude");
        var settings = System.Text.Json.Nodes.JsonNode.Parse(
            File.ReadAllText(Path.Combine(multiplatform, ".claude", "settings.local.json")))!;

        settings["permissions"]!["allow"]!.AsArray().Select(p => p!.GetValue<string>()).ShouldBe(["mcp__miko"]);
        settings["permissions"]!["defaultMode"].ShouldBeNull();
        File.Exists(Path.Combine(fixture.Scaffold("miko-razor", "claude"), ".claude", "settings.local.json")).ShouldBeFalse(
            "the desktop template has no MCP server to approve");
    }

    // Release-1.0.0 P1-B5: the simulator head started the unauthenticated MCP server for every
    // app; it is only for agents, so `--agent none` (the default) must not reference it.
    [Theory]
    [InlineData("none", false)]
    [InlineData("claude", true)]
    [InlineData("codex", true)]
    public void Should_reference_the_mcp_server_only_when_an_agent_is_chosen(string agent, bool expected)
    {
        var app = fixture.Scaffold("miko-multiplatform", agent);
        var head = Directory.GetDirectories(app, "*.Simulator").Single();

        File.ReadAllText(Directory.GetFiles(head, "*.csproj").Single()).Contains("Miko.McpServer").ShouldBe(expected);
        var program = File.ReadAllText(Path.Combine(head, "Program.cs"));
        program.Contains("AddMikoMcpServer").ShouldBe(expected);
        program.Contains("using Miko.McpServer;").ShouldBe(expected);
    }

    [Theory]
    [InlineData("miko-razor")]
    [InlineData("miko-multiplatform")]
    public void Should_not_scaffold_agent_files_by_default(string template)
    {
        var app = fixture.ScaffoldNamed(template, "DefaultApp");

        Directory.Exists(Path.Combine(app, ".miko")).ShouldBeFalse();
        foreach (var (entry, config) in AgentFiles.Values)
        {
            File.Exists(Path.Combine(app, entry)).ShouldBeFalse(entry);
            File.Exists(Path.Combine(app, config)).ShouldBeFalse(config);
        }
        File.Exists(Path.Combine(app, ".mcp.json")).ShouldBeFalse();
    }
}
