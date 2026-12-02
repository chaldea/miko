# Tests

## Add and run a Razor component case

For a rendering regression, put the smallest markup that reproduces the behavior in a fixture beside the existing tests. For example, create `tests/Miko.Razor.Tests/GreetingFixture.razor`:

```razor
@namespace Miko.Razor.Tests

<div><span>hello</span></div>
```

Create `GreetingTests.cs` in the same folder. xUnit discovers the fact, Miko.Testing renders the fixture and Shouldly checks the resulting tree.

```csharp
using Miko.Core.DomElements;
using Miko.Testing;
using Shouldly;

namespace Miko.Razor.Tests;

public class GreetingTests
{
    [Fact]
    public void SpanContainsGreeting()
    {
        using var context = new TestContext();
        var cut = context.Render<GreetingFixture>();
        var span = cut.Root.Children.ShouldHaveSingleItem().ShouldBeOfType<SpanElement>();
        span.Children.ShouldHaveSingleItem().ShouldBeOfType<TextNode>().Text.ShouldBe("hello");
    }
}
```

Run the new case from the repository root, confirm one test was discovered and then run the whole Razor suite. To try the workflow before adding files, use `FullyQualifiedName~RazorPreCodeWhitespaceTests` as the filter.

```sh
dotnet test tests/Miko.Razor.Tests --filter FullyQualifiedName~GreetingTests.SpanContainsGreeting
dotnet test tests/Miko.Razor.Tests
```

The [Razor test project](Miko.Razor.Tests/Miko.Razor.Tests.csproj) already references Miko.Testing, imports xUnit globally and configures the Razor SDK to use Miko's compiler. A new fixture there needs no project edits. For a separate rendering test project, reference `src/Miko.Testing/Miko.Testing.csproj` and follow the existing project's Razor SDK, compiler reference, analyzer override and targets import. Direct parser tests such as those in [Miko.Razor.Compiler.Tests](Miko.Razor.Compiler.Tests/) can exercise plain C# APIs without the rendering harness.

For interactions, follow the [two-way binding tests](Miko.Razor.Tests/RazorTwoWayBindingTests.cs). For compiler-output assertions, the Razor project retains generated C# in `obj/GeneratedFiles/` and compiler diagnostics in `obj/razor-diagnostics.sarif` under the project directory.

## Other suites

[Miko.Tests](Miko.Tests/) covers the core engine, including layout and common types. Other suites follow the component they exercise, including Razor compilation, Ionic controls, platform support, packaging and demos. [Shared](Shared/) contains shared test code. [Miko.Ionic.AotSmoke](Miko.Ionic.AotSmoke/) is a smoke application for ahead-of-time compilation.

Run an individual suite from the repository root.

```bash
dotnet test tests/Miko.Tests/Miko.Tests.csproj
dotnet test tests/Miko.Ionic.Tests/Miko.Ionic.Tests.csproj
```
