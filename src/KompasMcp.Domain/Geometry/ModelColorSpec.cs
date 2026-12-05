namespace KompasMcp.Domain.Geometry;

/// <summary>The object a colour call addresses.</summary>
/// <remarks>DOC: <c>ikompasdocument3d_toppart.html</c> names the document itself «Верхний компонент (сам
/// документ)»; <c>icolorparam7_usecolor.html</c> lists the object kinds with their allowed
/// <c>UseColor</c> values. History: docs/decisions/adapter-core.md#model-color</remarks>
public enum ColorTarget
{
    /// <summary>The document's own top component — «деталь целиком».</summary>
    Part,

    /// <summary>An assembly instance, top-level or nested — «вставка в сборку».</summary>
    Component,

    /// <summary>A solid body of the document.</summary>
    Body,
}

/// <summary>The documented <c>UseColor</c> enumeration.</summary>
/// <remarks>DOC: <c>usecolor.html</c> — «useColorUnknown -1 тип не определен, useColorOur 0 собственный
/// цвет, useColorOwner 1 цвет хозяина, useColorSource 2 цвет источника, useColorLayer 3 Цвет слоя».
/// The numbers are the wire values the property takes, so they are kept here as the enum's own values.
/// History: docs/decisions/adapter-core.md#model-color</remarks>
public enum ColorUse
{
    Own = 0,
    Owner = 1,
    Source = 2,
    Layer = 3,
}

/// <summary>What the documented tables allow per object kind, and how a written value is compared with
/// the re-read one.</summary>
/// <remarks>INVARIANT: a combination the help does not list for the object kind is refused BEFORE the
/// write, not written and reported. DOC: <c>icolorparam7_usecolor.html</c> — «Верхний компонент:
/// useColorOur»; «Вставка в сборку: useColorOur, useColorOwner, useColorSource»; «Тело: useColorOur,
/// useColorSource»; <c>icolorparam7.html</c> note 2 — optics are available for «верхний компонент,
/// вставка, тело, операции, поверхности, грань», other objects get «только цвет и свойство UseColor».
/// History: docs/decisions/adapter-core.md#model-color</remarks>
public static class ModelColorSpec
{
    /// <summary>Lower bound of every optical property, per «(от 0 до 1)» on each member page.</summary>
    public const double MinValue = 0d;

    /// <summary>Upper bound of every optical property, per «(от 0 до 1)» on each member page.</summary>
    public const double MaxValue = 1d;

    /// <summary>How far a re-read value may sit from the written one and still count as the same
    /// value.</summary>
    /// <remarks>MEASURED: the kernel stores the optics in steps of 0.01 — 0.375 reads back as 0.37 — so a
    /// tolerance below half a step would report a value the kernel really kept as a failed write, and a
    /// coarser one would hide a value it changed. LIMIT: the reason for the step (the properties panel's
    /// grid) is not documented; the step itself is measured.
    /// History: docs/decisions/adapter-core.md#model-color</remarks>
    public const double ObservationTolerance = 0.005;

    /// <summary>Difference above which the answer names the stored value as a step of the kernel's grid
    /// rather than the requested one.</summary>
    public const double ExactnessEpsilon = 1e-9;

    /// <summary>The <c>UseColor</c> values the help lists for the object kind, in table order.</summary>
    public static IReadOnlyList<ColorUse> AllowedUses(ColorTarget target) => target switch
    {
        ColorTarget.Part => new[] { ColorUse.Own },
        ColorTarget.Component => new[] { ColorUse.Own, ColorUse.Owner, ColorUse.Source },
        ColorTarget.Body => new[] { ColorUse.Own, ColorUse.Source },
        _ => Array.Empty<ColorUse>(),
    };

    /// <summary>Whether the help lists this value for the object kind.</summary>
    public static bool AllowsUse(ColorTarget target, ColorUse use) => AllowedUses(target).Contains(use);

    /// <summary>Whether the optics of the object kind are documented. All three addressed kinds are on
    /// the documented optics list, so the check exists to keep a future kind from slipping in
    /// unmeasured.</summary>
    public static bool AllowsOptics(ColorTarget target) => target is
        ColorTarget.Part or ColorTarget.Component or ColorTarget.Body;

    /// <summary>Whether a number is inside the documented range of every optical property.</summary>
    public static bool InRange(double value) =>
        double.IsFinite(value) && value >= MinValue && value <= MaxValue;

    /// <summary>Whether the re-read value is the written one within
    /// <see cref="ObservationTolerance"/>. An unread value matches nothing.</summary>
    /// <remarks>The extra <c>1e-12</c> is a decimal comparison guard, not a wider tolerance: half a step
    /// (0.375 against 0.37) is exactly half the step in decimal but NOT representable in binary, so the
    /// bound must accept the value it names.</remarks>
    public static bool Matches(double requested, double? observed) =>
        observed is double value
        && Math.Abs(value - requested) - ObservationTolerance <= 1e-12;

    /// <summary>The wire name of a <c>UseColor</c> value; <c>unknown</c> for a number the enumeration
    /// does not define («В случае ошибки возвращается useColorUnknown»).</summary>
    public static string UseName(int value) => value switch
    {
        0 => "own",
        1 => "owner",
        2 => "source",
        3 => "layer",
        _ => "unknown",
    };
}
