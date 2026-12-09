# Editor

`MikoEditor` is a multiline text editor with syntax highlighting, selection, undo, search, and diff viewing. Install [Miko.Components](./index.md).

## Edit a document

```razor
@using Miko.Components.Editor
@using Miko.Common
@using Miko.Styling

<button @onclick="ToggleDiff">@(_compare ? "Edit" : "Compare with original")</button>
<MikoEditor @bind-Value="_text" Language="csharp" Theme="@_theme"
            OriginalValue="@(_compare ? Original : null)"
            Style="@(new Style { Height = Length.Px(280) })" />

@code {
    private const string Original = "int limit = 10;";
    private string _text = "int limit = 20;";
    private bool _compare;
    private readonly EditorTheme _theme = EditorTheme.Dark with { Selection = Color.FromHex("#305779") };
    private void ToggleDiff() => _compare = !_compare;
}
```

Set `Language` to the language identifier used by your highlighter. Pass an `EditorServices` instance through `Services` to register custom language and formatter implementations. Set `OriginalValue` to display a diff against the baseline, `ReadOnly` to prevent edits, and `Theme` to select a light or dark palette.

## Parameters

| Parameter | Type | Default | Use |
| --- | --- | --- | --- |
| `Value` | `string` | `""` | Current document text. Bind it to keep the parent model in sync while typing. |
| `ValueChanged` | `EventCallback<string>` | `unset` | Receives the edited text and supplies the write side of `@bind-Value`. |
| `OriginalValue` | `string?` | `null` | Baseline for read-only diff mode. Supply the original text to compare it with Value. Set it back to null to edit. |
| `ReadOnly` | `bool` | `false` | Disables edits to a single document while still allowing inspection. |
| `Language` | `string` | `"plaintext"` | Language ID for tokenization and formatting. |
| `Services` | `EditorServices?` | `null` | Optional registry of language services and formatters keyed by language ID. |
| `Theme` | `EditorTheme` | `EditorTheme.Light` | Colors for the editor surface, syntax highlighting, selection and diff rows. |
| `Class` | `string?` | `null` | Appends classes to the editor canvas. |
| `Style` | `Style?` | `null` | Sets the canvas layout. The default is full width and 360 pixels high. |

## Styling and themes

Set `Style` for the editor's dimensions. The editor paints the gutter, text, selection and diff rows onto the canvas. Set `Theme` for those colors. The example derives a palette from `EditorTheme.Dark` and changes only `Selection`. Override `Added` and `Removed` for diff rows, `Gutter` for line numbers, and `Syntax` for token colors. Use `EditorTheme.Light` to switch back to the built-in light palette.
