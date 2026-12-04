using KompasMcp.Domain.Files;
using Xunit;

namespace KompasMcp.Unit;

/// <summary>INVARIANT: the FILE_LOCKED refusal knows when the holder is the ATTACHED KOMPAS instance, so
/// it names the state and the client's action instead of blaming another application.</summary>
/// <remarks>MEASURED case (customer SSZ2, item 8): after <c>connect(mode=attach, process_id=&lt;owner&gt;)</c>
/// a repeated <c>open_document(access=edit)</c> was refused FILE_LOCKED by the holder — the instance the
/// server had just attached to. History: docs/decisions/files.md#file-locked-guard</remarks>
public sealed class FileLockOwnerMatchTests
{
    [Fact]
    public void PidIsReadFromTheOsNamedHolder()
    {
        Assert.Equal(19088, FileLockOwnerMatch.PidOf("KOMPAS (pid 19088)"));
        Assert.Null(FileLockOwnerMatch.PidOf("KOMPAS"));
        Assert.Null(FileLockOwnerMatch.PidOf(null));
    }

    [Fact]
    public void HolderEqualToTheAttachedInstanceIsNamed()
    {
        Assert.True(FileLockOwnerMatch.IsAttachedApplication("KOMPAS (pid 19088)", 19088));
        Assert.False(FileLockOwnerMatch.IsAttachedApplication("KOMPAS (pid 19088)", 4242));
        Assert.False(FileLockOwnerMatch.IsAttachedApplication("KOMPAS (pid 19088)", null));
        Assert.False(FileLockOwnerMatch.IsAttachedApplication(null, 19088));
    }

    [Fact]
    public void SeveralHoldersNameTheFirstPid()
    {
        Assert.Equal(7, FileLockOwnerMatch.PidOf("KOMPAS (pid 7); notepad (pid 9)"));
    }
}
