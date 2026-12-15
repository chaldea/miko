namespace Miko.Core;

public abstract partial class Element
{
    private Dictionary<string, string>? _accessibility;

    internal void SetAccessibleValue<T>(ref T current, T value)
    {
        if (EqualityComparer<T>.Default.Equals(current, value)) return;
        current = value;
        Owner?.InvalidateAccessibility();
    }

    internal static bool IsAccessibilityAttribute(string name) =>
        name is "role" or "title" or "alt" or "hidden" or "tabindex" ||
        name.StartsWith("aria-", StringComparison.OrdinalIgnoreCase);

    public string? Role
    {
        get => GetAccessibilityAttribute("role");
        set => SetAccessibilityAttribute("role", value);
    }

    public string? AriaLabel
    {
        get => GetAccessibilityAttribute("aria-label");
        set => SetAccessibilityAttribute("aria-label", value);
    }

    public bool? AriaHidden
    {
        get => bool.TryParse(GetAccessibilityAttribute("aria-hidden"), out var hidden) ? hidden : null;
        set => SetAccessibilityAttribute("aria-hidden", value?.ToString().ToLowerInvariant());
    }

    public string? GetAccessibilityAttribute(string name) => _accessibility?.GetValueOrDefault(name);

    /// <summary>Stores ARIA tokens verbatim, including false and mixed. Null removes the attribute.</summary>
    public void SetAccessibilityAttribute(string name, string? value)
    {
        name = name.ToLowerInvariant();
        if (!IsAccessibilityAttribute(name)) throw new ArgumentException("Unknown accessibility attribute", nameof(name));
        if (GetAccessibilityAttribute(name) == value) return;
        if (value == null) _accessibility?.Remove(name);
        else (_accessibility ??= new(StringComparer.OrdinalIgnoreCase))[name] = value;
        // CSS attribute selectors may depend on the change.
        BumpMutationVersion();
    }
}
