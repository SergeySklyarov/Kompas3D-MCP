using KompasMcp.Api5Adapter;
using Xunit;

namespace KompasMcp.Unit;

/// <summary>What an unconfirmed close says about the state it already released.</summary>
/// <remarks>INVARIANT: released references and a removed event subscription are named in the refusal
/// and in its details; staying silent would hide that they are gone.
/// TEST: DocumentCloseOutcomeTests.</remarks>
public class DocumentCloseOutcomeTests
{
    [Fact]
    public void UnconfirmedClose_NamesReleasedReferencesAndSubscription()
    {
        var message = Api5Session.CloseOutcomeUnknownMessage("связь потеряна", 3, hadEventsSubscription: true);

        Assert.Contains("НЕ подтверждено", message, StringComparison.Ordinal);
        Assert.Contains("ссылки документа (3)", message, StringComparison.Ordinal);
        Assert.Contains("подписка на события снята", message, StringComparison.Ordinal);
        Assert.Contains("не восстановлены", message, StringComparison.Ordinal);

        var details = Api5Session.CloseOutcomeUnknownDetails(
            "doc", "связь потеряна", 7, 3, hadEventsSubscription: true);
        Assert.Equal("doc", details["document_id"]);
        Assert.Equal("связь потеряна", details["reason"]);
        Assert.Equal(7L, details["revision_after"]);
        Assert.Equal(3, details["references_released"]);
        Assert.True((bool)details["event_subscription_released"]!);
        Assert.False((bool)details["event_subscription_restored"]!);
    }

    [Fact]
    public void UnconfirmedClose_WithoutSubscription_SaysItWasAbsent()
    {
        var message = Api5Session.CloseOutcomeUnknownMessage("связь потеряна", 0, hadEventsSubscription: false);

        Assert.Contains("ссылки документа (0)", message, StringComparison.Ordinal);
        Assert.Contains("подписка на события отсутствовала", message, StringComparison.Ordinal);

        var details = Api5Session.CloseOutcomeUnknownDetails(
            "doc", "связь потеряна", 1, 0, hadEventsSubscription: false);
        Assert.False((bool)details["event_subscription_released"]!);
    }
}
