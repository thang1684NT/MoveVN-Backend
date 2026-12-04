using DocumentProtection;

try
{
    var options = Options.Parse(args);
    using var cancellation = new CancellationTokenSource();
    Console.CancelKeyPress += (_, e) => { e.Cancel = true; cancellation.Cancel(); };
    await new MigrationRunner(options).RunAsync(cancellation.Token);
    return 0;
}
catch (OperationCanceledException) { Console.Error.WriteLine("Cancelled; durable journal retained. Use resume."); return 2; }
catch (Exception e)
{
    // Provider exception messages, SQL and connection strings may contain personal data.
    Console.Error.WriteLine($"Stopped safely ({e.GetType().Name}). Review configuration and encrypted journal; no secrets are printed.");
    return 1;
}
