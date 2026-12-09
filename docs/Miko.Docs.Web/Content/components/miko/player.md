# Player

`MikoPlayer` provides native video playback controls with optional danmaku (on-screen comments). Install [Miko.Components](./index.md).

## Setup

```csharp
using Miko.Components.Player;

builder.Services.AddMikoPlayer();
```

Register the host's video backend before building the app context. Use `UseSystemVideo()` on desktop, `UseAndroidVideo()` on Android, or `UseIosVideo()` on iOS. Supported formats depend on the backend.

## Play a bundled video

```razor
@using Miko.Components.Player
@using Miko.Components.Player.Danmaku
@using Miko.Common
@using Miko.Styling

<MikoPlayer Source="@_clip" Danmaku="@_captions" DanmakuSettings="@_overlay"
            Style="@(new Style { Height = Length.Px(300) })" />

@code {
    private readonly MediaSource _clip = MediaSource.Parse("res://Assets/clip.mp4");
    private readonly DanmakuItem[] _captions =
    [
        new(TimeSpan.FromSeconds(2), "Start of the route", DanmakuMode.Top),
    ];
    private readonly DanmakuSettings _overlay = new() { FontSize = 18, Area = 0.4f };
}
```

Replace the sample source with your embedded asset or a media URL. For `res://` sources, see [Images and video](../../guide/elements.md#images-and-video) for resource setup. Set `AutoPlay` and `Loop` to control playback and supply timed comments through `Danmaku`.

## Parameters

| Parameter | Type | Default | Use |
| --- | --- | --- | --- |
| `Source` | `MediaSource` | `default` | Video to open. Changing the source loads the new media into the player. |
| `MimeType` | `string?` | `null` | Optional media type hint for the video backend. |
| `Poster` | `string?` | `null` | Image source for the preview before video frames arrive. |
| `AutoPlay` | `bool` | `false` | Request playback when opening a source. |
| `Loop` | `bool` | `false` | Restart at the end of the clip. |
| `Muted` | `bool` | `false` | Mute the audio while preserving the volume setting. |
| `Volume` | `float` | `1` | Audio level from 0 (silent) to 1 (full). |
| `PlaybackRate` | `float` | `1` | Playback speed multiplier. The controller accepts 0.25× through 4×. |
| `LongPressPlaybackRate` | `float` | `2` | Temporary speed while holding the picture. Set to 0 to disable this gesture. |
| `ControlsHideDelay` | `TimeSpan` | `5 seconds` | Idle time before hiding the controls during playback. Zero keeps the controls visible. |
| `Danmaku` | `IReadOnlyList<DanmakuItem>` | `empty` | Timed comments. Each item specifies a media timestamp, text, display mode and optional color. |
| `DanmakuSettings` | `DanmakuSettings` | `new()` | Controls overlay visibility, opacity, font size, duration, screen area and simultaneous comment limit. |
| `Class` | `string?` | `null` | Appends classes to the player root. |
| `Style` | `Style?` | `null` | Sets inline layout and decoration, including a height for the inline player. |

## Styling the player and comments

The inline player defaults to full width and a 16:9 aspect ratio. An explicit height sets the viewport for the video and its controls. Fullscreen mode sizes the player to the screen. Use the root class `miko-player` to identify the control in an app stylesheet.

The example pins a comment to the top two seconds into playback. Use `DanmakuMode.Scroll` for moving comments and `Bottom` for a fixed bottom row. The settings apply to the whole overlay. `Area` is the fraction of the video height available for comments (0.2–1), `Opacity` ranges from 0–1, and `FontSize` accepts 12–48. Individual comments default to white and can set their own `Color`.
