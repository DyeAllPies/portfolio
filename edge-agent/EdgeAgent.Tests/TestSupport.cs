namespace EdgeAgent.Tests;

/// <summary>A per-test temporary directory, deleted on dispose.</summary>
public abstract class TempDirTest : IDisposable
{
    private readonly List<string> dirs = new();

    protected string NewDir()
    {
        var d = Path.Combine(Path.GetTempPath(), "edge-agent-tests-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(d);
        dirs.Add(d);
        return d;
    }

    public void Dispose()
    {
        foreach (var d in dirs)
        {
            try { Directory.Delete(d, true); } catch (IOException) { } catch (UnauthorizedAccessException) { }
        }
        GC.SuppressFinalize(this);
    }
}

/// <summary>Collects every log line, so a test can assert that nothing was logged.</summary>
public sealed class RecordingLogger : Microsoft.Extensions.Logging.ILogger
{
    public List<string> Lines { get; } = new();

    public IDisposable? BeginScope<TState>(TState state) where TState : notnull => null;

    public bool IsEnabled(Microsoft.Extensions.Logging.LogLevel logLevel) => true;

    public void Log<TState>(Microsoft.Extensions.Logging.LogLevel logLevel, Microsoft.Extensions.Logging.EventId eventId,
        TState state, Exception? exception, Func<TState, Exception?, string> formatter)
    {
        lock (Lines) Lines.Add($"{logLevel}: {formatter(state, exception)}");
    }
}
