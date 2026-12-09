# Charts

`Miko.Charts` draws animated charts in a Miko app: line, area, column, row, scatter, stacked,
step, financial (candlesticks), box, heat, pie, doughnut, gauge, polar (radar) and geographic
heat maps. It is a port of [LiveCharts2](https://livecharts.dev) (MIT): the chart engine is
LiveCharts' own, and the drawing goes through Miko's rendering abstractions
([Custom Drawing](../../engine/drawing.md)) instead of SkiaSharp, so charts render on every Miko
platform and use Miko's text pipeline (font fallback, right-to-left text, complex scripts).

## Setup

Reference the package and register the charts on the app builder:

```bash
dotnet add package Miko.Charts --prerelease
```

```csharp
using Miko.Charts;

var builder = MikoAppBuilder.CreateDefault();
builder.Services.AddMikoCharts();
```

Then import the namespaces in `_Imports.razor`:

```razor
@using Miko.Charts
@using Miko.Common
@using Miko.Styling
@using LiveChartsCore
@using LiveChartsCore.Defaults
@using LiveChartsCore.Measure
@using LiveChartsCore.MikoView
@using LiveChartsCore.MikoView.Painting
```

`AddMikoCharts` takes options:

```csharp
builder.Services.AddMikoCharts(options =>
{
    options.DarkTheme = true;                       // dark axis, legend and tooltip colors
    options.FontFamily = "Inter, Arial, sans-serif"; // text of axes, legends, tooltips
    options.AnimationsSpeed = TimeSpan.FromMilliseconds(400);
});
```

LiveCharts keeps its settings per process, so the theme and font apply to every chart. Register
custom fonts with `FontManager` before the first chart renders ([Fonts & Text](../../guide/fonts.md)).

## Components

| Component | Draws | Main parameters |
| --- | --- | --- |
| [`CartesianChart`](./cartesian.md) | Series on x and y axes | `Series`, `XAxes`, `YAxes`, `Sections`, `ZoomMode`, `FindingStrategy` |
| [`PieChart`](./pie.md) | Pie, doughnut and gauge series | `Series`, `InitialRotation`, `MaxAngle`, `MinValue`, `MaxValue`, `IsClockwise` |
| [`PolarChart`](./polar.md) | Series on an angle and a radius axis | `Series`, `AngleAxes`, `RadiusAxes`, `TotalAngle`, `InnerRadius`, `InitialRotation` |
| [`GeoMap`](./geo-map.md) | A world map with lands colored by value | `Series`, `ActiveMap`, `MapProjection`, `Stroke`, `Fill` |

## Shared chart parameters

`CartesianChart`, `PieChart`, and `PolarChart` share the parameters below. Each component page covers its axes or geometry. [GeoMap](./geo-map.md#parameters) has its own parameter set.

| Parameter | Type | Default | Use |
| --- | --- | --- | --- |
| `Series` | `IEnumerable<ISeries>?` | `null` | Series to plot, in drawing order. The series type must match the chart. |
| `VisualElements` | `IEnumerable<IChartElement>?` | `null` | Additional chart elements such as labels, shapes, or needles. |
| `Title` | `IChartElement?` | `null` | Visual element for the title, for example a LabelVisual. |
| `LegendPosition` | `LegendPosition` | `Hidden` | Position of the series legend. Choose Top or Right to show series names. |
| `TooltipPosition` | `TooltipPosition` | `Auto` | Position of the tooltip. Hidden disables it. |
| `Legend` | `IChartLegend?` | `null` | Supplies a custom legend implementation. Initially the view uses its default legend. |
| `Tooltip` | `IChartTooltip?` | `null` | Supplies a custom tooltip implementation. Initially the view uses its default tooltip. |
| `LegendTextPaint` | `Paint?` | `null` | Paint for legend labels. Uses the theme when omitted. |
| `LegendBackgroundPaint` | `Paint?` | `null` | Paint for the legend panel. Uses the theme when omitted. |
| `TooltipTextPaint` | `Paint?` | `null` | Paint for tooltip labels. Uses the theme when omitted. |
| `TooltipBackgroundPaint` | `Paint?` | `null` | Paint for the tooltip panel. Uses the theme when omitted. |
| `DrawMargin` | `LiveChartsCore.Measure.Margin?` | `null` | Space around the plot. Automatic sizing accounts for axes and legend. |
| `AnimationsSpeed` | `TimeSpan?` | `null` | Transition duration. Falls back to the registered chart options and then the global settings. |
| `EasingFunction` | `Func<float, float>?` | `global setting` | Transition easing curve. Set to null to disable animations. |
| `ChartTheme` | `Theme?` | `null` | LiveCharts theme for this chart. When omitted the chart follows the global theme. |
| `Background` | `Color` | `Transparent` | Color behind the plot, expressed as a Miko color. |
| `Class` | `string?` | `null` | Appends classes to the miko-chart canvas. |
| `Style` | `Style?` | `null` | Inline style for the chart canvas, including width and height. |
| `DataPointerDown` | `EventCallback<IEnumerable<ChartPoint>>` | `unset` | Receives the hit points when the pointer goes down on plotted data. |
| `HoveredPointsChanged` | `EventCallback<ChartHoverChange>` | `unset` | Reports changes to the set of points under the pointer. |
| `UpdateFinished` | `EventCallback` | `unset` | Runs after a chart update has been measured. |

Legend and tooltip positions in the table are the initial library defaults. An app that configures `LiveCharts.DefaultSettings` can change them. Set `DarkTheme` during [registration](#setup) for dark axis, legend, and tooltip colors. Set `Background` for the actual canvas surface. To customize a single series, supply its `Fill` or `Stroke` as shown under [Paints](#paints).

A chart fills the width of its parent and is 300 pixels high. Size it with `Style` or `Class`:

```razor
<CartesianChart Series="@_series" Style="@(new Style { Height = Length.Px(220) })" />

@code {
    private readonly ISeries[] _series = [new ColumnSeries<double>([12, 18, 15])];
}
```

## Updating data

Charts follow their data:

- Assigning a new collection to a parameter replaces the series or axes.
- A collection that raises change notifications, such as `ObservableCollection<T>`, updates the
  chart when items are added, removed or replaced.
- Values that raise property changes (`ObservableValue`, `ObservablePoint`, `DateTimePoint`,
  `FinancialPoint` …) update the chart when they change.

Changes animate from the old values to the new ones. The chart redraws only while something moves,
so an idle chart costs no frames.

Change the data on the UI thread, which in Miko is the render thread: event handlers and
component methods already run there. From a timer or a background task, post the change through
the engine's dispatcher:

```csharp
[Inject] public MikoEngine? Engine { get; set; }

private readonly ObservableCollection<ObservableValue> _values = [];

private void OnTimer(object? _) => Engine?.Dispatcher.Post(() => _values.Add(new ObservableValue(Read())));
```

## Paints

A paint fills or strokes a series, an axis or a label:

| Paint | Draws with |
| --- | --- |
| `SolidColorPaint(LvcColor color, float strokeWidth = 1)` | One color. |
| `LinearGradientPaint(LvcColor[] stops, LvcPoint start, LvcPoint end)` | A linear gradient; points are fractions of the area drawn. |
| `RadialGradientPaint(LvcColor[] stops, LvcPoint? center, float radius)` | A radial gradient. |

Every paint also has `StrokeCap`, `StrokeJoin`, `PathEffect` (`DashEffect` for dashed lines),
`ImageFilter` (`DropShadow`, `Blur`), and for text `FontFamily` and `FontWeight`:

```csharp
new LineSeries<double>(values)
{
    Stroke = new SolidColorPaint(new LvcColor(33, 150, 243), 3) { PathEffect = new DashEffect([8, 4]) },
    Fill = new LinearGradientPaint(new LvcColor(33, 150, 243, 90), new LvcColor(33, 150, 243, 0),
        new LvcPoint(0.5f, 0), new LvcPoint(0.5f, 1)),
};

new Axis { LabelsPaint = new SolidColorPaint(new LvcColor(90, 90, 90)) { FontFamily = "Courier New" } };
```

## Rendering a chart to an image

`InMemoryCartesianChart`, `InMemoryPieChart` and `InMemoryPolarChart` (in
`LiveChartsCore.MikoView.Charts`) render a chart without a window, for reports and tests. The
chart's settings are on its `View`:

```csharp
var engine = new MikoEngineBuilder().Build();
var chart = new InMemoryCartesianChart(engine.Graphics) { Width = 800, Height = 400 };
chart.View.Series = [new LineSeries<double>([1, 5, 3, 8])];

chart.SaveImage("chart.png");                // or: using var surface = chart.GetImage();
```

## Differences from LiveCharts2

- Namespaces: `LiveChartsCore.SkiaSharpView` is `LiveChartsCore.MikoView`. The in-memory charts
  replace `SKCartesianChart`, `SKPieChart` and `SKPolarChart`, and the default tooltip and legend
  are `DefaultTooltip` and `DefaultLegend` in `LiveChartsCore.MikoView.Tooltips`.
- Colors are `LvcColor`, not `SKColor`. Fonts are `FontFamily` / `FontWeight` on a paint, not an
  `SKTypeface`; fallback for missing characters is automatic.
- `SVGPathGeometry` and `VariableSVGPathGeometry` take SVG path data as before; code that built
  an `SKPath` uses `Miko.Graphics.GraphicsPath` instead.
- There is no XAML: the chart properties are component parameters, and LiveCharts' commands
  (`DataPointerDownCommand` …) are `EventCallback` parameters.
- The wheel does not zoom (see [Cartesian interaction](./cartesian.md#interaction)).

`Miko.Charts` is a preview package: its API may change before 1.0.
