using KompasMcp.Domain.Applications;
using Xunit;

namespace KompasMcp.Unit;

/// <summary>Which process name the COM registration asks us to look for.</summary>
/// <remarks>INVARIANT: the name is the LocalServer32 file name, never a literal, so the Study edition
/// (<c>kStudy.exe</c>) is found the same way as <c>KOMPAS.exe</c>; a missing registration names the
/// fallback and its reason.
/// History: docs/decisions/adapter-core.md#study-edition-process-name</remarks>
public class KompasServerRegistrationTests
{
    private const string Clsid = "{8C3719B5-0DF2-4C12-9CA8-3AF4827A3BBB}";

    [Theory]
    [InlineData("\"C:\\Program Files\\ASCON\\KOMPAS-3D v24\\Bin\\KOMPAS.exe\"", "KOMPAS")]
    [InlineData("\"C:\\Program Files\\ASCON\\KOMPAS-3D_v24_Study\\Bin\\kStudy.exe\"", "kStudy")]
    [InlineData("\"C:\\Program Files\\ASCON\\KOMPAS-3D v24 Study\\Bin\\kStudy.Exe\"", "kStudy")]
    [InlineData("\"C:\\Program Files\\ASCON\\KOMPAS-3D_v24_Study\\Bin\\kStudy.exe\" /Embedding", "kStudy")]
    [InlineData(@"C:\KOMPAS\Bin\kStudy.exe", "kStudy")]
    public void ProcessName_ComesFromLocalServerFileName(string raw, string expected)
    {
        var identity = KompasServerRegistration.FromLocalServer(raw, Clsid,
            KompasServerRegistration.DefaultProgId);

        Assert.Equal(expected, identity.ProcessName);
        Assert.Contains("LocalServer32", identity.Source, StringComparison.Ordinal);
        Assert.Contains(Clsid, identity.Source, StringComparison.Ordinal);
        Assert.Contains(KompasServerRegistration.DefaultProgId, identity.Source, StringComparison.Ordinal);
    }

    [Fact]
    public void MissingLocalServer_FallsBackToKompasAndNamesTheFallback()
    {
        var identity = KompasServerRegistration.FromLocalServer(null, null,
            KompasServerRegistration.DefaultProgId);

        Assert.Equal(KompasServerRegistration.FallbackProcessName, identity.ProcessName);
        Assert.Contains("LocalServer32", identity.Source, StringComparison.Ordinal);
        Assert.Contains(KompasServerRegistration.DefaultProgId, identity.Source, StringComparison.Ordinal);
        Assert.Null(identity.LocalServerPath);
    }

    [Fact]
    public void EmptyLocalServer_FallsBackAndKeepsTheClsidReason()
    {
        var identity = KompasServerRegistration.FromLocalServer("  ", Clsid,
            KompasServerRegistration.DefaultProgId);

        Assert.Equal(KompasServerRegistration.FallbackProcessName, identity.ProcessName);
        Assert.Contains("LocalServer32", identity.Source, StringComparison.Ordinal);
        Assert.Contains(Clsid, identity.Source, StringComparison.Ordinal);
        Assert.Null(identity.LocalServerPath);
    }
}
