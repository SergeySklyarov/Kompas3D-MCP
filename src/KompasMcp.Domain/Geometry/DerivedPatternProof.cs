using System.Globalization;

namespace KompasMcp.Domain.Geometry;

/// <summary>Expected copies of a derived component array, from the master's measured placement rule.</summary>
/// <remarks>MEASURED: a copy of a source component repeats the master's relative transform — the
/// transform from the master's base exemplar to each other exemplar — and the source itself stays.
/// The arithmetic is kept away from COM so the expectation can be stated without KOMPAS.
/// History: docs/decisions/part-ops.md#derived-implemented</remarks>
public static class DerivedPatternProof
{
    /// <summary>Origin tolerance, mm — the same figure the component-array checks use.</summary>
    public const double OriginToleranceMm = ComponentPatternProof.OriginToleranceMm;

    /// <summary>Rotation-matrix element tolerance for comparing an instance frame.</summary>
    public const double RotationTolerance = 0.01d;

    /// <summary>Tolerance of the identity test that removes the base exemplar from the copies.</summary>
    private const double IdentityTolerance = 1e-6d;

    private static readonly CultureInfo Inv = CultureInfo.InvariantCulture;

    /// <summary>The 4×4 row-vector matrix of no transform.</summary>
    public static double[] Identity() =>
    [
        1, 0, 0, 0,
        0, 1, 0, 0,
        0, 0, 1, 0,
        0, 0, 0, 1,
    ];

    /// <summary>Product of two row-vector matrices: applying <paramref name="a"/> then <paramref name="b"/>.</summary>
    public static double[] Multiply(double[] a, double[] b)
    {
        var result = new double[16];
        for (var row = 0; row < 4; row++)
        {
            for (var column = 0; column < 4; column++)
            {
                var sum = 0d;
                for (var k = 0; k < 4; k++)
                {
                    sum += a[row * 4 + k] * b[k * 4 + column];
                }

                result[row * 4 + column] = sum;
            }
        }

        return result;
    }

    /// <summary>Inverse of a rigid placement (orthonormal rotation and translation).</summary>
    /// <remarks>Returns null when the rotation is not orthonormal, because that matrix is not a frame.</remarks>
    public static double[]? InverseRigid(double[] matrix)
    {
        if (matrix.Length < 16)
        {
            return null;
        }

        var result = Identity();
        for (var row = 0; row < 3; row++)
        {
            for (var column = 0; column < 3; column++)
            {
                result[row * 4 + column] = matrix[column * 4 + row];
            }
        }

        for (var column = 0; column < 3; column++)
        {
            result[12 + column] = -(matrix[12] * result[column]
                + matrix[13] * result[4 + column]
                + matrix[14] * result[8 + column]);
        }

        return result;
    }

    /// <summary>Origin (translation row) of a placement matrix.</summary>
    public static double[] Origin(double[] matrix) =>
        [matrix[12], matrix[13], matrix[14]];

    /// <summary>Direction of a local axis in model coordinates; axis 0/1/2 is local X/Y/Z.</summary>
    public static double[] Axis(double[] matrix, int axis)
    {
        var row = axis * 4;
        var vector = new[] { matrix[row], matrix[row + 1], matrix[row + 2] };
        return ComponentPatternProof.Unit(vector) ?? [1d, 0d, 0d];
    }

    /// <summary>Expected copy placements: every source gets every non-base exemplar transform.</summary>
    /// <param name="sourcePoses">Placement matrices of the components the derived array copies.</param>
    /// <param name="basePose">Placement of the master's base exemplar (its source component).</param>
    /// <param name="masterPoses">Placements of all master exemplars, including the base one.</param>
    /// <param name="expectedMasterCount">Exemplar count read from the master (Count1×Count2).</param>
    /// <param name="Unavailable">Why the copy set cannot be derived; null when it can.</param>
    public static (IReadOnlyList<double[]> Copies, string? Unavailable) Copies(
        IReadOnlyList<double[]> sourcePoses,
        double[] basePose,
        IReadOnlyList<double[]> masterPoses,
        int expectedMasterCount)
    {
        if (sourcePoses.Count == 0)
        {
            return (Array.Empty<double[]>(), "источников нет: копий не из чего строить");
        }

        if (masterPoses.Count != expectedMasterCount)
        {
            return (Array.Empty<double[]>(),
                $"экземпляров мастера прочитано {masterPoses.Count}, счётчик мастера даёт {expectedMasterCount}");
        }

        var inverse = InverseRigid(basePose);
        if (inverse is null)
        {
            return (Array.Empty<double[]>(), "матрица базового экземпляра мастера не является жёстким переносом");
        }

        var copies = new List<double[]>();
        foreach (var instance in masterPoses)
        {
            var relative = Multiply(inverse, instance);
            if (IsIdentity(relative))
            {
                continue;
            }

            foreach (var source in sourcePoses)
            {
                copies.Add(Multiply(source, relative));
            }
        }

        return (copies, null);
    }

