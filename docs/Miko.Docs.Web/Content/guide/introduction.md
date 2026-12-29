# What is Miko?

**Miko** is a native, cross-platform UI engine for .NET. Write your UI in
[**Razor components**](https://learn.microsoft.com/aspnet/core/blazor/components/).
Miko compiles each component into code that builds an element tree, then computes
styles and layout and paints the result with its **built-in C# renderer**.

The default renderer ships in `Miko` and has no dependency on SkiaSharp or HarfBuzzSharp.
Platform hosts supply GPU acceleration. You can also render to a software surface
or [select a different graphics provider](../engine/drawing.md) such as `Miko.Graphics.Skia`.

```text
Razor components  ─►  Element tree  ─►  Style and layout  ─►  Drawing commands
```

See [Known Limitations](./known-limitations.md) for the current feature boundaries.

## Highlights

- 🪶 **Lightweight deployment** — native apps run without an embedded browser or WebView.
- ⚡ **GPU acceleration** — hosts use Metal, OpenGL, OpenGL ES or WebGL 2. The browser
  can also present software-rendered frames through Canvas 2D.
- 🖥️ **Cross-platform** — one codebase runs on Windows, macOS, Linux, Android, iOS, HarmonyOS and the browser.
- 🚀 **Trimming & AOT-aware** — the routing and rendering paths are designed for
  trimmed / Native AOT publishing for fast startup and small, self-contained binaries.
- 🔥 **Hot reload** — edit a `.razor` component and see the change without restarting.
- ⚛️ **Reuse your Blazor skills (and components)** — Razor components, layouts, routing,
  and data binding work the way you expect; many existing Blazor components can be
  recompiled to render natively with Miko instead of in a browser.

## Why Miko?

### vs. Electron / WebView-based UIs

- **Native windows.** Desktop apps use Win32, AppKit or X11 and draw directly into the window.
- **Pure .NET.** Your UI logic, layout, and rendering all run in one process.
  Both desktop templates publish with Native AOT by default in Release.

### vs. .NET MAUI

- **Razor instead of XAML.** Miko's layout DSL is Razor + a CSS-like styling model, so
  you build UIs with HTML/Razor knowledge instead of learning XAML and its binding syntax.
- **Shared controls.** Miko draws its own widgets using the same layout and painting
  code across platforms.
- **Bring your Blazor components.** Because the component model is Razor, much of an
  existing Blazor app can be recompiled to render natively with Miko — no browser required.

## Feature overview

- ⚛️ **Razor as the UI DSL** — author your UI as `.razor` components with routing,
  layouts, data binding, and **hot reload**; a source generator compiles them ahead of
  time into element-building code.
- 🎨 **Browser-like rendering pipeline** — DOM construction → style cascade → layout →
  incremental painting through `Miko.Graphics`.
- 🧩 **Rich element set** — `div`, `span`, `p`, `h1`–`h6`, `button`, `input`, `select`,
  `img`, lists, and tables.
- 💅 **CSS-like styling** — stylesheets with tag / class / id / pseudo-class / compound
  selectors, specificity-based cascade, and inline styles.
- 📐 **Box model & layout** — full content/padding/border/margin box model with **block**,
  **inline**, **flex**, **grid**, and **table** layout algorithms.
- ⚡ **Incremental rendering** — dirty-region tracking and merging repaint only what changed.
- ✍️ **Typography** — font registration (TTF/OTF/WOFF/WOFF2), a configurable fallback
  chain, and text measurement.
- 🖱️ **Events** — DOM-style event dispatch with capture and bubbling.
- 🛠️ **Dev tools** — inspect the DOM and layout tree at runtime.

## Where to next?

- New to Miko? Start with [Getting Started](./getting-started.md).
- Want to understand how a frame is produced? See the
  [Pipeline Overview](../engine/overview.md).
- Prefer to skip Razor and build the DOM by hand? See
  [Using the Engine Directly](../engine/direct-api.md).
