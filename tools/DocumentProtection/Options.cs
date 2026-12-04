using Microsoft.Extensions.Configuration;
using Npgsql;

namespace DocumentProtection;

public sealed record Options(string Mode, string Environment, string StateDirectory, int BatchSize,
    string Postgres, string Mongo, string MongoDatabase, IConfiguration Configuration, string BackupKey)
{
    public static Options Parse(string[] args)
    {
        var mode = args.FirstOrDefault() ?? "dry-run";
        if (mode is not ("inventory" or "dry-run" or "backup" or "restore-check" or "restore-test" or "apply" or "resume" or "verify" or "rollback"))
            throw new ArgumentException("Unknown mode.");
        string Required(string name) => EnvironmentVariable(name);
        string? Arg(string name) { var i = Array.IndexOf(args, name); return i >= 0 && i + 1 < args.Length ? args[i + 1] : null; }
        var environment = Required("MIGRATION_ENVIRONMENT");
        if (mode is "apply" or "resume" or "rollback" or "restore-test")
        {
            if (Arg("--confirm") != environment || !args.Contains("--compatible-writers"))
                throw new InvalidOperationException("Explicit environment confirmation and compatible writers are required.");
        }
        var directory = Path.GetFullPath(Arg("--state") ?? throw new ArgumentException("--state required."));
        var batch = int.TryParse(Arg("--batch"), out var b) ? b : 50;
        if (batch is < 1 or > 1000) throw new ArgumentOutOfRangeException("batch");
        var pg = Required("MIGRATION_POSTGRES");
        var cs = new NpgsqlConnectionStringBuilder(pg) { IncludeErrorDetail = false, LogParameters = false };
        var config = new ConfigurationBuilder().AddInMemoryCollection(new Dictionary<string, string?>
        {
            ["ENCRYPTION_KEY"] = Required("MIGRATION_ENCRYPTION_KEY"),
            ["ENCRYPTION_WRITE_GCM"] = "true",
            ["CLOUDINARY_CLOUD_NAME"] = Required("MIGRATION_CLOUD_NAME"),
            ["CLOUDINARY_API_KEY"] = Required("MIGRATION_CLOUD_API_KEY"),
            ["CLOUDINARY_API_SECRET"] = Required("MIGRATION_CLOUD_API_SECRET")
        }).Build();
        return new(mode, environment, directory, batch, cs.ConnectionString,
            Required("MIGRATION_MONGO"), Required("MIGRATION_MONGO_DATABASE"), config, Required("MIGRATION_BACKUP_KEY"));
    }

    private static string EnvironmentVariable(string name) => System.Environment.GetEnvironmentVariable(name)
        is { Length: > 0 } value ? value : throw new InvalidOperationException($"Missing {name}.");
}
