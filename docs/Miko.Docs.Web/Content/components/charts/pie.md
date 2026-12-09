# Pie

Use `PieChart` to compare parts of a whole. Give each category its own `PieSeries` so the chart can assign a slice, color, and legend item to it. A fixed maximum also lets the same component display progress toward a target. See [Charts Overview](./index.md#setup) for package registration and imports.

## Pie, doughnut and gauge

```razor
<PieChart Series="@_slices" LegendPosition="LegendPosition.Right" />

@code {
    private readonly ISeries[] _slices =
    [
        new PieSeries<double>([42]) { Name = "Desktop", InnerRadius = 50 },
        new PieSeries<double>([33]) { Name = "Android", InnerRadius = 50 },
        new PieSeries<double>([25]) { Name = "iOS", InnerRadius = 50 },
    ];
}
```

`InnerRadius` turns a pie into a doughnut. A gauge is a pie of one value over a maximum;
`GaugeGenerator` (in `LiveChartsCore.MikoView.Extensions`) builds the value and the background
series:

```razor
@using LiveChartsCore.MikoView.Extensions

<PieChart Series="@_gauge" InitialRotation="135" MaxAngle="270" MinValue="0" MaxValue="100" />

@code {
    private readonly ObservableValue _load = new(64);
    private PieSeries<ObservableValue>[] _gauge = null!;

    protected override void OnInitialized()
    {
        _gauge = GaugeGenerator.BuildSolidGauge(
            new GaugeItem(_load, s => { s.InnerRadius = 60; s.DataLabelsPosition = PolarLabelsPosition.ChartCenter; }),
            new GaugeItem(GaugeItem.Background, s => s.InnerRadius = 60));
    }
}
```

## Parameters

The [shared chart parameters](./index.md#shared-chart-parameters) also apply, including `Series`, `LegendPosition`, `TooltipPosition`, `ChartTheme`, and point events.

| Parameter | Type | Default | Use |
| --- | --- | --- | --- |
| `IsClockwise` | `bool` | `true` | Direction in which slices accumulate from the start angle. |
| `InitialRotation` | `double` | `0` | Start angle in degrees. Zero starts on the right and −90 at the top. |
| `MaxAngle` | `double` | `360` | Available sweep in degrees. Use 180 for a half circle or 270 for the gauge above. |
| `MinValue` | `double` | `0` | Value represented by the start of the sweep. |
| `MaxValue` | `double` | `NaN` | Value represented by the full sweep. NaN uses the series total. Set an explicit maximum for a progress gauge. |

## Styling slices

`InnerRadius` belongs to each `PieSeries`. Set it on all categories to give the doughnut a uniform hole. Set `Fill` on a series to keep a category color stable across charts, or let the chart theme choose its color. In the gauge example, the background series draws the unfilled track and `DataLabelsPosition` places the value label at the center. Updating `_load.Value` moves the gauge without replacing its series.
