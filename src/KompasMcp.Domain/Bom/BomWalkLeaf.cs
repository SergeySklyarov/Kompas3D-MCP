namespace KompasMcp.Domain.Bom;

/// <summary>Whether a component FILE whose component collection was not returned can be expected to
/// hold components at all.</summary>
/// <remarks>DOC: <c>ksdocument3d_isdetail.html</c> — «TRUE - деталь, FALSE - сборка». INVARIANT: a
/// detail is a LEAF of the BOM tree, so a missing collection there is its normal state, not an
/// unlisted level; only a document that is NOT read as a detail keeps the note. A kind that could not
/// be read keeps the note too: silence would report the tree as complete.
/// TEST: BomWalkLeafTests. History: docs/decisions/bom.md#bom-tool</remarks>
public static class BomWalkLeaf
{
    /// <summary>True when the walk may expect components from the file and must name their absence.</summary>
    public static bool ExpectsComponents(bool? isDetail) => isDetail != true;

    /// <summary>True when the file closes the branch: no deeper level exists.</summary>
    public static bool IsLeaf(bool? isDetail) => isDetail == true;
}
