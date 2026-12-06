namespace KompasMcp.Domain.Geometry;

/// <summary>What a GLUE-style feature (loft, rib, sweep) did to the SET of bodies, not just to a count.</summary>
/// <remarks>WHY the count alone is not the verdict. A boss feature can fuse the material onto an existing body
/// and leave the count LOWER than before (five bodies became four while the volume rose by 60 960 mm³); the old
/// criterion "count did not fall, or a body appeared" then reported a failure next to a status of "succeeded",
/// and the caller could not tell a broken result from a fusion. The fusion is a permitted result of the kernel,
/// so it is named as one. History: docs/decisions/adapter-features.md#body-set-outcome</remarks>
public enum BodySetChange
{
    /// <summary>The count is unchanged and the material grew: the feature glued onto an existing body.</summary>
    Glued,

    /// <summary>The count fell and the material grew: the kernel fused the new material into existing bodies.</summary>
    Merged,

    /// <summary>The count rose and the material grew: the feature left a body of its own.</summary>
    Split,

    /// <summary>The material did NOT grow: whatever the count did, the feature did not reach the body.</summary>
    Stalled,

    /// <summary>A volume was not read, so no classification is claimed.</summary>
    Unread,
}

/// <summary>The classification itself, kept pure so the same rule answers every glue-style feature.</summary>
/// <remarks>INVARIANT: "the body set is acceptable" is decided by the MATERIAL, not by the count: a lost body
/// with added material is a fusion, and an unchanged count with no material is a failure.
/// History: docs/decisions/adapter-features.md#body-set-outcome</remarks>
public static class BodySetRule
{
    /// <summary>Classify the body set after a glue operation. Volumes are the DOCUMENT totals, in mm³.</summary>
    public static BodySetChange Classify(int before, int after, double? volumeBefore, double? volumeAfter)
    {
        if (volumeBefore is not double low || volumeAfter is not double high)
        {
            // An unread volume is not "no growth": the classification is withheld and the caller says so.
            return BodySetChange.Unread;
        }

        var delta = high - low;
        var grew = delta > 0 && BodyChangePolicy.VolumeMoved(delta, low);
        if (!grew)
        {
            return BodySetChange.Stalled;
        }

        return after.CompareTo(before) switch
        {
            0 => BodySetChange.Glued,
            < 0 => BodySetChange.Merged,
            _ => BodySetChange.Split,
        };
    }

    /// <summary>Whether the classification is a permitted result of a glue operation.</summary>
    public static bool Confirmed(BodySetChange change) => change is
        BodySetChange.Glued or BodySetChange.Merged or BodySetChange.Split;

    /// <summary>The expectation of <c>body_set_outcome</c>, shared by loft, rib and sweep.</summary>
    /// <remarks>INVARIANT: the expectation names BOTH accepted classes - gluing and a NEW body (also on an
    /// empty part) - because the observation names whichever happened (F8.1). One text, not three copies.
    /// History: docs/decisions/adapter-features.md#body-set-outcome</remarks>
    public const string Expected = "материал добавлен: тела сохранены или слились (приклеивание) "
        + "либо появилось новое тело (в том числе на пустой детали)";

    /// <summary>The classification as the caller reads it: what happened, in one clause.</summary>
    public static string Describe(BodySetChange change) => change switch
    {
        BodySetChange.Glued => "тела сохранены, материал добавлен",
        BodySetChange.Merged => "тела слились при приклейке, объём вырос",
        BodySetChange.Split => "появилось новое тело, объём вырос",
        BodySetChange.Stalled => "объём не вырос: признак до тела не дошёл",
        _ => "объём не прочитан: исход числа тел не классифицирован",
    };
}
