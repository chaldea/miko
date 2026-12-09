# Miko Components

`Miko.Components` is a preview library of Razor controls for media, editing, maps, and remote access. Add it to the project that contains your Razor files.

```bash
dotnet add package Miko.Components --prerelease
```

| Component | Use it for |
| --- | --- |
| [Camera](./camera.md) | Device camera preview and still photos |
| [Editor](./editor.md) | Editable text, syntax highlighting, and diffs |
| [Map](./map.md) | Interactive maps and location markers |
| [Player](./player.md) | Video playback and on-screen comments |
| [Reader](./reader.md) | Books and comics |
| [Scanner](./scanner.md) | QR codes and barcodes from camera frames |
| [VNC](./vnc.md) | Remote desktop sessions |
| [Webcam](./webcam.md) | Network camera streams and controls |

Follow each component's setup for its Razor imports, service registration, and host requirements.

## Place a component in a page

Import the namespace for the control you need. This editor starts with a draft in the page model and writes changes back through `@bind-Value`.

```razor
@using Miko.Components.Editor

<MikoEditor @bind-Value="_draft" Theme="@EditorTheme.Dark" />

@code {
    private string _draft = "Meeting notes";
}
```

The editor runs with the standard engine services. For media controls, also register the capture or playback backend in each platform head. A map needs an image provider. The setup sections linked above show which registrations belong in the shared app and which belong in each host.

## Layout and appearance

Use `Style` to supply inline layout properties and `Class` to add an app stylesheet class to a component's root. Controls that fill their parent, such as the camera and scanner, need a parent with a definite height. Drawing options belong to the individual control: the editor has an `EditorTheme` for syntax and diff colors, while the player has `DanmakuSettings` for its overlay. See each component's parameter table for the options it accepts.
