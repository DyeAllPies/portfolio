using System.Text;

namespace EdgeAgent.Tests;

public sealed class SpoolTests : TempDirTest
{
    private static byte[] B(string s) => Encoding.UTF8.GetBytes(s);

    [Fact]
    public void Order()
    {
        var s = Spool.Open(NewDir());
        var want = new List<string>();
        foreach (var m in new[] { "one", "two", "three", "four" }) want.Add(s.Add(B(m)));
        var got = s.Pending();
        Assert.Equal(want, got);
        Assert.Equal("one", Encoding.UTF8.GetString(s.Read(got[0])));
    }

    [Fact]
    public void SameBytesTwoEntries()
    {
        var s = Spool.Open(NewDir());
        var a = s.Add(B("same"));
        var b = s.Add(B("same"));
        Assert.NotEqual(a, b);
        Assert.Equal(2, s.Counts().Pending);
    }

    [Fact]
    public void EmptyAddIsError()
    {
        var s = Spool.Open(NewDir());
        Assert.ThrowsAny<Exception>(() => s.Add(Array.Empty<byte>()));
        Assert.ThrowsAny<Exception>(() => s.Add(null!));
    }

    [Fact]
    public void ReopenKeepsPending()
    {
        var dir = NewDir();
        var s = Spool.Open(dir);
        var n = s.Add(B("keep me\r"));
        var s2 = Spool.Open(dir);
        Assert.Equal(new[] { n }, s2.Pending());
    }

    [Fact]
    public void OpenSweepsTmp()
    {
        var dir = NewDir();
        Spool.Open(dir);
        var left = Path.Combine(dir, "tmp", "half-written");
        File.WriteAllBytes(left, B("x"));
        Spool.Open(dir);
        Assert.False(File.Exists(left), "leftover survived Open");
    }

    [Fact]
    public void RejectKeepsBytesAndWritesAck()
    {
        var dir = NewDir();
        var s = Spool.Open(dir);
        var body = B("MSH|^~\\&|x\rPID|1\r");
        var n = s.Add(body);
        s.Reject(n, "MSH|ACK\rMSA|AE|1\r");
        Assert.Equal((0, 1), s.Counts());
        Assert.Equal(body, File.ReadAllBytes(Path.Combine(dir, "rejected", n)));
        Assert.Equal("MSH|ACK\rMSA|AE|1\r", File.ReadAllText(Path.Combine(dir, "rejected", n + ".ack")));
    }

    [Fact]
    public void Done()
    {
        var s = Spool.Open(NewDir());
        var n = s.Add(B("x"));
        s.Done(n);
        Assert.Equal(0, s.Counts().Pending);
    }

    [Fact]
    public void PeekLeavesTmpAndCreatesNothing()
    {
        var empty = NewDir();
        Assert.Equal((0, 0), Spool.Peek(empty));
        Assert.Empty(Directory.GetFileSystemEntries(empty));
        Assert.Equal((0, 0), Spool.Peek(Path.Combine(empty, "missing")));

        var dir = NewDir();
        var s = Spool.Open(dir);
        s.Add(B("a"));
        var n = s.Add(B("b"));
        s.Reject(n, "ack");
        var left = Path.Combine(dir, "tmp", "in-flight");
        File.WriteAllBytes(left, B("x"));
        Assert.Equal((1, 1), Spool.Peek(dir));
        Assert.True(File.Exists(left), "Peek removed the tmp file");
    }

    [Fact]
    public void NamesUseOnlyTheFileNamePart()
    {
        var dir = NewDir();
        var s = Spool.Open(dir);
        var n = s.Add(B("x"));
        Assert.Equal(B("x"), s.Read(Path.Combine("..", "..", "elsewhere", n)));
        s.Done("../../" + n);
        Assert.Empty(s.Pending());
    }
}
