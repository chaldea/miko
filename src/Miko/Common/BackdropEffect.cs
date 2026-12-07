namespace Miko.Common;

/// <summary>One operation in a backdrop-filter list, in CSS declaration order.</summary>
public abstract record BackdropEffect
{
    private BackdropEffect() { }
    public sealed record Blur(float Radius) : BackdropEffect;
    public sealed record Invert(float Amount) : BackdropEffect;
    public sealed record Sepia(float Amount) : BackdropEffect;
    public sealed record Saturate(float Amount) : BackdropEffect;
    public sealed record Grayscale(float Amount) : BackdropEffect;
    public sealed record Contrast(float Amount) : BackdropEffect;
    public sealed record Brightness(float Amount) : BackdropEffect;
    public sealed record Glass(GlassMaterial Material) : BackdropEffect;
}

/// <summary>Backdrop blur (logical pixels), saturation factor, translucent tint and lens zoom.</summary>
public sealed record GlassMaterial(float BlurRadius, float Saturation, Color Tint, float Zoom = 1)
{
    public static GlassMaterial Regular { get; } = new(10, 1.25f, new Color(255, 255, 255, 64));
    public static GlassMaterial Dark { get; } = new(14, .85f, new Color(12, 18, 30, 145));
    public static GlassMaterial Tinted { get; } = new(9, 1.4f, new Color(90, 120, 230, 92));
    public static GlassMaterial Liquid { get; } = new(1.5f, 1.15f, new Color(255, 255, 255, 34), 1.18f);
}
