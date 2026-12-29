# Packages

Miko ships as a small set of NuGet packages. Reference only the ones you need: the core
engine, a component library, the platform host(s) for your targets, and (optionally) dev
tools and templates.

| Package | Description |
| --- | --- |
| [`Miko`](https://www.nuget.org/packages/Miko) | DOM, styling, layout and the built-in C# renderer. |
| `Miko.Graphics.Skia` | Optional SkiaSharp provider with HarfBuzz text shaping. See [Choosing a graphics provider](./engine/drawing.md#choosing-a-graphics-provider). |
| [`Miko.Ionic`](https://www.nuget.org/packages/Miko.Ionic) | Ionic-style Razor component library (tabs, side menu, icons). |
| [`Miko.Native`](https://www.nuget.org/packages/Miko.Native) | [18 native services](./native/index.md) with a stable asynchronous API in 1.0. Platform hosts supply implementations. |
| [`Miko.DevTools`](https://www.nuget.org/packages/Miko.DevTools) | Runtime debugging tools: DOM and layout tree, console, and resource inspector. Development only. |
| [`Miko.Simulator`](https://www.nuget.org/packages/Miko.Simulator) | Device simulator host for previewing mobile apps on desktop. Development only. |
| [`Miko.McpServer`](https://www.nuget.org/packages/Miko.McpServer) | MCP debug server that exposes a running app over localhost. Development only. |
| [`Miko.Components`](https://www.nuget.org/packages/Miko.Components) | Extended components (native video player, danmaku, camera, barcode scanner, network camera with pan / tilt, VNC remote desktop). |
| [`Miko.Charts`](https://www.nuget.org/packages/Miko.Charts) | Animated charts ported from LiveCharts2: cartesian, pie, polar and map. See [Charts](./components/charts/index.md). |
| [`Miko.Testing`](https://www.nuget.org/packages/Miko.Testing) | Utilities for rendering components and checking styles, layout and interactions in unit tests. |
| [`Miko.Razor.Compiler`](https://www.nuget.org/packages/Miko.Razor.Compiler) | Source generator that compiles `.razor` components and routes. |
| [`Miko.Templates`](https://www.nuget.org/packages/Miko.Templates) | `dotnet new` templates for scaffolding Miko apps. |

## Platform host packages

The core `Miko` library is platform-agnostic. Each platform you target adds a thin host
package that owns the window / surface / native input:

| Package | Platform |
| --- | --- |
| `Miko.Windowing` | Desktop — Windows (Win32), Linux (X11), macOS (AppKit). |
| `Miko.Browser` | Browser — .NET WebAssembly, WebGL 2 or Canvas 2D, and web native capabilities. |
| `Miko.Android` | Android. |
| `Miko.iOS` | iOS. |
| `Miko.HarmonyOS` | HarmonyOS API 15+ — XComponent and OpenGL ES. |

A typical desktop app references `Miko` (+ optional `Miko.Ionic` /
`Miko.DevTools`), `Miko.Razor.Compiler`, and `Miko.Windowing`. A cross-platform app
references the platform host packages from each respective head project (see
[Project Structure](./guide/project-structure.md)).

## Getting the packages

The quickest path is the templates package, which scaffolds a project with the right
references already wired up:

```bash
dotnet new install Miko.Templates
dotnet new miko-razor -o MyApp
```

To add the engine to an existing project manually:

```bash
dotnet add package Miko
dotnet add package Miko.Windowing   # for a desktop window
```
