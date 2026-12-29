using DotJazz.Core.Utils;

namespace DotJazz.Blazor.Shared;

/// <summary>Display helpers shared between the page and its components.</summary>
public static class Format
{
    /// <summary>Core colour as "#rrggbb" for CSS.</summary>
    public static string Hex(Color c) => $"#{c.R:x2}{c.G:x2}{c.B:x2}";
}
