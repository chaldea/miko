# GeoMap

Use `GeoMap` to compare a numeric measure across named regions. A heat series matches each observation to a land in the selected map. See [Charts Overview](./index.md#setup) for package registration and imports.

## Color countries by value

```razor
@using LiveChartsCore.Drawing
@using LiveChartsCore.MikoView.Drawing.Geometries

<GeoMap Series="@_heat" />

@code {
    private readonly HeatLandSeries[] _heat =
    [
        new HeatLandSeries
        {
            HeatMap = [new LvcColor(228, 245, 239), new LvcColor(11, 110, 79)],
            Lands = [new HeatLand { Name = "chn", Value = 12 }, new HeatLand { Name = "usa", Value = 9 }],
        },
    ];
}
```

Lands are named by their ISO 3166-1 alpha-3 code. The world map is bundled; `Maps.GetMapFromStreamReader`
loads another GeoJSON map. A drag pans the map.

## Parameters

| Parameter | Type | Default | Use |
| --- | --- | --- | --- |
| `Series` | `IEnumerable<IGeoSeries>?` | `null` | Geographic series. HeatLandSeries maps named lands to numeric weights. |
| `ActiveMap` | `DrawnMap?` | `null` | Geometry to render. The initial view uses the bundled world map. |
| `MapProjection` | `MapProjection` | `Default` | Default maps longitude and latitude directly to screen coordinates. Mercator uses Mercator projection. |
| `Stroke` | `Paint?` | `null` | Outline paint for lands. Borders start white. |
| `Fill` | `Paint?` | `null` | Base paint for lands without a heat value. The initial color is light gray. |
| `Background` | `Color` | `Transparent` | Color behind the map, for example the ocean surrounding the lands. |
| `Class` | `string?` | `null` | Appends classes to the miko-chart miko-geo-map canvas. |
| `Style` | `Style?` | `null` | Inline canvas layout. The default is full width and 300 pixels high. |

## Styling a geographic heat map

The example assigns two colors to `HeatLandSeries.HeatMap` so the lower value is pale and the higher value is dark green. To place intermediate colors at specific points along the scale, supply a `ColorStops` array with one stop per color. Set `Fill` on the map to distinguish countries with no observation from countries with a low measured value. Use `Stroke` to keep adjacent regions distinguishable and `Background` to color the space outside the land shapes.
