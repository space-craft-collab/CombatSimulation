using Xunit;

namespace OrleansMonsterArena.Tests;

/// <summary>
/// Guard-clause tests for <see cref="TableStorageHealthCheck"/>.
/// </summary>
public sealed class TableStorageHealthCheckTests
{
    [Fact]
    public void Constructor_NullClient_ThrowsArgumentNullException()
    {
        // Act & Assert
        Assert.Throws<ArgumentNullException>(() => new TableStorageHealthCheck(null!));
    }
}
