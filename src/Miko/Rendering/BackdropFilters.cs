using Miko.Common;

#if MIKO_MANAGED
namespace Miko.Rendering;
#else
namespace Miko.Graphics.Skia.Rendering;
#endif

internal static class BackdropFilters
{
    internal static SKImageFilter Create(List<BackdropEffect> effects, SKRect bounds)
    {
        SKImageFilter? input = null;
        try
        {
            foreach (var effect in effects)
            {
                var next = effect switch
                {
                    BackdropEffect.Blur blur => Blur(blur.Radius, input),
                    BackdropEffect.Glass glass => Glass(glass.Material, bounds, input),
                    BackdropEffect.Invert f => Linear(1 - 2 * Unit(f.Amount), Unit(f.Amount), input),
                    BackdropEffect.Brightness f => Linear(f.Amount, 0, input),
                    BackdropEffect.Contrast f => Linear(f.Amount, (1 - f.Amount) / 2, input),
                    BackdropEffect.Saturate f => Saturation(f.Amount, input),
                    BackdropEffect.Grayscale f => Saturation(1 - Unit(f.Amount), input),
                    BackdropEffect.Sepia f => Sepia(Unit(f.Amount), input),
                    _ => throw new ArgumentOutOfRangeException(nameof(effect))
                };
                input?.Dispose();
                input = next;
            }
            var result = input!;
            input = null;
            return result;
        }
        finally { input?.Dispose(); }
    }

    private static float Unit(float amount) => Math.Clamp(amount, 0, 1);

    private static SKImageFilter Blur(float radius, SKImageFilter? input)
        => SKImageFilter.CreateBlur(radius, radius, SKShaderTileMode.Clamp, input);

    private static SKImageFilter Matrix(float[] matrix, SKImageFilter? input)
    {
        using var filter = SKColorFilter.CreateColorMatrix(matrix);
        return SKImageFilter.CreateColorFilter(filter, input);
    }

    private static SKImageFilter Linear(float scale, float offset, SKImageFilter? input) => Matrix([
        scale, 0, 0, 0, offset,
        0, scale, 0, 0, offset,
        0, 0, scale, 0, offset,
        0, 0, 0, 1, 0
    ], input);

    private static SKImageFilter Saturation(float amount, SKImageFilter? input)
    {
        float r = .213f * (1 - amount), g = .715f * (1 - amount), b = .072f * (1 - amount);
        return Matrix([
            r + amount, g, b, 0, 0,
            r, g + amount, b, 0, 0,
            r, g, b + amount, 0, 0,
            0, 0, 0, 1, 0
        ], input);
    }

    private static SKImageFilter Sepia(float t, SKImageFilter? input) => Matrix([
        1 - .607f*t, .769f*t, .189f*t, 0, 0,
        .349f*t, 1 - .314f*t, .168f*t, 0, 0,
        .272f*t, .534f*t, 1 - .869f*t, 0, 0,
        0, 0, 0, 1, 0
    ], input);

    private static SKImageFilter Glass(GlassMaterial material, SKRect bounds, SKImageFilter? input)
    {
        using var lens = material.Zoom > 1
            ? SKImageFilter.CreateMagnifier(bounds, material.Zoom, Math.Min(bounds.Width, bounds.Height) * .2f,
                new SKSamplingOptions(SKFilterMode.Linear), input)
            : null;
        using var blur = Blur(material.BlurRadius, lens ?? input);
        using var saturated = Saturation(material.Saturation, blur);
        using var tint = SKColorFilter.CreateBlendMode(material.Tint.ToSKColor(), SKBlendMode.SrcOver);
        return SKImageFilter.CreateColorFilter(tint, saturated);
    }
}
