using System.Collections.Concurrent;
using System.Diagnostics;
using System.IO.Compression;
using System.Security.Cryptography;
using System.Text.Json;
using System.Xml.Linq;
using Miko.TemplateE2E;

// End-to-end check of the dotnet new templates (Release-1.0.0 D1, ISSUE-160).
//
// Packs every library and the template package into a private feed, installs the templates into a
// private hive, scaffolds each template/layout and builds every head in Release from the packed
// packages — the path a user takes, which the unit tests never exercise. The builds run in
// parallel, each in a scaffold of its own, and write one log each under <work dir>/logs.
// Not part of PR validation: the templates change rarely, so run it by hand after changing them or
// the packaging, and before a release.
//
//   dotnet run --project tools/Miko.TemplateE2E                 all layouts, all heads the machine can build
//   dotnet run --project tools/Miko.TemplateE2E -- --layouts blank,full
//   dotnet run --project tools/Miko.TemplateE2E -- --heads Desktop,Android --parallel 4
//
// HarmonyOS heads are published to verify the HAP and its resources. A device is not required.

try
{
    var options = Options.Parse(args);
    if (options is null)
    {
        Console.WriteLine(Options.Usage);
        return 0;
    }
    return await RunAsync(options);
}
catch (UsageException e)
{
    Console.Error.WriteLine(e.Message);
    Console.Error.WriteLine();
    Console.Error.WriteLine(Options.Usage);
    return 2;
}
catch (OperationCanceledException)
{
    Console.Error.WriteLine("Cancelled.");
    return 130;
}

static async Task<int> RunAsync(Options options)
{
    var repoRoot = FindRepoRoot();
    var jobs = BuildPlan.Create(BuildPlan.ReadTemplates(repoRoot), options, await SdkPacks.LocateAsync());
    var work = WorkDirectory.Create(options.WorkDirectory);
    Console.WriteLine($"work dir: {work.Root}");

    // Not disposed: the handler stays registered until the process exits.
    var cancel = new CancellationTokenSource();
    Console.CancelKeyPress += (_, e) =>
    {
        e.Cancel = true;
        cancel.Cancel();
    };

    var clock = Stopwatch.StartNew();
    if (!await PackAsync(repoRoot, work, cancel.Token))
        return 1;
    var packed = clock.Elapsed;
    if (!await CheckPlatformOptionsAsync(work, cancel.Token))
        return 1;

    var skipped = jobs.Where(j => j.SkipReason is not null).ToList();
    foreach (var job in skipped)
        Console.WriteLine($"SKIP {job.Label} ({job.SkipReason})");

    var runnable = jobs.Except(skipped).ToList();
    var width = runnable.Select(j => j.Label.Length).DefaultIfEmpty(0).Max();
    var failures = new ConcurrentBag<BuildJob>();
    var finished = 0;
    var console = new Lock();
    using var scaffolding = new SemaphoreSlim(1);
    Console.WriteLine($"Building {runnable.Count} apps, {options.Parallelism} at a time …");

    var parallel = new ParallelOptions { MaxDegreeOfParallelism = options.Parallelism, CancellationToken = cancel.Token };
    await Parallel.ForEachAsync(runnable, parallel, async (job, token) =>
    {
        var watch = Stopwatch.StartNew();
        var passed = await BuildAsync(job, work, scaffolding, token);
        var elapsed = watch.Elapsed;
        if (!passed)
            failures.Add(job);
        else if (!options.Keep)
            WorkDirectory.TryDelete(work.AppDirectory(job));

        lock (console)
        {
            var count = $"[{++finished}/{runnable.Count}]".PadLeft(runnable.Count.ToString().Length * 2 + 3);
            Console.WriteLine($"{count} {(passed ? "PASS" : "FAIL")} {job.Label.PadRight(width)}  {Format(elapsed)}");
            if (!passed)
            {
                Console.WriteLine($"      log: {work.LogFile(job)}");
                foreach (var line in Dotnet.Errors(work.LogFile(job)))
                    Console.WriteLine($"      {line}");
            }
        }
    });

    var times = $"{Format(clock.Elapsed)} (packing {Format(packed)}, building {Format(clock.Elapsed - packed)})";
    if (!failures.IsEmpty)
    {
        Console.WriteLine("Failed builds:");
        foreach (var job in runnable.Where(failures.Contains))
            Console.WriteLine($"  {job.Label}  ({work.LogFile(job)})");
        Console.WriteLine($"{runnable.Count - failures.Count} passed, {failures.Count} failed, {skipped.Count} skipped in {times}.");
        return 1;
    }
    // The failed apps restore from it; with none left it is only a cache.
    if (!options.Keep)
        WorkDirectory.TryDelete(work.Packages);
    Console.WriteLine($"All {runnable.Count} template builds passed ({skipped.Count} skipped) in {times}.");
    return 0;
}

