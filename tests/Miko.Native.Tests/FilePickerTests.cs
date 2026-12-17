using Microsoft.Extensions.DependencyInjection;
using Miko.Hosting;
using Miko.Native.FilePicker;
using Miko.Windowing.Native;
using Shouldly;

namespace Miko.Native.Tests;

public class FilePickerTests
{
    [Fact]
    public async Task Defaults_fail_explicitly_and_desktop_wins_in_either_order()
    {
        await Should.ThrowAsync<PlatformNotSupportedException>(() => new NullFilePickerService().PickAsync());
        using var app = MikoAppBuilder.CreateDefault().AddMikoNative().UseDesktopNative().AddMikoNative().Build();
        app.Services.GetServices<IFilePickerService>().Single().ShouldBeOfType<DesktopFilePickerService>();
    }

    [Fact]
    public async Task Files_can_be_opened_repeatedly()
    {
        var path = Path.GetTempFileName();
        try
        {
            await File.WriteAllBytesAsync(path, [0, 255, 10]);
            var file = PickedFile.FromPath(path);
            file.Name.ShouldBe(Path.GetFileName(path));
            file.Size.ShouldBe(3);
            using var first = await file.OpenReadAsync();
            using var second = await file.OpenReadAsync();
            first.ReadByte().ShouldBe(0);
            second.ReadByte().ShouldBe(0);
            first.ReadByte().ShouldBe(255);
        }
        finally { File.Delete(path); }
    }

    [Theory]
    [InlineData("../txt")]
    [InlineData(".jpg;*.exe")]
    [InlineData("")]
    public async Task Invalid_filters_fail_before_opening_ui(string extension)
    {
        await Should.ThrowAsync<ArgumentException>(() =>
            new DesktopFilePickerService().PickAsync(new() { Extensions = [extension] }));
    }

    [Fact]
    public async Task Applies_normalized_filters_and_rejects_mismatches_and_empty_selections()
    {
        var options = new FilePickerOptions { Extensions = ["TXT", ".txt", ".md"] };
        options.GetExtensions().ShouldBe(new[] { ".txt", ".md" });
        var picker = new TestPicker("Hello.TXT", "details.md");
        await Should.ThrowAsync<IOException>(() => picker.PickAsync(options));
        (await picker.PickAsync(options with { AllowMultiple = true })).Count.ShouldBe(2);
        await Should.ThrowAsync<InvalidDataException>(() => new TestPicker("file.png").PickAsync(options));
        await Should.ThrowAsync<OperationCanceledException>(() => new TestPicker().PickAsync());
    }

    private sealed class TestPicker(params string[] names) : FilePickerServiceBase
    {
        protected override Task<IReadOnlyList<PickedFile>> SelectAsync(bool multiple, string[] extensions) =>
            Task.FromResult<IReadOnlyList<PickedFile>>(names.Select(name =>
                new PickedFile(name, null, () => throw new InvalidOperationException("Unexpected read"))).ToList());
    }
}
