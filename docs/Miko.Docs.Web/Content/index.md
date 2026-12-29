---
layout: home
title: Miko
---

## Why Miko?

Miko compiles Razor components into an element tree and draws the UI with its built-in C#
renderer. Desktop apps use native windows and both desktop templates publish with Native AOT
by default in Release.

The same components can run in a browser through WebAssembly. Learn how
[graphics providers](./engine/drawing.md) and [platform hosts](./packages.md) work together.

See [Known Limitations](./guide/known-limitations.md) for the current feature boundaries.

## A taste of the code

Author a page in Razor:

```razor
@page "/about"
@namespace MyApp.Pages

<h1>About</h1>
<p>Hello from Miko!</p>
```

…or drive the engine directly without Razor:

```csharp
var root = new DivElement { Class = "container" };
root.AddChild(new H1Element { TextContent = "Hello Miko" });

var engine = new MikoEngineBuilder().Build();
engine.Initialize(root, new List<StyleSheet> { styleSheet }, canvas, 800, 600);
engine.Render(canvas);
```

Head to the [Getting Started](./guide/getting-started.md) guide to scaffold your first app.
