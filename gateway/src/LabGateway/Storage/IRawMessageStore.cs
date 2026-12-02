using Amazon.S3;
using Amazon.S3.Model;

namespace LabGateway.Storage;

/// <summary>Keeps the raw HL7 text of each message that arrives, as the record of it.</summary>
public interface IRawMessageStore
{
    Task SaveAsync(string er7, CancellationToken ct);
}

public sealed class NoRawMessageStore : IRawMessageStore
{
    public Task SaveAsync(string er7, CancellationToken ct) => Task.CompletedTask;
}

public sealed class S3RawMessageStore(IAmazonS3 s3, string bucket) : IRawMessageStore
{
    public async Task SaveAsync(string er7, CancellationToken ct) =>
        await s3.PutObjectAsync(new PutObjectRequest
        {
            BucketName = bucket,
            Key = $"raw/{DateTime.UtcNow:yyyy/MM/dd}/{Guid.NewGuid():N}.hl7",
            ContentBody = er7,
            ContentType = "text/plain",
            ServerSideEncryptionMethod = ServerSideEncryptionMethod.AES256,
        }, ct);
}
