# Scanner

`MikoBarcodeScanner` reads QR codes and other barcodes from a live device camera. It uses the same package, host backend, and camera permission as [Camera](./camera.md#setup).

## Scan a QR code or product barcode

```razor
@using Miko.Components.Scanner

<p>@_result</p>
<button @onclick="ScanAgain">Scan again</button>
<div style="height: 360px">
    <MikoBarcodeScanner @ref="_scanner" Formats="@Formats" CodeScanned="@OnScanned"
                        Hint="Center a QR code or EAN-13 barcode in the frame" />
</div>

@code {
    private const BarcodeFormats Formats = BarcodeFormats.QrCode | BarcodeFormats.Ean13;
    private MikoBarcodeScanner? _scanner;
    private string _result = "Ready";

    private void ScanAgain()
    {
        _result = "Ready";
        _scanner?.Reset();
    }

    private void OnScanned(BarcodeResult code) => _result = code.Text;
}
```

A successful scan latches the result. `Reset()` clears it and arms the scanner for the next item. Move the first code out of the frame before resetting if each item should count once.

Use `Formats` to limit decoding to the formats your app accepts. `BarcodeResult` includes the decoded text, detected format, and corner positions. Handle `Close` to dismiss the view, or set `Active` to pause scanning.

## Parameters

| Parameter | Type | Default | Use |
| --- | --- | --- | --- |
| `Formats` | `BarcodeFormats` | `QrCode` | Flags selecting the symbologies to decode. Combine values with the bitwise OR operator. Changing formats restarts scanning. |
| `Facing` | `CameraFacing` | `Back` | Lens used for scanning. |
| `Resolution` | `CameraResolution` | `Medium` | Requested capture resolution. The backend chooses an available size. |
| `Active` | `bool` | `true` | Set to false to release the camera while the scanner is hidden. |
| `CodeScanned` | `EventCallback<BarcodeResult>` | `unset` | Receives a decoded result on the UI thread. Inspect Text and Format to handle different code types. |
| `Close` | `EventCallback` | `unset` | Handle the close button and system back. Providing a callback displays the button. |
| `Hint` | `string?` | `null` | Text under the frame. The built-in prompt follows Formats. An empty string hides the hint. |
| `Texts` | `CameraViewTexts` | `new()` | Labels for the camera status and retry controls. Set Hint separately to localize the scan prompt. |
| `Class` | `string?` | `null` | Appends classes to the scanner container. |
| `Style` | `Style?` | `null` | Adds inline styling to the scanner container. |

## Styling the scan area

Give the parent a definite height, as in the example. The scanner fills it with a camera preview and draws the scan frame and hint onto the `miko-barcode-frame` canvas. Use `Hint` to change the prompt. To supply your own frame artwork and layout, compose a [camera preview](./camera.md#building-a-custom-preview) with a frame analyzer and place the overlay in its child content.
