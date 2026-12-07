# Miko CSS extensions

## Glass backgrounds

Use `backdrop-filter` on a transparent or translucent panel. Miko samples the content already painted behind its border box, clips the result to the corner radii, then paints the panel background, border and children. An opaque panel background covers the effect.

```css
.toolbar {
    backdrop-filter: glass(regular);
    border-radius: 12px;
}
.preview {
    backdrop-filter: glass(4px, 140%, rgba(255, 160, 70, .32));
}
```

| Preset | Blur | Saturation | Tint | Lens zoom |
| --- | ---: | ---: | --- | ---: |
| `regular` | 10px | 125% | #ffffff40 | 1 |
| `dark` | 14px | 85% | #0c121e91 | 1 |
| `tinted` | 9px | 140% | #5a78e65c | 1 |
| `liquid` | 1.5px | 115% | #ffffff22 | 1.18 |

`glass(blur, saturation, tint)` accepts three arguments in order. Blur is a nonnegative radius in logical pixels. Saturation accepts a nonnegative factor or percentage (`1` and `100%` preserve saturation). Tint is a CSS color, including its alpha. Custom CSS materials use a lens zoom of 1. The liquid preset magnifies the backdrop with a smooth transition at the edges. All presets use Miko’s shared Skia renderer.

In C#, assign an ordered list to `Style.BackdropFilter`. The material types live in `Miko.Common`.

```csharp
new Style
{
    BackdropFilter = new List<BackdropEffect>
    {
        new BackdropEffect.Glass(new GlassMaterial(4, 1.4f, new Color(255, 160, 70, 82)))
    }
}
```

Open **Backdrop filters** in IonicDemo to compare each material with an unfiltered set of stripes.