// The template package ships docs/Miko.Docs.Web/Content/**/*.md, which building Miko.DocGen (part of the solution)
// regenerates: the libraries are packed first.
static async Task<bool> PackAsync(string repoRoot, WorkDirectory work, CancellationToken cancellationToken)
{
    // What Directory.Build.props packs locally and the templates reference.
    const string version = "1.0.0-dev";

    Console.WriteLine($"Packing the libraries and the templates ({version}) …");
    string[] pack = ["-c", "Release", "-o", work.Feed, $"-p:Version={version}", "--nologo", "-v", "minimal", "-m:1"];
    return await Step("pack-libraries", ["pack", Path.Combine(repoRoot, "miko.slnx"), .. pack])
        && await Step("pack-templates", ["pack", Path.Combine(repoRoot, "templates", "Miko.Templates.csproj"), .. pack])
        && await Step("install-templates", ["new", "install", Path.Combine(work.Feed, $"Miko.Templates.{version}.nupkg"), "--debug:custom-hive", work.Hive]);

    async Task<bool> Step(string name, string[] arguments)
    {
        var log = work.LogFile(name);
        if (await Dotnet.RunAsync(log, arguments, cancellationToken) == 0)
            return true;
        Console.WriteLine($"FAIL {name}");
        Console.WriteLine($"     log: {log}");
        foreach (var line in Dotnet.Errors(log))
            Console.WriteLine($"     {line}");
        return false;
    }
}

static async Task<bool> CheckPlatformOptionsAsync(WorkDirectory work, CancellationToken cancellationToken)
{
    const string appId = "com.example.templatecheck";
    const string displayName = "Template Check";
    foreach (string[] flags in new string[][] { [], ["--browser"], ["--harmonyos"], ["--browser", "--harmonyos"] })
    {
        var scenario = flags.Length == 0 ? "default" : string.Join('-', flags.Select(flag => flag[2..]));
        var app = Path.Combine(work.Apps, $"platforms-{scenario}");
        var log = work.LogFile($"platforms-{scenario}");
        var exitCode = await Dotnet.RunAsync(log, ["new", "miko-multiplatform", "-n", "my-app", "-o", app,
            "--appId", appId, "--displayName", displayName, "--debug:custom-hive", work.Hive, .. flags], cancellationToken);
        if (exitCode == 0)
        {
            string[] projects = ["my_app", "my_app.Android", "my_app.Desktop", "my_app.iOS", "my_app.Simulator",
                .. flags.Select(flag => flag == "--browser" ? "my_app.Browser" : "my_app.HarmonyOS")];
            var expected = projects.Select(project => $"{project}/{project}.csproj");
            var actual = Directory.EnumerateFiles(app, "*.csproj", SearchOption.AllDirectories)
                .Select(path => Path.GetRelativePath(app, path).Replace('\\', '/'));
            var solution = XDocument.Load(Path.Combine(app, "my_app.slnx"));
            var references = solution.Descendants("Project").Select(project => (string?)project.Attribute("Path"));
            if (expected.Order().SequenceEqual(actual.Order()) && expected.Order().SequenceEqual(references.Order()))
            {
                if (!flags.Contains("--harmonyos") || CheckHarmonyOSIdentity(app, appId, displayName))
                {
                    Console.WriteLine($"PASS platform options ({scenario})");
                    continue;
                }
                File.AppendAllText(log, "HarmonyOS application ID or display name did not match the template arguments.\n");
            }
            else
            {
                File.AppendAllText(log, $"Expected projects: {string.Join(", ", expected)}\n"
                    + $"Generated projects: {string.Join(", ", actual)}\nSolution projects: {string.Join(", ", references)}\n");
            }
        }
        Console.WriteLine($"FAIL platform options ({scenario}) ({log})");
        return false;
    }
    return true;
}

