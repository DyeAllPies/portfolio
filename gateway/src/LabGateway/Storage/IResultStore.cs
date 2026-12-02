using System.Collections.Concurrent;
using Hl7.Fhir.Model;

namespace LabGateway.Storage;

/// <summary>
/// Where mapped resources go. The in-memory store backs local runs and the
/// tests; a DynamoDB store replaces it in the AWS deploy (module 2).
/// </summary>
public interface IResultStore
{
    void Save(Bundle bundle);
    Resource? Get(string type, string id);
    IReadOnlyList<Resource> List(string type, string? subjectReference = null);
}

public sealed class InMemoryResultStore : IResultStore
{
    private readonly ConcurrentDictionary<(string Type, string Id), Resource> _items = new();

    public void Save(Bundle bundle)
    {
        foreach (var entry in bundle.Entry)
            if (entry.Resource is { Id: not null } r)
                _items[(r.TypeName, r.Id)] = r;
    }

    public Resource? Get(string type, string id) =>
        _items.TryGetValue((type, id), out var r) ? r : null;

    public IReadOnlyList<Resource> List(string type, string? subjectReference = null) =>
        _items
            .Where(kv => kv.Key.Type == type)
            .Select(kv => kv.Value)
            .Where(r => subjectReference is null || ResultSubject.Of(r) == subjectReference)
            .OrderBy(r => r.Id, StringComparer.Ordinal)
            .ToList();
}