    /// <summary>Whether a placement is (within tolerance) the identity transform.</summary>
    public static bool IsIdentity(double[] matrix)
    {
        var identity = Identity();
        for (var index = 0; index < 16; index++)
        {
            if (Math.Abs(matrix[index] - identity[index]) > IdentityTolerance)
            {
                return false;
            }
        }

        return true;
    }

    /// <summary>Compare whole placements (origin and rotation) as multisets.</summary>
    public static (bool Matched, string Detail) MatchPoses(
        IReadOnlyList<double[]> measured, IReadOnlyList<double[]> expected)
    {
        if (expected.Count == 0)
        {
            return (false, "ожидаемый набор поз пуст: сверять нечего");
        }

        var used = new bool[measured.Count];
        var missing = new List<string>();
        foreach (var want in expected)
        {
            var hit = -1;
            for (var i = 0; i < measured.Count; i++)
            {
                if (used[i] || !PoseNear(measured[i], want))
                {
                    continue;
                }

                hit = i;
                break;
            }

            if (hit >= 0)
            {
                used[hit] = true;
            }
            else
            {
                missing.Add(PoseText(want));
            }
        }

        var extra = new List<string>();
        for (var i = 0; i < measured.Count; i++)
        {
            if (!used[i])
            {
                extra.Add(PoseText(measured[i]));
            }
        }

        var matched = expected.Count - missing.Count;
        var detail = $"совпало {matched} из {expected.Count}; не найдено {missing.Count}, лишних {extra.Count}"
            + (missing.Count > 0 ? "; нет: " + string.Join(", ", missing) : string.Empty)
            + (extra.Count > 0 ? "; лишние: " + string.Join(", ", extra) : string.Empty);
        return (missing.Count == 0 && extra.Count == 0, detail);
    }

    /// <summary>How many expected copy origins coincide with an already standing component origin.</summary>
    public static int CountCoincidences(
        IReadOnlyList<double[]> copyOrigins, IReadOnlyList<double[]> standingOrigins)
    {
        var count = 0;
        foreach (var origin in copyOrigins)
        {
            if (standingOrigins.Any(other => other.Zip(origin,
                    (got, want) => Math.Abs(got - want) <= OriginToleranceMm).All(ok => ok)))
            {
                count++;
            }
        }

        return count;
    }

    /// <summary>Pose equality: origin and every rotation element within tolerance.</summary>
    public static bool PoseNear(double[] a, double[] b)
    {
        if (Math.Abs(a[12] - b[12]) > OriginToleranceMm
            || Math.Abs(a[13] - b[13]) > OriginToleranceMm
            || Math.Abs(a[14] - b[14]) > OriginToleranceMm)
        {
            return false;
        }

        for (var row = 0; row < 3; row++)
        {
            for (var column = 0; column < 3; column++)
            {
                if (Math.Abs(a[row * 4 + column] - b[row * 4 + column]) > RotationTolerance)
                {
                    return false;
                }
            }
        }

        return true;
    }

    /// <summary>A placement as text for a check's observed/expected field, invariant culture.</summary>
    public static string PoseText(double[] matrix) =>
        "(" + matrix[12].ToString("0.###", Inv) + ", "
        + matrix[13].ToString("0.###", Inv) + ", "
        + matrix[14].ToString("0.###", Inv) + ")";

    /// <summary>An origin as text, invariant culture.</summary>
    public static string PointText(double[] point) =>
        "(" + point[0].ToString("0.###", Inv) + ", "
        + point[1].ToString("0.###", Inv) + ", "
        + point[2].ToString("0.###", Inv) + ")";
}
