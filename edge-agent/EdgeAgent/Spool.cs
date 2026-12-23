using System.Runtime.InteropServices;
using System.Security.Cryptography;

namespace EdgeAgent;

/// <summary>
/// The agent's on-disk buffer: a message stays in pending/ until the gateway
/// acknowledges it. Messages live in dir/pending, dir/rejected and dir/tmp.
/// </summary>
public sealed class Spool
{
    private static readonly object CounterLock = new();
    private static long counterLast;

    private readonly string dir;

    private Spool(string dir) => this.dir = dir;

    /// <summary>A strictly increasing unix-nanosecond counter.</summary>
    private static long NextCounter()
    {
        lock (CounterLock)
        {
            long n = (DateTime.UtcNow.Ticks - DateTime.UnixEpoch.Ticks) * 100;
            if (n <= counterLast) n = counterLast + 1;
            counterLast = n;
            return n;
        }
    }

    /// <summary>
    /// Creates the spool directories and removes leftovers in tmp/ (a write the
    /// previous run did not finish).
    /// </summary>
    public static Spool Open(string dir)
    {
        foreach (var sub in new[] { "pending", "rejected", "tmp" })
            Directory.CreateDirectory(Path.Combine(dir, sub));
        var tmp = Path.Combine(dir, "tmp");
        foreach (var e in new DirectoryInfo(tmp).EnumerateFileSystemInfos())
        {
            if (e is DirectoryInfo d) d.Delete(true);
            else e.Delete();
        }
        return new Spool(dir);
    }

    private string PathOf(string sub, string name) => Path.Combine(dir, sub, name);

    /// <summary>
    /// Stores data durably (write to tmp/, fsync, move into pending/, fsync the
    /// directory) and returns the entry's name.
    /// </summary>
    public string Add(byte[] data)
    {
        if (data is null || data.Length == 0) throw new ArgumentException("spool: empty message", nameof(data));
        var hex = Convert.ToHexString(SHA256.HashData(data)).ToLowerInvariant();
        var name = $"{NextCounter():D20}-{hex[..12]}.hl7";
        var tmp = PathOf("tmp", name);
        try
        {
            using (var f = new FileStream(tmp, FileMode.CreateNew, FileAccess.Write, FileShare.None))
            {
                f.Write(data, 0, data.Length);
                f.Flush(true);
            }
            File.Move(tmp, PathOf("pending", name));
        }
        catch
        {
            try { File.Delete(tmp); } catch (IOException) { } catch (UnauthorizedAccessException) { }
            throw;
        }
        SyncDir(PathOf("pending", ""));
        return name;
    }

    [DllImport("libc", SetLastError = true)]
    private static extern int open([MarshalAs(UnmanagedType.LPUTF8Str)] string path, int flags);

    [DllImport("libc", SetLastError = true)]
    private static extern int fsync(int fd);

    [DllImport("libc", SetLastError = true)]
    private static extern int close(int fd);

    /// <summary>Fsyncs a directory; every error is ignored (Windows cannot do it).</summary>
    private static void SyncDir(string path)
    {
        if (OperatingSystem.IsWindows()) return;
        try
        {
            int fd = open(path, 0 /* O_RDONLY */);
            if (fd < 0) return;
            fsync(fd);
            close(fd);
        }
        catch (Exception e) when (e is DllNotFoundException or EntryPointNotFoundException or MarshalDirectiveException)
        {
        }
    }

    private static List<string> ListHl7(string dir)
    {
        var names = new List<string>();
        foreach (var f in new DirectoryInfo(dir).EnumerateFileSystemInfos())
        {
            if (f is not DirectoryInfo && f.Name.EndsWith(".hl7", StringComparison.Ordinal)) names.Add(f.Name);
        }
        names.Sort(StringComparer.Ordinal);
        return names;
    }

    /// <summary>Lists the pending entries, oldest first.</summary>
    public IReadOnlyList<string> Pending() => ListHl7(PathOf("pending", ""));

    /// <summary>Returns a pending entry's bytes.</summary>
    public byte[] Read(string name) => File.ReadAllBytes(PathOf("pending", Path.GetFileName(name)));

    /// <summary>Deletes a pending entry (the gateway accepted it).</summary>
    public void Done(string name)
    {
        var p = PathOf("pending", Path.GetFileName(name));
        if (!File.Exists(p)) throw new FileNotFoundException("spool: no such pending entry", p);
        File.Delete(p);
    }

    /// <summary>
    /// Moves a pending entry to rejected/ and writes the gateway's ack beside it
    /// as &lt;name&gt;.ack. The bytes are kept.
    /// </summary>
    public void Reject(string name, string ack)
    {
        name = Path.GetFileName(name);
        File.Move(PathOf("pending", name), PathOf("rejected", name));
        File.WriteAllText(PathOf("rejected", name + ".ack"), ack);
    }

    /// <summary>The number of pending and rejected entries.</summary>
    public (int Pending, int Rejected) Counts() => Peek(dir);

    /// <summary>
    /// Counts the entries in dir/pending and dir/rejected and nothing else: it
    /// creates, sweeps and writes nothing, so it is safe against a live agent's
    /// spool (Open would delete the agent's in-flight tmp/ file). A missing
    /// directory counts 0.
    /// </summary>
    public static (int Pending, int Rejected) Peek(string dir)
    {
        static int Count(string d)
        {
            try { return ListHl7(d).Count; }
            catch (DirectoryNotFoundException) { return 0; }
        }
        var pending = Count(Path.Combine(dir, "pending"));
        var rejected = Count(Path.Combine(dir, "rejected"));
        return (pending, rejected);
    }
}
