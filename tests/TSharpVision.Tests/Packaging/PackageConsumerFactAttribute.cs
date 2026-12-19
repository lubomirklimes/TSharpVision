using Xunit;

namespace TSharpVision.Tests.Packaging;

/// <summary>Runs only with <c>TSV_RUN_PACKAGE_CONSUMER_TESTS=1</c>: it packs libraries and builds programs that use them.</summary>
public sealed class PackageConsumerFactAttribute : FactAttribute
{
    public const string EnvironmentVariable = "TSV_RUN_PACKAGE_CONSUMER_TESTS";

    public PackageConsumerFactAttribute()
    {
        if (Environment.GetEnvironmentVariable(EnvironmentVariable) != "1")
            Skip = $"Packs and builds consumers: set {EnvironmentVariable}=1.";
    }
}
