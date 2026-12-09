namespace KompasMcp.Domain.Bom;

/// <summary>The link modes of <c>kompas_link_specification</c>, named as the client sees them.</summary>
/// <remarks>DOC: <c>ispecificationtuning_linktype.html</c> — <c>slNone</c>: «информация из подключенного
/// сборочного чертежа не будет передаваться в спецификацию, однако чертеж будет по-прежнему подключен»;
/// <c>slOnlyObjects</c>: changes are transmitted on save; <c>slWithPositionCalculate</c>: the specification
/// also recalculates position numbers and passes them back to the drawing.
/// History: docs/decisions/bom.md#spec-link</remarks>
public static class SpecificationLinkModes
{
    /// <summary>Connected, transmission switched off.</summary>
    public const string None = "none";

    /// <summary>Changes are transmitted when the model is saved — the documented default use.</summary>
    public const string OnlyObjects = "only_objects";

    /// <summary>Changes are transmitted and position numbers are recalculated in the specification.</summary>
    public const string WithPositionCalculate = "with_position_calculate";

    /// <summary>What an omitted <c>link_type</c> means: the link is on, not merely present.</summary>
    public const string Default = OnlyObjects;

    public static IReadOnlyList<string> All { get; } =
        new[] { None, OnlyObjects, WithPositionCalculate };

    public static bool IsDeclared(string? name) =>
        name is not null && All.Contains(name, StringComparer.Ordinal);

    /// <summary>The mode the call asks for; an omitted or blank field is <see cref="Default"/>.</summary>
    public static string Resolve(string? name) =>
        string.IsNullOrWhiteSpace(name) ? Default : name.Trim();
}
