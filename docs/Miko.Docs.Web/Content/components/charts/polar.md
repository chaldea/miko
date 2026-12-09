# Polar

Use `PolarChart` when the angular order of values matters. In a radar chart, each spoke stands for one category and the distance along it represents the measured value. See [Charts Overview](./index.md#setup) for package registration and imports.

## Radar chart

```razor
<PolarChart Series="@_series" AngleAxes="@_axes" />

@code {
    private readonly ISeries[] _series =
    [
        new PolarLineSeries<double>([4, 3, 5, 2]) { IsClosed = true, LineSmoothness = 0 },
    ];

    private readonly PolarAxis[] _axes =
    [
        new PolarAxis { Labels = ["Speed", "Power", "Focus", "Range"], MinStep = 1, ForceStepToMin = true },
    ];
}
```

Set `AngleAxes` for the labels around the chart and `RadiusAxes` for the radial scale.
Use `InitialRotation` to rotate the plot or `InnerRadius` to leave space in the center.

## Parameters

The [shared chart parameters](./index.md#shared-chart-parameters) also apply, including `Series`, `LegendPosition`, `TooltipPosition`, `ChartTheme`, and point events.

| Parameter | Type | Default | Use |
| --- | --- | --- | --- |
| `AngleAxes` | `IEnumerable<IPolarAxis>?` | `null` | Angular scale. The default view has one angle axis. Supply category labels in the same order as the series values. |
| `RadiusAxes` | `IEnumerable<IPolarAxis>?` | `null` | Radial scale. Set its limits to compare several series on a consistent range. |
| `FitToBounds` | `bool` | `false` | Fit the plot to the control bounds. Leave false to preserve its round shape. |
| `TotalAngle` | `double` | `360` | Sweep in degrees. Reduce it for a partial circle. |
| `InnerRadius` | `double` | `0` | Empty radius in pixels at the center. |
| `InitialRotation` | `double` | `-90` | Orientation of the first spoke in degrees. The default starts at the top. |

## Styling a radar series

The example uses `IsClosed = true` to connect the last category to the first and `LineSmoothness = 0` for straight polygon edges. Set `Fill = null` on each `PolarLineSeries` to compare outlines without obscuring overlapping series. Use `Stroke` to assign contrasting line paints and `Name` with a visible `LegendPosition` to identify each series. [Chart paints](./index.md#paints) describe the available paint types.
