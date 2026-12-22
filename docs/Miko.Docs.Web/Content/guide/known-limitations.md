# Known Limitations

This page describes the limits of the current implementation. Check the documentation for the
version of Miko you use, especially when upgrading from a preview.

## Accessibility

Miko exposes an on-demand accessibility tree on Android, iOS, macOS, Windows, Linux and
[HarmonyOS with a compatible Framework](#harmonyos-dependencies). Common roles, names, values and states are mapped. Support for ARIA roles,
accessible names and actions is partial. For example, Windows UI Automation can read a text field's
value through `ValuePattern` but cannot set it. Test focus, navigation and spoken feedback with the
target screen reader.

The [browser host](./publishing-browser.md) draws to a canvas without exposing individual controls
as accessible HTML elements. [ScreenReaderService](../native/screen-reader.md) can announce text on
some hosts even when it cannot detect a screen reader.

## Text and localization

See [Localization & Right-to-Left](./localization.md) for supported scripts, bidirectional text
and font fallback.

### No dictionary line breaking

Thai, Lao, Khmer and Myanmar text, which does not separate words with spaces, breaks only at
spaces. A long line in one of these scripts overflows instead of wrapping between words.

### Partial right-to-left mirroring

Text, inline content, flex layout and block placement follow `Direction`. Grid columns, table
columns, absolutely positioned elements without offsets, scrollbars and multi-line column
`FlexWrap` do not. In a right-to-left text input, a value longer than the field scrolls as it does
left-to-right, and clicking puts the caret at the end. `dir="auto"` and `unicode-bidi` are not
supported. `text-align: justify` behaves like `start`.

## CSS subset

Miko implements a subset of CSS. The following features are **not supported**:

### Selectors

Only the pseudo-classes and pseudo-elements listed in [Styling](./styling.md) are supported. Among
the missing ones are `:focus-visible`, `:visited`, `::selection`, `::marker` and `::first-line`.

### Positioning and layout

- Grid layout does not support `grid-auto-flow: column` / `dense`, `subgrid`, or track lists in
  `grid-auto-rows` / `grid-auto-columns` (a single track size only)
- A `position: sticky` element with `z-index: auto` paints above its siblings, not in a page-wide
  layer of positioned elements

### Visual effects

- `filter` on an element itself. [Backdrop filters](./css.md#backdrop-filters) can affect the content behind it.
- `object-fit` and `object-position` for images
- `clip-path`
- `text-shadow`

### CSS is compiled, not loaded

CSS in components (`style="…"`, `<style>`, `.razor.css`) is translated into C# when they compile —
see [CSS in Razor Components](./css.md). There is no loading of `.css` files at run time, no
`@import` or `@font-face`, and a CSS string built at run time is not parsed. The compiler warns
about unsupported rules. It accepts `!important` with normal precedence.

## Input and interaction

### Single-pointer touch only

Android, iOS and HarmonyOS track only the primary pointer. Miko does not recognize pinch-to-zoom
or two-finger rotation gestures.

### Soft keyboard on Android 8–10

On Android 8.0–10 (API 26–29) the soft keyboard may cover input fields depending on the window's
`windowSoftInputMode`. On Android 11 (API 30) and later and on iOS, the page is laid out above
the docked keyboard and the focused field scrolls into view.

### iOS IME composition

The iOS text input implementation supports IME composition (Japanese kana, Chinese pinyin), but **tap-to-position inside text** and **selection handles** are not implemented. You can type and compose, but tapping inside the text does not move the caret (it stays where typing left it).

### HarmonyOS input and state

The host accepts committed text. IME pre-edit text and hardware keyboard shortcuts are not mapped.
If the system destroys the surface or process, the app recreates its navigation state. Save any
data you need to recover separately.

## Component libraries

### Native services vary by platform

The preview packages expose an evolving API. A service can resolve through dependency injection
even if an operation is unavailable. Check the
[capability table](../native/index.md#capability-support) and handle unsupported operations,
permission denial and cancellation separately. For example, only the simulator implements splash
screen control. Browser files in the in-memory filesystem disappear on reload. Browser and
HarmonyOS local notifications support immediate delivery only.

### Ionic navigation and gestures

- The app controls [menu](../components/ionic/menu.md) visibility with `IsOpen`. Wire the menu
  button's `OnClick` to open the drawer. Only the overlay presentation is available.
- [Tabs](../components/ionic/tabs.md) share a navigation stack. Switching tabs clears the stack.
- [Sliding items](../components/ionic/item.md) open or close on release after a horizontal swipe.
  The row does not follow the finger continuously.
- [Range](../components/ionic/range.md) supports a single knob. Dual knobs, ticks and Ionic's
  `ionChange` and knob-move events are unavailable.

### IonDatetime differences

`IonDatetime` covers every presentation (calendar and wheels), min/max and value constraints, multiple dates and locales. Its calendar shows one month at a time and pages without Ionic's sliding strip, arrow keys do not move between days, and the date texts come from .NET culture data instead of the browser's `Intl`, so some differ in detail (see [Datetime](../components/ionic/datetime.md#locale-and-time)). `IonDatetimeButton` does not find its datetime by id: the app passes the texts and opens the datetime.

### Virtualized lists are vertical

`Virtualize` (see [Razor Components](./razor-components.md#long-lists-virtualize)) renders only the visible
items of a vertical list. Horizontal lists and grids that wrap several items per row are not
virtualized, and selectors that depend on an item's position among its siblings (`:first-child`,
`:last-child`, `:nth-child()`) see only the rendered items. A list inside an `IonList` with `Inset`
does not know which rendered item is the last of the whole list.

## Publishing

### Desktop trimming and Native AOT

Both [desktop templates](./publishing-desktop.md#trimming-and-native-aot) enable Native AOT
for Release publishing. Test the published binary on each target OS, especially components and
services created through reflection. Use `-p:PublishAot=false` for a managed publish.

### HarmonyOS dependencies

Use workload 11.0.2 with the matching Framework, NDK bindings and graphics packages. The
host requires `AccessibilityNodeProvider`, `DocumentViewPicker` and `PlatformServices`.
Check that the app and host resolve the same Framework version
before [publishing a HAP](./publishing-harmonyos.md#publish-a-hap).
