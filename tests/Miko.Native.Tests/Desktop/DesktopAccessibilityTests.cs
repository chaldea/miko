using System.Runtime.InteropServices;
using Miko.Core;
using Miko.Windowing;
using Shouldly;

namespace Miko.Native.Tests.Desktop;

// The mapping and navigation helpers are pure managed code on all three platforms.
#pragma warning disable CA1416
public class DesktopAccessibilityTests
{
    private static AccessibilityNode Node(string role) => new(1, 0, role, "Label", default, []);

    [Theory]
    [InlineData("button", "AXButton", 50000, 43)]
    [InlineData("checkbox", "AXCheckBox", 50002, 7)]
    [InlineData("textbox", "AXTextField", 50004, 79)]
    [InlineData("heading", "AXHeading", 50020, 83)]
    [InlineData("link", "AXLink", 50005, 88)]
    [InlineData("unknown", "AXGroup", 50026, 99)]
    public void Roles_MapToSystemControls(string role, string mac, int windows, int linux)
    {
        MacAccessibility.Role(role).ShouldBe(mac);
        WindowsAccessibility.ControlType(role).ShouldBe(windows);
        LinuxAccessibility.Role(Node(role)).Id.ShouldBe((uint)linux);
    }

    [Fact]
    public void Uia_NavigatesFragmentsWithoutCrossingSiblingBoundaries()
    {
        var first = Node("button") with { Id = 8, ParentId = 1 };
        var last = Node("checkbox") with { Id = 3, ParentId = 1 };
        var root = Node("document") with { Children = [first, last] };
        var tree = new AccessibilityTree(root);

        WindowsAccessibility.Relative(tree, root, 3).ShouldBeSameAs(first);
        WindowsAccessibility.Relative(tree, root, 4).ShouldBeSameAs(last);
        WindowsAccessibility.Relative(tree, last, 0).ShouldBeSameAs(root);
        WindowsAccessibility.Relative(tree, first, 1).ShouldBeSameAs(last);
        WindowsAccessibility.Relative(tree, last, 2).ShouldBeSameAs(first);
        WindowsAccessibility.Relative(tree, first, 2).ShouldBeNull();
        WindowsAccessibility.Relative(tree, last, 1).ShouldBeNull();
        WindowsAccessibility.Relative(tree, last, 3).ShouldBeNull();
    }

    [Fact]
    public void Uia_VariantHasSpaceForTwoPointersAfterHeader() =>
        Marshal.SizeOf<UiaVariant>().ShouldBe(8 + 2 * IntPtr.Size);

    [Fact]
    public void AtSpi_DisabledFieldsAreNeitherFocusableNorEditable()
    {
        var field = Node("textbox") with { Focusable = true };
        const uint flags = (1u << 7) | (1u << 8) | (1u << 11) | (1u << 24);
        (LinuxAccessibility.States(field)[0] & flags).ShouldBe(flags);
        (LinuxAccessibility.States(field with { Disabled = true })[0] & flags).ShouldBe(0u);
    }

    [Fact]
    public void AtSpi_DistinguishesCheckedFromIndeterminateAcrossStateWords()
    {
        var box = Node("checkbox");
        var mixed = LinuxAccessibility.States(box with { Mixed = true });
        var check = LinuxAccessibility.States(box with { Checked = true });
        (mixed[0] & 16u).ShouldBe(0u);
        (mixed[1] & 513u).ShouldBe(513u); // checkable (41) and indeterminate (32)
        (check[0] & 16u).ShouldBe(16u);
        (check[1] & 513u).ShouldBe(512u);
    }

    [Fact]
    public void AtSpi_PasswordDoesNotExposeValueOrFallBackToLabel()
    {
        var field = Node("textbox") with { Password = true, Value = "secret" };
        LinuxAccessibility.Role(field).Id.ShouldBe(40u);
        LinuxAccessibility.Content(field).ShouldBeEmpty();
        LinuxAccessibility.Content(field with { Value = null }).ShouldBeEmpty();
    }

    [Fact]
    public void AtSpi_TextOffsetsCountUnicodeScalars()
    {
        const string text = "中😀文";
        LinuxAccessibility.Slice(text, 1, 2).ShouldBe("😀");
        LinuxAccessibility.Slice(text, 2, -1).ShouldBe("文");
        LinuxAccessibility.Slice(text, 3, -1).ShouldBeEmpty();
    }
}
#pragma warning restore CA1416
