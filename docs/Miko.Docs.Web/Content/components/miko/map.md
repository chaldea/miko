# Map

`MikoMap` displays a pannable, zoomable map backed by static map images, and can render app-supplied location markers. Install [Miko.Components](./index.md).

## Setup

Register a provider before building your app context. The default provider requests the Beijing sample from `/api/map` at `http://127.0.0.1:8080`. Run `dotnet run --project tools/Miko.MockServer` from the Miko repository for this example, or pass the address of a reachable instance to `AddMikoMap(baseUrl)`.

```csharp
using Miko.Components.Map;

builder.Services.AddMikoMap();
```

## Bind the map camera

```razor
@using Miko.Components.Map
@using Miko.Common
@using Miko.Styling

<button @onclick="Recenter">Recenter</button>
<p>Zoom @_camera.Zoom</p>
<MikoMap @bind-Camera="_camera" Markers="@_places"
         Style="@(new Style { Height = Length.Px(320) })" />

@code {
    private void Recenter() => _camera = MapCamera.Beijing;
    private MapCamera _camera = MapCamera.Beijing;
    private readonly MapMarker[] _places = [new(MapCamera.Beijing.Center, "Palace Museum")];
}
```

`CameraChanged` reports updates to the view. Assign a new `MapCamera` to move the map from your code. The configured `IMapProvider` supplies the tiles.

## Parameters

| Parameter | Type | Default | Use |
| --- | --- | --- | --- |
| `Camera` | `MapCamera` | `MapCamera.Beijing` | Center and integer zoom. Beijing starts at longitude 116.397, latitude 39.916, zoom 14. Zoom is clamped to 3–18. |
| `CameraChanged` | `EventCallback<MapCamera>` | `unset` | Reports the new view after panning or zooming. Use `@bind-Camera` for two-way updates. |
| `Markers` | `IReadOnlyList<MapMarker>?` | `null` | Positions with optional labels. Construct MapPoint with longitude first, latitude second. |
| `Class` | `string?` | `null` | Appends classes to the map container. |
| `Style` | `Style?` | `null` | Sets dimensions and decoration. The default viewport is full width and 360 pixels high. |

## Map imagery and styling

The root class is `miko-map`. Its canvas fills the viewport, with zoom buttons overlaid at the upper right. The example sets a 320-pixel height. For a full-page map, set the parent height and pass a `Style` with `Height = Length.Percent(100)`.

The provider supplies the cartography, including roads, labels, and their colors. For AMap imagery register `builder.Services.AddAMap(key)` with a Web Service key and use GCJ-02 marker coordinates. A custom `IMapProvider` supplies attribution and returns encoded image bytes from `GetImageAsync`.
