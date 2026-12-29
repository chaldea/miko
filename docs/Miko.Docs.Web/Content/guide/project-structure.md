# Project Structure

This page covers two things: the layout of a **generated app** and the layout of the
**Miko repository** itself (useful if you build from source).

## Anatomy of a generated app

A single-platform (Windows desktop) app scaffolded from the template looks like this:

```text
MyApp/
├── App.cs              # MikoAppBuilder configuration (title, size, routes, layout)
├── Program.cs          # Entry point — builds the context and runs the desktop host
├── GlobalStyles.cs     # App-wide stylesheet (StyleSheet built in code)
├── MainLayout.razor    # Default layout wrapping every routed page
├── _Imports.razor      # Shared @using directives for components
└── Pages/
    └── Home.razor      # A routed page (@page "/")
```

A **multiplatform** app splits the shared UI from per-platform hosts:

```text
MyApp/
├── MyApp/                 # Shared Razor UI — Pages, MainLayout, GlobalStyles, App.cs
├── MyApp.Desktop/         # Desktop host (Program.cs, references Miko.Windowing)
├── MyApp.Browser/         # Optional browser host (--browser, references Miko.Browser)
├── MyApp.Android/         # Android host (MainActivity, manifest, references Miko.Android)
├── MyApp.iOS/             # iOS host (AppDelegate, Info.plist, references Miko.iOS)
├── MyApp.HarmonyOS/       # Optional HarmonyOS host (--harmonyos, references Miko.HarmonyOS)
└── MyApp.Simulator/       # Device preview on the desktop (references Miko.Simulator)
```

The shared project references only the core `Miko` (plus component packages such as
`Miko.Ionic`). Each host project owns the window / GL surface / native
input for its platform and drives the render loop:

```csharp
// Desktop startup project
MyApp.App.CreateContext().RunDesktop();   // needs Miko.Windowing

// Browser startup project
MyApp.App.CreateContext().RunBrowser();   // needs Miko.Browser

// Android Activity
SetContentView(MikoAndroidApp.CreateView(this, MyApp.App.CreateContext)); // needs Miko.Android

// iOS AppDelegate
Window.RootViewController = new MikoViewController(MyApp.App.CreateContext()); // needs Miko.iOS

// HarmonyOS unmanaged entry point
MikoHarmonyApp.Initialize(() => MyApp.App.CreateContext()); // needs Miko.HarmonyOS

// Simulator startup project
MyApp.App.CreateContext().RunSimulator();  // needs Miko.Simulator
```

### AI agent files

`dotnet new … --agent claude|codex|cursor` adds an AI-agent setup to the generated app:
`.miko/` with an index (`.miko/llms.txt`) and a copy of this documentation
(`.miko/docs/`), plus the assistant's entry file (`CLAUDE.md`, `AGENTS.md`, or
`.cursor/rules/`). With `--agent claude`, the multiplatform template also wires the
[MCP server](../mcp-server.md) through `.mcp.json`. The default `--agent none` adds nothing.

## The Miko repository

If you build from source, the repository is organized by module:

```text
miko/
├── miko.slnx                   # Solution (core library + desktop)
├── src/
│   ├── Miko/                   # Core engine (platform-agnostic)
│   │   ├── Common/             # Length, Color, RectF, Enums
│   │   ├── Core/               # Element base + DomElements/ + MikoEngine
│   │   ├── Styling/            # Style, StyleSheet, StyleResolver, Selectors/
│   │   ├── Layout/             # LayoutEngine, BoxModel, LayoutAlgorithms/
│   │   ├── Rendering/          # RenderEngine, Painter, DirtyRegionManager
│   │   ├── Graphics/           # Drawing API and built-in C# renderer
│   │   ├── Fonts/              # FontManager, fallback resolver, WOFF2 decoder
│   │   ├── Events/             # EventDispatcher, event types & args
│   │   ├── Platform/           # MikoInput, MikoInteractionController (platform-agnostic)
│   │   ├── Hosting/            # MikoAppBuilder, MikoAppContext, HotReloadService
│   │   └── Utils/              # TreeTraversal, TextMeasurer, GeometryUtils
│   ├── Miko.Graphics.Skia/     # Optional SkiaSharp provider
│   ├── Miko.Windowing/         # Desktop host (Windows/Linux/macOS)
│   ├── Miko.Browser/           # Browser host (WebAssembly, WebGL 2 and Canvas 2D)
│   ├── Miko.Android/           # Android host
│   ├── Miko.iOS/               # iOS host
│   ├── Miko.Ionic/             # Ionic-style Razor component library
│   ├── Miko.DevTools/          # Runtime DOM / layout inspector
│   └── Miko.Razor.Compiler/    # Source generator for .razor components & routes
├── tests/Miko.Tests/           # xUnit + Shouldly unit tests
├── examples/                   # Runnable sample apps (see Examples)
└── templates/                  # dotnet new templates
```

### Platform abstraction

The core `Miko` library contains only **platform abstractions**: normalized input enums
(`MikoKey` / `MikoKeyModifiers`) and the platform-agnostic `MikoInteractionController`
(hit-testing, focus, click/dropdown handling, scrollbar & slider dragging, text editing,
cursor resolution, and event dispatch). Each platform implementation layer only owns the
window / GL surface / native input and forwards normalized events to the controller:

- **Miko.Windowing** — uses Win32, X11 and AppKit for windows and input. It presents through
  OpenGL on Windows and Linux, and through Metal by default on macOS.
- **Miko.Browser** — runs .NET WebAssembly, renders to a canvas using WebGL 2 or Canvas 2D and handles browser input and web native capabilities.
- **Miko.Android** — `MikoSurfaceView` hosts rendering and maps touch to pointer events.
- **Miko.iOS** — `MikoMetalView` hosts rendering on Metal and maps touch to pointer events.

## Build and test from source

```bash
# Build the solution
dotnet build miko.slnx

# Run all tests
dotnet test

# Run a specific test class
dotnet test --filter "FullyQualifiedName~Miko.Tests.Layout.BoxModelTests"

# Clean build artifacts
dotnet clean
```
