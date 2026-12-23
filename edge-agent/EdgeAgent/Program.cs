using EdgeAgent;

return await Cli.ExecuteAsync(args, Environment.GetEnvironmentVariable, Console.Out, Console.Error, o =>
{
    // Pins the TLS key-exchange groups: before any crypto call, OpenSSL reads its config once.
    PqConfig.Apply(o.Pq);
    return AgentHost.RunAsync(o);
});
