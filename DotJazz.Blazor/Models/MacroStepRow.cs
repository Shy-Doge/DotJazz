namespace DotJazz.Blazor.Models;

/// <summary>One row of the macro-step editor, as the shared MacroSteps
/// component renders it. Both macro editors (mouse slots and keyboard
/// flash slots) normalise their wire steps to this.</summary>
public sealed record MacroStepRow(bool Press, string Label, int Delay);
