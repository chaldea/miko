# Miko source projects

Start in [Miko](Miko/) for the core UI engine. Use the following directories to trace a feature into its controls, compiler or host.

| Area | Projects |
| --- | --- |
| Controls and themes | [Components](Miko.Components/), [Ionic](Miko.Ionic/), [Bootstrap](Miko.Bootstrap/) and [Charts](Miko.Charts/) |
| Compilation and code generation | [Razor compiler](Miko.Razor.Compiler/), [source generators](Miko.SourceGenerators/) and [chart generators](Miko.Charts.Generators/) |
| Native integration and windowing | [Native](Miko.Native/), [Windowing](Miko.Windowing/) and [Simulator](Miko.Simulator/) |
| Platform integration | [Android](Miko.Android/), [iOS](Miko.iOS/), [Browser](Miko.Browser/) and [HarmonyOS](Miko.HarmonyOS/) |
| Media | [FFmpeg video integration](Miko.Video.FFmpeg/) |
| Development support | [DevTools](Miko.DevTools/), [testing helpers](Miko.Testing/), [packaging](Miko.Packaging/), [documentation](Miko.Docs/) and [MCP server](Miko.McpServer/) |

See the [development guide](../DEVELOPMENT.md) for build instructions and the [test suites](../tests/README.md) for examples of exercising individual subsystems.
