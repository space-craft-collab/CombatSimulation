using Microsoft.EntityFrameworkCore;
using Shared.Infrastructure.Persistence;
using Xunit;

namespace OrleansMonsterArena.Tests;

/// <summary>
/// Covers schema and connection-string guards on
/// <see cref="ModuleDatabaseExtensions"/> and
/// <see cref="ModuleDbContext"/> without a database.
/// </summary>
public sealed class ModuleDatabaseTests
{
    private const string PlaceholderConnection = "Server=localhost,1433;Database=OrleansMonsterArena";

    [Theory]
    [InlineData("")]
    [InlineData("   ")]
    public void UseModuleSqlServer_BlankConnectionString_ThrowsArgumentException(string connectionString)
    {
        // Arrange
        var options = new DbContextOptionsBuilder();

        // Act
        var configure = () => options.UseModuleSqlServer(connectionString, "catalog");

        // Assert
        Assert.Throws<ArgumentException>(configure);
    }

    [Fact]
    public void UseModuleSqlServer_NullConnectionString_ThrowsArgumentNullException()
    {
        // Arrange
        var options = new DbContextOptionsBuilder();

        // Act
        var configure = () => options.UseModuleSqlServer(null!, "catalog");

        // Assert
        Assert.Throws<ArgumentNullException>(configure);
    }

    [Theory]
    [InlineData("")]
    [InlineData("   ")]
    public void UseModuleSqlServer_BlankSchema_ThrowsArgumentException(string schema)
    {
        // Arrange
        var options = new DbContextOptionsBuilder();

        // Act
        var configure = () => options.UseModuleSqlServer(PlaceholderConnection, schema);

        // Assert
        Assert.Throws<ArgumentException>(configure);
    }

    [Fact]
    public void UseModuleSqlServer_NullSchema_ThrowsArgumentNullException()
    {
        // Arrange
        var options = new DbContextOptionsBuilder();

        // Act
        var configure = () => options.UseModuleSqlServer(PlaceholderConnection, null!);

        // Assert
        Assert.Throws<ArgumentNullException>(configure);
    }

    [Theory]
    [InlineData("")]
    [InlineData("   ")]
    public void ModuleDbContext_BlankSchema_ThrowsArgumentException(string schema)
    {
        // Arrange
        var options = new DbContextOptionsBuilder<TestModuleDbContext>().Options;

        // Act
        var create = () => new TestModuleDbContext(options, schema);

        // Assert
        Assert.Throws<ArgumentException>(create);
    }

    [Fact]
    public void ModuleDbContext_NullSchema_ThrowsArgumentNullException()
    {
        // Arrange
        var options = new DbContextOptionsBuilder<TestModuleDbContext>().Options;

        // Act
        var create = () => new TestModuleDbContext(options, null!);

        // Assert
        Assert.Throws<ArgumentNullException>(create);
    }

    private sealed class TestModuleDbContext(DbContextOptions<TestModuleDbContext> options, string schema)
        : ModuleDbContext(options, schema);
}
