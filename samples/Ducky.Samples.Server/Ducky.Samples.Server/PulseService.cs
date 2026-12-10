using Ducky.Samples.Server.Client;

namespace Ducky.Samples.Server;

/// <summary>
/// A background producer: once a second it publishes a new <see cref="PulseState"/> to the singleton
/// <see cref="StateSource{TState}"/>, which every circuit's store receives (SPEC §5.11). It never touches a store, and
/// <see cref="StateSource{TState}.Publish"/> returns at once, whatever the circuits are doing.
/// </summary>
internal sealed class PulseService(StateSource<PulseState> pulse, TimeProvider time) : BackgroundService
{
    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        using var timer = new PeriodicTimer(TimeSpan.FromSeconds(1), time);
        var beat = 0;
        while (await timer.WaitForNextTickAsync(stoppingToken).ConfigureAwait(false))
        {
            pulse.Publish(new PulseState(++beat, time.GetUtcNow()));
        }
    }
}
