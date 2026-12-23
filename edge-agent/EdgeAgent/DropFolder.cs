using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;

namespace EdgeAgent;

/// <summary>
/// Watches a directory for HL7 files and moves each one into the spool once it
/// has stopped changing. A file is taken only when two consecutive scans saw
/// the same size and mtime and the mtime is at least <see cref="Settle"/> old,
/// so a file that is still being copied is never read.
/// </summary>
public sealed class Watcher
{
    private readonly record struct Stamp(long Size, DateTimeOffset Mtime);

    public required string Dir { get; init; }
    public required Spool Spool { get; init; }
    public TimeSpan Settle { get; init; }
    public Func<DateTimeOffset>? Now { get; init; }
    public ILogger? Log { get; init; }

    private Dictionary<string, Stamp> seen = new();

    // Files that were spooled but could not be moved to processed/: they are not
    // added twice in this process. After a restart they are added again, which
    // is safe because the gateway is idempotent.
    private readonly Dictionary<string, Stamp> stuck = new();

    private ILogger Logger => Log ?? NullLogger.Instance;

    private DateTimeOffset Clock() => Now is null ? DateTimeOffset.UtcNow : Now();

    /// <summary>Takes the settled files and returns how many it spooled.</summary>
    public int Scan()
    {
        var entries = new DirectoryInfo(Dir).GetFileSystemInfos().OrderBy(e => e.Name, StringComparer.Ordinal);
        var current = new Dictionary<string, Stamp>();
        var taken = 0;
        foreach (var e in entries)
        {
            var name = e.Name;
            if (!string.Equals(Path.GetExtension(name), ".hl7", StringComparison.OrdinalIgnoreCase)) continue;
            if (e is not FileInfo info) continue;
            long size;
            DateTimeOffset mtime;
            try
            {
                if ((info.Attributes & FileAttributes.ReparsePoint) != 0) continue;
                size = info.Length;
                mtime = new DateTimeOffset(info.LastWriteTimeUtc, TimeSpan.Zero);
            }
            catch (IOException) { continue; }
            if (size == 0) continue;
            var cur = new Stamp(size, mtime);
            current[name] = cur;
            if (stuck.TryGetValue(name, out var s) && s == cur) continue;
            if (!seen.TryGetValue(name, out var prev) || prev != cur) continue;
            if (Clock() - cur.Mtime < Settle) continue;
            try
            {
                Take(name, cur);
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or ArgumentException)
            {
                Logger.LogError(ex, "could not spool file {File}", name);
                continue;
            }
            taken++;
        }
        seen = current;
        foreach (var n in stuck.Keys.ToList())
        {
            if (!current.ContainsKey(n)) stuck.Remove(n);
        }
        return taken;
    }

    private void Take(string name, Stamp cur)
    {
        var src = Path.Combine(Dir, name);
        var data = File.ReadAllBytes(src);
        if (data.LongLength != cur.Size) throw new IOException("file changed while reading");
        var entry = Spool.Add(data);
        Logger.LogInformation("spooled {File} as {Entry} ({Bytes} bytes)", name, entry, data.Length);

        var procDir = Path.Combine(Dir, "processed");
        var dst = Path.Combine(procDir, name);
        try
        {
            Directory.CreateDirectory(procDir);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            Logger.LogError(ex, "spooled but could not create processed for {File}", name);
            stuck[name] = cur;
            return;
        }
        try
        {
            if (File.Exists(dst) || Directory.Exists(dst))
            {
                var ext = Path.GetExtension(name);
                var stem = name[..^ext.Length];
                var nanos = (Clock().UtcTicks - DateTime.UnixEpoch.Ticks) * 100;
                dst = Path.Combine(procDir, $"{stem}-{nanos}{ext}");
            }
            File.Move(src, dst);
            seen.Remove(name);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            Logger.LogError(ex, "spooled but could not move {File} to processed", name);
            stuck[name] = cur;
        }
    }

    /// <summary>Scans immediately, then every interval until cancelled.</summary>
    public async Task RunAsync(CancellationToken ct, TimeSpan every)
    {
        using var timer = new PeriodicTimer(every);
        while (true)
        {
            try
            {
                Scan();
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                Logger.LogError(ex, "scan failed for {Dir}", Dir);
            }
            try
            {
                if (!await timer.WaitForNextTickAsync(ct).ConfigureAwait(false)) return;
            }
            catch (OperationCanceledException)
            {
                return;
            }
        }
    }
}
