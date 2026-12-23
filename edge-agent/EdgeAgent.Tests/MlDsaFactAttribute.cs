using System.Security.Cryptography;

namespace EdgeAgent.Tests;

/// <summary>
/// Skips a test where this host has no ML-DSA (OpenSSL older than 3.5, or no
/// CNG post-quantum support), unless EDGE_REQUIRE_MLDSA=1: then the test runs
/// and fails instead of skipping.
/// </summary>
public sealed class MlDsaFactAttribute : FactAttribute
{
    public MlDsaFactAttribute()
    {
        if (Environment.GetEnvironmentVariable("EDGE_REQUIRE_MLDSA") == "1") return;
        if (!MLDsa.IsSupported)
            Skip = "ML-DSA is not available on this host; EDGE_REQUIRE_MLDSA=1 fails instead of skipping.";
    }
}
