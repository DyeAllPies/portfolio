using System.Text.Json;
using Amazon.DynamoDBv2;
using Amazon.DynamoDBv2.Model;
using Hl7.Fhir.Model;
using Hl7.Fhir.Serialization;

namespace LabGateway.Storage;

/// <summary>
/// Keeps FHIR resources in one DynamoDB table: hash key pk (the resource type),
/// range key sk (the id), plus subject and the resource as FHIR JSON.
/// </summary>
public sealed class DynamoResultStore(IAmazonDynamoDB db, string table) : IResultStore
{
    private static readonly JsonSerializerOptions Json = new JsonSerializerOptions().ForFhir(ModelInfo.ModelInspector);

    public void Save(Bundle bundle)
    {
        foreach (var entry in bundle.Entry)
        {
            if (entry.Resource is not { Id: not null } r) continue;
            var item = new Dictionary<string, AttributeValue>
            {
                ["pk"] = new() { S = r.TypeName },
                ["sk"] = new() { S = r.Id },
                ["json"] = new() { S = JsonSerializer.Serialize(r, Json) },
            };
            if (ResultSubject.Of(r) is { } subject) item["subject"] = new AttributeValue { S = subject };
            db.PutItemAsync(new PutItemRequest { TableName = table, Item = item }).GetAwaiter().GetResult();
        }
    }

    public Resource? Get(string type, string id)
    {
        var res = db.GetItemAsync(new GetItemRequest
        {
            TableName = table,
            Key = new() { ["pk"] = new() { S = type }, ["sk"] = new() { S = id } },
            ConsistentRead = true,
        }).GetAwaiter().GetResult();
        return res.Item is { Count: > 0 } item ? Parse(item) : null;
    }

    public IReadOnlyList<Resource> List(string type, string? subjectReference = null)
    {
        var request = new QueryRequest
        {
            TableName = table,
            KeyConditionExpression = "pk = :t",
            ExpressionAttributeValues = new() { [":t"] = new() { S = type } },
            ConsistentRead = true,
        };
        if (subjectReference is not null)
        {
            request.FilterExpression = "subject = :s";
            request.ExpressionAttributeValues[":s"] = new AttributeValue { S = subjectReference };
        }

        var found = new List<Resource>();
        do
        {
            var res = db.QueryAsync(request).GetAwaiter().GetResult();
            found.AddRange(res.Items.Select(Parse));
            request.ExclusiveStartKey = res.LastEvaluatedKey;
        } while (request.ExclusiveStartKey is { Count: > 0 });
        return found;
    }

    private static Resource Parse(Dictionary<string, AttributeValue> item) =>
        JsonSerializer.Deserialize<Resource>(item["json"].S, Json)!;
}
