using System.Collections.Generic;
using System.Linq;

namespace Microsoft.AspNetCore.Razor.Language.Components.Css;

internal sealed partial class CssPropertyTranslator
{
    private string? BackdropFilter(List<CssValue> components)
    {
        var effects = new List<string>();
        if (!(components.Count == 1 && components[0].IsIdent("none")))
        {
            if (components.Count == 0) return Fail("expected a backdrop filter.");
            foreach (var value in components)
            {
                if (!value.IsFunction) return Fail("expected a backdrop filter function.");
                var name = value.FunctionName;
                string? argument;
                if (name == "glass")
                {
                    argument = Glass(value);
                }
                else
                {
                    var args = CssParser.Components(value.Children!);
                    if (args.Count > 1) return Fail($"expected one argument to {name}().");
                    if (name == "blur")
                        argument = args.Count == 0 ? Float(0) : BackdropPixels(args[0]);
                    else if (name is "invert" or "sepia" or "grayscale" or "saturate" or "contrast" or "brightness")
                        argument = args.Count == 0 ? Float(1) : BackdropAmount(args[0]);
                    else
                        return Fail($"unsupported backdrop filter '{name}'.");
                }
                if (argument == null) return null;
                var type = char.ToUpperInvariant(name[0]) + name.Substring(1);
                effects.Add($"new {CommonNs}BackdropEffect.{type}({argument})");
            }
        }
        return $"new global::System.Collections.Generic.List<{CommonNs}BackdropEffect> {{ {string.Join(", ", effects)} }}";
    }

    private string? BackdropPixels(CssValue value)
    {
        if (value.Kind == CssTokenKind.Number && value.Token.Number == 0 ||
            value.Kind == CssTokenKind.Dimension && value.Token.Value.ToLowerInvariant() == "px" && value.Token.Number >= 0)
            return Float(value.Token.Number);
        return Fail("expected a non-negative blur radius in px.");
    }

    private string? BackdropAmount(CssValue value)
    {
        if (value.Token.Number >= 0 && value.Kind is CssTokenKind.Number or CssTokenKind.Percentage)
            return Factor(value);
        return Fail("expected a non-negative number or percentage.");
    }

    private string? Glass(CssValue value)
    {
        var args = CssParser.SplitByComma(value.Children!).Select(CssParser.Components).ToList();
        if (args.Any(part => part.Count != 1)) return Fail("invalid glass material arguments.");
        if (args.Count == 1)
        {
            foreach (var preset in new[] { "Regular", "Dark", "Tinted", "Liquid" })
                if (args[0][0].IsIdent(preset.ToLowerInvariant())) return CommonNs + "GlassMaterial." + preset;
            return Fail("unknown glass material preset.");
        }
        if (args.Count != 3) return Fail("expected glass(preset) or glass(blur, saturation, tint).");
        var radius = BackdropPixels(args[0][0]);
        if (radius == null) return null;
        var saturation = BackdropAmount(args[1][0]);
        if (saturation == null) return null;
        if (args[2][0].ContainsFunction("var")) return Fail("expected a concrete glass tint color.");
        var tint = Color(args[2][0]);
        return tint == null ? null : $"new {CommonNs}GlassMaterial({radius}, {saturation}, {tint})";
    }
}
