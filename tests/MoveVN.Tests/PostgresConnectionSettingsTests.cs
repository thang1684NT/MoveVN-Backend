using FluentAssertions;
using MoveVN.Infrastructure.Persistence;
using Npgsql;

namespace MoveVN.Tests;

public class PostgresConnectionSettingsTests
{
    private const string Session = "Host=aws-1-ap-southeast-1.pooler.supabase.com;Port=5432;Database=postgres;Username=test;Password=fake-secret";

    [Fact]
    public void Supabase_session_pool_is_bounded_and_preserves_endpoint_and_credentials()
    {
        var settings = new NpgsqlConnectionStringBuilder(PostgresConnectionSettings.Normalize(Session));
        settings.MaxPoolSize.Should().Be(10);
        settings.MinPoolSize.Should().Be(0);
        settings.ConnectionIdleLifetime.Should().Be(30);
        settings.ConnectionPruningInterval.Should().Be(10);
        settings.ConnectionLifetime.Should().Be(300);
        settings.Port.Should().Be(5432);
        settings.Username.Should().Be("test");
        settings.Password.Should().Be("fake-secret");
    }

    [Fact]
    public void Explicit_limits_are_preserved_and_normalization_is_idempotent()
    {
        var raw = Session + ";MaxPoolSize=6;MinPoolSize=1;Connection Idle Lifetime=60;Connection Lifetime=120";
        var normalized = PostgresConnectionSettings.Normalize(raw);
        PostgresConnectionSettings.Normalize(normalized).Should().Be(normalized);
        var settings = new NpgsqlConnectionStringBuilder(normalized);
        settings.MaxPoolSize.Should().Be(6);
        settings.MinPoolSize.Should().Be(1);
        settings.ConnectionIdleLifetime.Should().Be(60);
        settings.ConnectionLifetime.Should().Be(120);
    }

    [Theory]
    [InlineData("Host=localhost;Database=test;Username=test;Password=fake")]
    [InlineData("Host=db.test.supabase.co;Database=test;Username=test;Password=fake")]
    [InlineData("Host=aws-1-ap-southeast-1.pooler.supabase.com;Port=6543;Database=test;Username=test;Password=fake")]
    public void Other_endpoints_keep_existing_pool_defaults(string raw)
    {
        var settings = new NpgsqlConnectionStringBuilder(PostgresConnectionSettings.Normalize(raw));
        settings.Keys.Cast<string>().Should().NotContain("Maximum Pool Size");
        settings.MaxPoolSize.Should().Be(100);
    }

    [Fact]
    public void Explicit_unpooled_connections_are_preserved()
    {
        var settings = new NpgsqlConnectionStringBuilder(PostgresConnectionSettings.Normalize(Session + ";Pooling=false"));
        settings.Pooling.Should().BeFalse();
        settings.Keys.Cast<string>().Should().NotContain("Maximum Pool Size");
    }

    [Fact]
    public void Invalid_pool_range_fails_without_exposing_connection_secrets()
    {
        var action = () => PostgresConnectionSettings.Normalize(Session + ";Minimum Pool Size=20");
        action.Should().Throw<InvalidOperationException>().WithMessage("PostgreSQL Minimum Pool Size must not exceed Maximum Pool Size.");
    }
}