static bool CheckHarmonyOSIdentity(string app, string appId, string displayName)
{
    var head = Path.Combine(app, "my_app.HarmonyOS");
    var project = XDocument.Load(Path.Combine(head, "my_app.HarmonyOS.csproj"));
    var resources = Path.Combine(head, "Resources");
    return (string?)project.Descendants("OpenHarmonyBundleName").Single() == appId
        && HasLabel("AppScope/resources/base/element/string.json", "app_name")
        && HasLabel("entry/src/main/resources/base/element/string.json", "EntryAbility_label");

    bool HasLabel(string file, string key)
    {
        using var json = JsonDocument.Parse(File.ReadAllText(Path.Combine(resources, file)));
        return json.RootElement.GetProperty("string").EnumerateArray()
            .Any(entry => entry.GetProperty("name").GetString() == key && entry.GetProperty("value").GetString() == displayName);
    }
}

static async Task<bool> BuildAsync(BuildJob job, WorkDirectory work, SemaphoreSlim scaffolding, CancellationToken cancellationToken)
{
    var app = work.AppDirectory(job);
    var log = work.LogFile(job);

    // dotnet new keeps its state in the hive, so one scaffold at a time: it takes a second, a build minutes.
    await scaffolding.WaitAsync(cancellationToken);
    try
    {
        string[] platformOptions = job.Head?.Platform switch
        {
            "browser" => ["--browser"],
            "ohos" => ["--harmonyos"],
            _ => [],
        };
        // A hyphenated name exercises the identifier rewriting dotnet new applies (my-app -> my_app).
        // `--layout=<value>`: `--layout list` would parse as the `dotnet new list` command.
        string[] scaffold = ["new", job.Template.ShortName, "-n", "my-app", "-o", app, $"--layout={job.Layout}",
            "--debug:custom-hive", work.Hive, .. platformOptions];
        if (await Dotnet.RunAsync(log, scaffold, cancellationToken) != 0)
            return false;
    }
    finally
    {
        scaffolding.Release();
    }
    work.WriteNuGetConfig(app);

    // Each head is built in a scaffold of its own: the heads of one app share its library project,
    // and two builds writing that project's obj/ at once break each other.
    var project = job.Head is null ? app : Directory.GetFiles(app, $"*.{job.Head.Name}.csproj", SearchOption.AllDirectories).Single();
    var publishHap = job.Head?.Platform == "ohos";
    string[] build = [publishHap ? "publish" : "build", project, "-c", "Release", "--nologo", "-v", "minimal", "-m:1",
        $"-p:RestorePackagesPath={work.Packages}", "-warnaserror:NU1603", .. job.BuildArguments];
    if (await Dotnet.RunAsync(log, build, cancellationToken) != 0)
        return false;
    return !publishHap || CheckHap(Path.GetDirectoryName(project)!, log);
}

static bool CheckHap(string head, string log)
{
    var bin = Path.Combine(head, "bin");
    var haps = Directory.Exists(bin) ? Directory.GetFiles(bin, "*-unsigned.hap", SearchOption.AllDirectories) : [];
    if (haps.Length != 1)
    {
        File.AppendAllText(log, $"Expected one unsigned HAP, found {haps.Length}.\n");
        return false;
    }

    using var hap = ZipFile.OpenRead(haps[0]);
    string[] images = ["AppScope/resources/base/media/app_icon.png", "AppScope/resources/base/media/background.png",
        "AppScope/resources/base/media/foreground.png", "entry/src/main/resources/base/media/startIcon.png"];
    foreach (var image in images)
    {
        var source = Path.Combine(head, "Resources", image);
        using var content = hap.GetEntry($"resources/base/media/{Path.GetFileName(image)}")?.Open();
        if (!File.Exists(source) || content is null || !SHA256.HashData(content).SequenceEqual(SHA256.HashData(File.ReadAllBytes(source))))
        {
            File.AppendAllText(log, $"HAP is missing the scaffolded image {image}.\n");
            return false;
        }
    }
    File.AppendAllText(log, "Verified the scaffolded HarmonyOS images in the unsigned HAP.\n");
    return true;
}

static string Format(TimeSpan time) =>
    time.TotalMinutes >= 1 ? $"{(int)time.TotalMinutes}m {time.Seconds:00}s" : $"{time.Seconds}s";

static string FindRepoRoot()
{
    foreach (var start in new[] { Environment.CurrentDirectory, AppContext.BaseDirectory })
    {
        for (var directory = new DirectoryInfo(start); directory is not null; directory = directory.Parent)
        {
            if (File.Exists(Path.Combine(directory.FullName, "miko.slnx")))
                return directory.FullName;
        }
    }
    throw new InvalidOperationException("Could not find the repository root (miko.slnx).");
}
