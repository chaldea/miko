using System.Diagnostics;
using System.Xml.Linq;
using Shouldly;

namespace Miko.Razor.Tests;

/// <summary>
/// ISSUE-154 BUG-06: the NuGet package's <c>build/Miko.Razor.Compiler.props</c> must locate the
/// compiler by the compiler's own target framework. It used the consuming project's
/// <c>$(TargetFramework)</c>, so a platform project (<c>net11.0-android</c>, <c>net11.0-ios</c>) with
/// <c>.razor</c> files looked for <c>tools/net11.0-android/</c>, which the package does not contain.
/// </summary>
public class RazorCompilerPackagePropsTests
{
    private static string RepoFile(params string[] relative)
    {
        for (var dir = new DirectoryInfo(AppContext.BaseDirectory); dir is not null; dir = dir.Parent)
        {
            if (File.Exists(Path.Combine(dir.FullName, "miko.slnx")))
                return Path.Combine(new[] { dir.FullName }.Concat(relative).ToArray());
        }
        throw new InvalidOperationException("Repository root (miko.slnx) not found.");
    }

    private static string Property(XDocument document, string name)
        => document.Descendants(name).Single().Value.Trim();

    [Fact]
    public void Props_locate_the_tools_folder_by_the_compilers_own_framework()
    {
        var props = XDocument.Load(RepoFile("src", "Miko.Razor.Compiler", "build", "Miko.Razor.Compiler.props"));
        var project = XDocument.Load(RepoFile("src", "Miko.Razor.Compiler", "Miko.Razor.Compiler.csproj"));

        var generatorDir = Property(props, "_CustomRazorGeneratorDir");
        generatorDir.ShouldNotContain("$(TargetFramework)");
        generatorDir.ShouldContain("$(_MikoRazorCompilerToolFramework)");

        // The compiler is packed into tools/<its TargetFramework>/; the props must name that folder.
        Property(props, "_MikoRazorCompilerToolFramework").ShouldBe(Property(project, "TargetFramework"));
    }

    [Fact]
    public async Task Rebuilding_through_a_symlink_preserves_component_paths_and_outputs()
    {
        if (OperatingSystem.IsWindows())
            return;

        // On macOS the system temp directory can itself be under /var (a symlink).
        var root = Directory.CreateDirectory(Path.Combine(Environment.CurrentDirectory, $"miko-razor-{Guid.NewGuid():N}"));
        try
        {
            var real = root.CreateSubdirectory("real").FullName;
            var alias = Directory.CreateSymbolicLink(Path.Combine(root.FullName, "linked app"), real).FullName;
            var compiler = RepoFile("src", "Miko.Razor.Compiler", "build", "Miko.Razor.Compiler.targets");
            var outputs = RepoFile("src", "Miko", "buildTransitive", "Miko.targets");

            // Exercise the SDK targets without restoring packages from a feed.
            File.WriteAllText(Path.Combine(real, "Probe.csproj"), $"""
                <Project Sdk="Microsoft.NET.Sdk.Razor">
                  <PropertyGroup>
                    <TargetFramework>net11.0</TargetFramework>
                    <OutputType>Exe</OutputType>
                    <StaticWebAssetsEnabled>false</StaticWebAssetsEnabled>
                  </PropertyGroup>
                  <ItemGroup>
                    <FrameworkReference Include="Microsoft.AspNetCore.App" />
                    <Reference Include="Miko" HintPath="{Path.Combine(AppContext.BaseDirectory, "Miko.dll")}" />
                    <Content Update="Pages/Linked.razor" Link="Shared/Linked.razor" />
                    <Content Update="Pages/Mapped.razor" TargetPath="Custom/Mapped.razor" />
                  </ItemGroup>
                  <Import Project="{compiler}" />
                  <Import Project="{outputs}" />
                </Project>
                """);
            Directory.CreateDirectory(Path.Combine(real, "Pages"));
            Directory.CreateDirectory(Path.Combine(real, "Widgets"));
            foreach (var file in new[] { "Pages/Home", "Widgets/Home", "Pages/Linked", "Pages/Mapped" })
                File.WriteAllText(Path.Combine(real, file + ".razor"), "<div />");
            File.WriteAllText(Path.Combine(real, "Program.cs"), """
                _ = typeof(Probe.Pages.Home);
                _ = typeof(Probe.Widgets.Home);
                _ = typeof(Probe.Shared.Linked);
                _ = typeof(Probe.Custom.Mapped);
                """);

            foreach (var directory in new[] { alias, real, alias })
            {
                var start = new ProcessStartInfo(Environment.GetEnvironmentVariable("DOTNET_HOST_PATH") ?? "dotnet")
                {
                    ArgumentList =
                    {
                        "build", Path.Combine(directory, "Probe.csproj"), "-t:Rebuild", "-p:NuGetAudit=false",
                        "-p:ImportDirectoryBuildProps=false", "-p:ImportDirectoryBuildTargets=false",
                    },
                    RedirectStandardOutput = true,
                    RedirectStandardError = true,
                };
                using var process = Process.Start(start)!;
                var stdout = process.StandardOutput.ReadToEndAsync();
                var stderr = process.StandardError.ReadToEndAsync();
                await process.WaitForExitAsync();
                process.ExitCode.ShouldBe(0, (await stdout) + (await stderr));
                File.Exists(Path.Combine(real, "obj/Debug/net11.0/ref/Probe.dll")).ShouldBeTrue();
                File.Exists(Path.Combine(real, "bin/Debug/net11.0/Probe.runtimeconfig.json")).ShouldBeTrue();
                File.Exists(Path.Combine(real, "bin/Debug/net11.0/Miko.dll")).ShouldBeTrue();
            }
        }
        finally
        {
            root.Delete(recursive: true);
        }
    }
}
