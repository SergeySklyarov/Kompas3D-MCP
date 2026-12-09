using KompasMcp.Contracts;
using KompasMcp.Domain.Com;
using Xunit;

namespace KompasMcp.Unit;

/// <summary>Which refusals name a PROPERTY OF THE DOCUMENT, and therefore cannot stand while its COM object
/// does not answer.</summary>
/// <remarks>MEASURED: with the visible instance dead, <c>kompas_create_drawing_views</c> answered
/// <c>WRONG_DOCUMENT_KIND</c> («это не чертёж») while its neighbours already answered
/// <c>APPLICATION_DISCONNECTED</c>: a documented interface cast on a corpse fails without throwing, so the
/// null collection said "wrong kind" about an object that said nothing at all.
/// History: docs/decisions/adapter-core.md#document-state-refusal</remarks>
public class DocumentStateRefusalTests
{
    [Theory]
    [InlineData(ErrorCodes.WrongDocumentKind, true)]
    [InlineData(ErrorCodes.DocumentNotFound, true)]
    [InlineData(ErrorCodes.ApplicationDisconnected, false)]
    [InlineData(ErrorCodes.OutcomeUnknown, false)]
    [InlineData(ErrorCodes.StaleReference, false)]
    [InlineData(ErrorCodes.GeometryFailed, false)]
    [InlineData(ErrorCodes.VerificationFailed, false)]
    [InlineData(ErrorCodes.DocumentDirty, false)]
    public void OnlyTheDocumentStateCodesAreReplacedByAConfirmedLoss(string code, bool documentState)
    {
        Assert.Equal(documentState, ComHResult.IsDocumentStateRefusal(code));
    }
}
