using System.Text;

namespace EdgeAgent.Tests;

public sealed class DropFolderTests : TempDirTest
{
    private static readonly DateTime T0 = new(2026, 1, 2, 3, 4, 5, DateTimeKind.Utc);

    private readonly string dir;
    private readonly Spool sp;
    private readonly Watcher w;
    private readonly RecordingLogger log = new();
    private DateTime now = T0.AddHours(1);

    public DropFolderTests()
    {
        dir = NewDir();
        sp = Spool.Open(NewDir());
        w = new Watcher { Dir = dir, Spool = sp, Settle = TimeSpan.FromSeconds(1), Now = () => new DateTimeOffset(now), Log = log };
    }

    private static byte[] B(string s) => Encoding.UTF8.GetBytes(s);

    private void Write(string name, byte[] data)
    {
        var p = Path.Combine(dir, name);
        File.WriteAllBytes(p, data);
        File.SetLastWriteTimeUtc(p, T0);
    }

    private int Scan() => w.Scan();

    private int Pending() => sp.Counts().Pending;

    [Fact]
    public void TakenAfterSettleBytesIntact()
    {
        var body = B("MSH|^~\\&|A\rPID|1\rOBX|1\r");
        Write("a.hl7", body);
        Assert.Equal(0, Scan()); // a file is only taken when a second scan sees it unchanged
        Assert.Equal(1, Scan());
        var names = sp.Pending();
        Assert.Single(names);
        Assert.Equal(body, sp.Read(names[0]));
        Assert.True(File.Exists(Path.Combine(dir, "processed", "a.hl7")), "not in processed/");
        Assert.False(File.Exists(Path.Combine(dir, "a.hl7")), "file still in the drop folder");
        Assert.Equal(0, Scan());
        Assert.Equal(1, Pending());
    }

    [Fact]
    public void NotTakenWhileSizeChanges()
    {
        Write("g.hl7", B("MSH|1\r"));
        Scan();
        Write("g.hl7", B("MSH|1\rPID|1\r")); // still being copied: bigger, same mtime
        Assert.Equal(0, Scan());
        Assert.Equal(0, Pending());
        Assert.Equal(1, Scan());
    }

    [Fact]
    public void NotTakenWhenMtimeChanges()
    {
        Write("m.hl7", B("MSH|1\r"));
        Scan();
        File.SetLastWriteTimeUtc(Path.Combine(dir, "m.hl7"), T0.AddMinutes(1));
        Assert.Equal(0, Scan());
    }

    [Fact]
    public void NotTakenBeforeSettle()
    {
        now = T0.AddMilliseconds(500); // mtime is 0.5s old, Settle is 1s
        Write("s.hl7", B("MSH|1\r"));
        Scan();
        Assert.Equal(0, Scan());
        Assert.Equal(0, Pending());
        now = T0.AddSeconds(2);
        Assert.Equal(1, Scan());
    }

    [Fact]
    public void Ignored()
    {
        Write("note.txt", B("hello"));
        Write("empty.hl7", Array.Empty<byte>());
        Directory.CreateDirectory(Path.Combine(dir, "dir.hl7"));
        Scan();
        Scan();
        Assert.Equal(0, Pending());
        Assert.True(File.Exists(Path.Combine(dir, "note.txt")), "the .txt file was touched");
        Assert.Empty(log.Lines); // an ignored file is not even tried
    }

    [Fact]
    public void UpperCaseExtension()
    {
        Write("U.HL7", B("MSH|1\r"));
        Scan();
        Assert.Equal(1, Scan());
    }

    [Fact]
    public void NameCollisionGetsSuffix()
    {
        Write("c.hl7", B("MSH|1\r"));
        Scan();
        Scan();
        Write("c.hl7", B("MSH|2\r"));
        Scan();
        Scan();
        Assert.Equal(2, Pending());
        var names = Directory.GetFiles(Path.Combine(dir, "processed")).Select(Path.GetFileName).ToList();
        Assert.Equal(2, names.Count);
        Assert.Equal(1, names.Count(n => n == "c.hl7"));
        Assert.Equal(1, names.Count(n => n!.StartsWith("c-", StringComparison.Ordinal) && n.EndsWith(".hl7", StringComparison.Ordinal)));
    }

    [Fact]
    public async Task RunAsyncScansUntilCancelled()
    {
        Write("r.hl7", B("MSH|1\r"));
        using var cts = new CancellationTokenSource();
        var run = w.RunAsync(cts.Token, TimeSpan.FromMilliseconds(20));
        var deadline = DateTime.UtcNow.AddSeconds(10);
        while (Pending() == 0 && DateTime.UtcNow < deadline) await Task.Delay(20);
        cts.Cancel();
        await run.WaitAsync(TimeSpan.FromSeconds(5));
        Assert.Equal(1, Pending());
    }
}
