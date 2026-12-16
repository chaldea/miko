# BrowserService

Open a web page from the app using the host's browser.

Inject `IBrowserService` from `Miko.Native.Browser`. See [Setup](./index.md#setup) for registration.

## Methods

### OpenAsync

`Task OpenAsync(OpenOptions options)`

Launch the required `Url`. Completion means the host accepted the request. Loading may still be in progress.

### CloseAsync

`Task CloseAsync()`

Dismiss the presented browser where the host controls it.

## Events

### OnBrowserFinished

`event Action? OnBrowserFinished`

The user dismisses the browser. No arguments.

### OnBrowserPageLoaded

`event Action? OnBrowserPageLoaded`

The initial page loads successfully. No arguments. Subsequent navigation does not generate a history stream.

## OpenOptions

- Use an absolute HTTP or HTTPS `Url` for portability. `WindowName` selects the browser window target and defaults to `_blank` on Web.
- `ToolbarColor` requests a hex color such as `#264653` on compatible toolbars.
- `PresentationStyle` defaults to `BrowserPresentationStyle.Fullscreen`. `Popover` requests a popover on iPad. `Width` and `Height` are optional popover dimensions.

iOS provides the load and dismissal events. Android requests a Custom Tab and may open
the default browser. Android, desktop and HarmonyOS cannot dismiss the external browser
or observe these events. On Web, call `OpenAsync` directly from a click. A blocked popup
raises `InvalidOperationException` and `CloseAsync` requires a window the app can close.

## Open support from a button handler

```csharp
using Miko.Native.Browser;

public static class Support
{
    public static Task OpenAsync(IBrowserService browser) =>
        browser.OpenAsync(new OpenOptions
        {
            Url = "https://github.com/chaldea/miko/issues",
            ToolbarColor = "#264653"
        });
}
```
