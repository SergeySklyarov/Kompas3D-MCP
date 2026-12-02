namespace KompasMcp.Domain.Bom;

/// <summary>The sections a specification style lists, in the words a refusal quotes them with.</summary>
/// <remarks>INVARIANT: a refusal that names the available sections says so when the list could not be read,
/// instead of printing an empty list: "no sections in the style" and "the style was not read" have different
/// remedies, and a client cannot tell them apart from an empty string.
/// DOC: <c>ispecificationstyle_sections.html</c>, <c>ispecificationsectionstyle_number.html</c>,
/// <c>ispecificationsectionstyle_name.html</c>.
/// History: docs/decisions/bom.md#spec-add-row</remarks>
public static class SpecificationStyleSections
{
    /// <summary>The phrase a refusal uses when the style answered no sections at all.</summary>
    public const string Unread = "перечень разделов стиля не прочитан";

    /// <summary>The sections as "20 «Детали», 25 «Стандартные изделия»", ordered by number.</summary>
    public static string Describe(IReadOnlyDictionary<int, string> sections) =>
        sections.Count == 0
            ? Unread
            : string.Join(", ", sections.OrderBy(pair => pair.Key)
                .Select(pair => pair.Key.ToString(System.Globalization.CultureInfo.InvariantCulture)
                    + " «" + pair.Value + "»"));
}
