using System.Text.Json.Nodes;
using KompasMcp.Contracts;
using Xunit;

namespace KompasMcp.Unit;

/// <summary>The <c>application</c> block of <c>kompas_connect</c>: the names the client sees and what a
/// missing value looks like.</summary>
/// <remarks>INVARIANT: the block travels under <c>application</c> with <c>application_name</c> and
/// <c>application_version</c>; an unread value is null WITH a reason, never an empty string or a guess.
/// TEST: the shape is the contract of two tools at once (connect and health), so it is pinned here rather
/// than only in a live run. History: docs/decisions/kompas-v25.md#report-version</remarks>
public class ApplicationBlockTests
{
    private static ApplicationInfoDto Connect(ApplicationBlockDto? block, string version = "25.0.5.2780") => new()
    {
        ApplicationId = "0123456789abcdef0123456789abcdef",
        ProcessId = 4242,
        Version = version,
        Application = block,
        Ownership = ApplicationOwnership.Launched,
        ConnectedAs = "launch",
        Visible = false,
        OpenDocumentCount = 0,
    };

    [Fact]
    public void ReadVersion_TravelsAsApplicationBlock_AndTheOldFlatFieldStays()
    {
        var node = KompJson.ToNode(Connect(new ApplicationBlockDto
        {
            ApplicationName = "КОМПАС-3D v25",
            ApplicationVersion = "25.0.5.2780",
            InteropDirectory = @"C:\Program Files\ASCON\KOMPAS-3D v25\Libs\PolynomLib\Bin\Client",
            InstallRoot = @"C:\Program Files\ASCON\KOMPAS-3D v25",
            Source = "ksGetSystemVersion + IApplication.ApplicationName",
        }))!;

        var application = node["application"]!;
        Assert.Equal("КОМПАС-3D v25", application["application_name"]!.GetValue<string>());
        Assert.Equal("25.0.5.2780", application["application_version"]!.GetValue<string>());
        Assert.EndsWith("KOMPAS-3D v25", application["install_root"]!.GetValue<string>(), StringComparison.Ordinal);
        Assert.Null(application["unavailable_reason"]);
        // The flat `version` field existed before the block: removing it would be a breaking change.
        Assert.Equal("25.0.5.2780", node["version"]!.GetValue<string>());
    }

    [Fact]
    public void UnreadVersion_IsNullWithReason_NotAnEmptyString()
    {
        var node = KompJson.ToNode(Connect(new ApplicationBlockDto
        {
            UnavailableReason = "ksGetSystemVersion не прочитался: тест",
        }, version: "unknown"))!;

        var application = node["application"]!;
        Assert.Null(application["application_name"]);
        Assert.Null(application["application_version"]);
        Assert.NotEmpty(application["unavailable_reason"]!.GetValue<string>());
        Assert.DoesNotContain("\"application_version\":\"\"", node.ToJsonString(), StringComparison.Ordinal);
        // The flat field keeps its old "unknown" wording, so a client relying on it is not surprised.
        Assert.Equal("unknown", node["version"]!.GetValue<string>());
    }
}
