# Camera

Use `MikoCamera` for a viewfinder with still capture controls. Use `MikoCameraView` for a preview inside your own interface, or give it an `ICameraFrameAnalyzer` to process preview frames.

## Setup

Install [Miko.Components](./index.md). Register a camera backend on the host builder with `UseSystemCamera()` for desktop, `UseAndroidCamera()` for Android, or `UseIosCamera()` for iOS. Mobile hosts need camera permission and the corresponding manifest or usage description. See the [native capabilities guide](../../guide/native.md) for platform configuration.

## Take a photo

```razor
@using Miko.Components.Camera
@using Miko.Platform.Camera

<p>@_status</p>
<div style="height: 400px">
    <MikoCamera CaptureOptions="@_options" PhotoTaken="@OnPhotoTaken" CaptureFailed="@OnCaptureFailed" />
</div>

@code {
    private readonly CameraCaptureOptions _options = new() { Quality = 85, MaxDimension = 1600 };
    private string _status = "Ready";

    private void OnPhotoTaken(CameraPhoto photo) => _status = $"Captured {photo.Width} × {photo.Height}";

    private void OnCaptureFailed(Exception error) => _status = error.Message;
}
```

`CaptureOptions` controls the still capture, and `PhotoTaken` supplies the encoded bytes in `CameraPhoto.Data`. Bind `Facing` to remember the selected lens, or set `Active` to pause capture when the page is hidden. See [Scanner](./scanner.md) for barcode capture.

## MikoCamera parameters

| Parameter | Type | Default | Use |
| --- | --- | --- | --- |
| `Facing` | `CameraFacing` | `Back` | Lens to open first. Pair with `FacingChanged` through `@bind-Facing` to remember the user's selection. |
| `FacingChanged` | `EventCallback<CameraFacing>` | `unset` | Reports the lens selected with the switch button. |
| `Flash` | `CameraFlashMode` | `Off` | Selects Off, On, or Auto for the still capture. |
| `FlashChanged` | `EventCallback<CameraFlashMode>` | `unset` | Reports a change made with the flash control. |
| `Resolution` | `CameraResolution` | `High` | Requested preview preset. The backend chooses an available size. |
| `CaptureOptions` | `CameraCaptureOptions` | `new()` | Output encoding (JPEG by default), JPEG quality (90), longest side in pixels, and whether to mirror a selfie. The flash setting comes from `Flash`. |
| `Capturing` | `EventCallback<CameraCapturingEventArgs>` | `unset` | Runs before capture. Set `Cancel` on the event arguments to skip the shot. |
| `PhotoTaken` | `EventCallback<CameraPhoto>` | `unset` | Receives encoded bytes, format and dimensions. Call `photo.SaveAsync(path)` to write the result. |
| `CaptureFailed` | `EventCallback<Exception>` | `unset` | Receives an error from the capture attempt. |
| `Close` | `EventCallback` | `unset` | Handle the close button or system back action. Providing a handler shows the close button. |
| `ShowFlashButton` | `bool` | `true` | Show the flash selector. |
| `ShowSwitchButton` | `bool` | `true` | Show the lens switch. |
| `Active` | `bool` | `true` | Set to false to release the device when the camera is hidden. |
| `Texts` | `CameraViewTexts` | `new()` | Supplies localized labels and camera status messages. |
| `Class` | `string?` | `null` | Adds classes to the camera root. |
| `Style` | `Style?` | `null` | Supplies additional inline layout or decoration on the root. |

## Building a custom preview

Use `MikoCameraView` when the app supplies its own controls. This example keeps the whole frame visible in a fixed-height region and reports when the camera starts delivering frames.

```razor
@using Miko.Components.Camera
@using Miko.Platform.Camera

<div style="height: 240px">
    <MikoCameraView Fit="CameraFit.Contain" StateChanged="@OnStateChanged" />
</div>
<p>@_state</p>

@code {
    private CameraSessionState _state;
    private void OnStateChanged(CameraSessionState state) => _state = state;
}
```

| Parameter | Type | Default | Use |
| --- | --- | --- | --- |
| `Facing` | `CameraFacing` | `Back` | Requests the back, front, or external camera. |
| `DeviceId` | `string?` | `null` | Selects a specific device from the backend's device list and takes precedence over Facing. |
| `Resolution` | `CameraResolution` | `High` | Requested preview resolution. |
| `Active` | `bool` | `true` | Opens the camera while active and releases it when false. |
| `Torch` | `bool` | `false` | Requests continuous light on supported hardware. |
| `Zoom` | `float` | `1` | Magnification factor, limited by the camera. |
| `Fit` | `CameraFit` | `Cover` | Cover fills and crops the preview. Contain preserves the whole frame with letterboxing. |
| `Mirror` | `bool?` | `null` | By default the front preview is mirrored. Set explicitly to override. |
| `Analyzer` | `ICameraFrameAnalyzer?` | `null` | Receives luminance frames on a worker thread. |
| `ShowStatus` | `bool` | `true` | Displays built-in status and retry controls. |
| `Texts` | `CameraViewTexts` | `new()` | Localizes preview status and controls. |
| `StateChanged` | `EventCallback<CameraSessionState>` | `unset` | Reports camera session transitions, including Running and Error. |
| `ChildContent` | `RenderFragment?` | `null` | Places custom content over the preview. |
| `Class` | `string?` | `null` | Adds classes to the preview container. |
| `Style` | `Style?` | `null` | Adds inline styling to the preview container. |

## Styling

The camera and preview fill their parent. Give that parent a definite height as in the examples. Use `Fit` on a custom preview to control cropping and `ShowFlashButton` or `ShowSwitchButton` on the capture UI to choose its controls. The shutter, preview, and status elements expose the classes `miko-camera-shutter`, `miko-camera-preview`, and `miko-camera-status`. The built-in camera provides its own black viewfinder and control colors.
