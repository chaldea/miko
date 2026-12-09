# Cartesian

Plot series on x and y axes. See [Charts Overview](./index.md#setup) for package registration and imports.

## Compare monthly revenue with a target

```razor
<CartesianChart @ref="_chart" Series="@_series" XAxes="@_xAxes"
                LegendPosition="LegendPosition.Top" ZoomMode="ZoomAndPanMode.X" />
<button @onclick="ZoomIn">Zoom in</button>

@code {
    private CartesianChart? _chart;
    private void ZoomIn() => _chart?.Zoom(ZoomDirection.ZoomIn);

    private readonly ISeries[] _series =
    [
        new ColumnSeries<double>([42, 55, 61, 48, 70, 82]) { Name = "Revenue" },
        new LineSeries<double>([38, 41, 52, 50, 60, 74]) { Name = "Target", Fill = null },
    ];

    private readonly Axis[] _xAxes = [new Axis { Labels = ["Jan", "Feb", "Mar", "Apr", "May", "Jun"] }];
}
```

The columns show actual revenue. The line joins the monthly targets, and the labels on the first x axis map each point index to its month.

Series and axes are LiveCharts objects: `LineSeries<T>`, `ColumnSeries<T>`, `RowSeries<T>`,
`ScatterSeries<T>`, `StepLineSeries<T>`, `StackedAreaSeries<T>`, `StackedColumnSeries<T>`,
`StackedRowSeries<T>`, `StackedStepAreaSeries<T>`, `CandlesticksSeries<T>`, `BoxSeries<T>`,
`HeatSeries<T>`, and the axis types `Axis`,
`DateTimeAxis`, `TimeSpanAxis`, `LogaritmicAxis`, `PolarAxis`. Their properties are the ones
documented by LiveCharts, so the [LiveCharts samples](https://livecharts.dev/docs/blazor/2.0.0/samples.lines.basic)
apply: replace `LiveChartsCore.SkiaSharpView` with `LiveChartsCore.MikoView` and `SKColor` with
`LvcColor`.

## Interaction

- **Tooltips** show the points under the pointer, on hover with a mouse and on press with touch.
  `TooltipPosition="TooltipPosition.Hidden"` turns them off; `FindingStrategy` chooses which
  points a cartesian chart reports.
- **Clicks**: `DataPointerDown` receives the points under the pointer.
- **Panning**: with a `ZoomMode` that includes panning (`ZoomAndPanMode.X`, `Y`, `Both`), a drag
  pans the axes. A drag with the secondary mouse button draws a zoom section.
- **Zooming**: Use a button to zoom this chart programmatically. Call
  `CartesianChart.Zoom(ZoomDirection.ZoomIn)` from a button, through an `@ref`.

## Parameters

The [shared chart parameters](./index.md#shared-chart-parameters) also apply, including `Series`, `LegendPosition`, `TooltipPosition`, `ChartTheme`, and point events.

| Parameter | Type | Default | Use |
| --- | --- | --- | --- |
| `XAxes` | `IEnumerable<ICartesianAxis>?` | `null` | Horizontal axes. The default view has one x axis. Use Labels for categories or a Labeler for numeric values. |
| `YAxes` | `IEnumerable<ICartesianAxis>?` | `null` | Vertical axes. The default view has one y axis. |
| `Sections` | `IEnumerable<IChartElement>?` | `null` | Draw highlighted ranges, such as a RectangularSection marking a target band. |
| `DrawMarginFrame` | `IChartElement?` | `null` | Frame around the data area, for example a DrawMarginFrame. |
| `ZoomMode` | `ZoomAndPanMode` | `None` | Axes and gestures allowed to zoom or pan. The example enables horizontal navigation. |
| `ZoomingSpeed` | `double` | `0.2` | Fraction controlling the size of a zoom step. |
| `FindingStrategy` | `FindingStrategy` | `Automatic` | Controls how the chart selects nearby points for tooltips and hit testing. |
| `MatchAxesScreenDataRatio` | `bool` | `false` | Give one data unit the same screen length on both axes. |

## Styling

Set `Stroke` on the target line to change its color and thickness. The example sets `Fill = null` so the columns remain visible behind the line. Use `LabelsPaint` on an axis for the tick labels. These paints use LiveCharts colors. The host canvas uses Miko's `Style` for sizing. See [Paints](./index.md#paints) for concrete paint constructors.
