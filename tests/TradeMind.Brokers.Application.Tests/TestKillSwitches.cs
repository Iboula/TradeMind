using TradeMind.Brokers.Application.LiveSafety;

namespace TradeMind.Brokers.Application.Tests;

internal static class TestKillSwitches
{
    public static InMemoryKillSwitchStore Clear() => new(TimeProvider.System, new NoOpAudit());

    private sealed class NoOpAudit : ICriticalAuditWriter
    {
        public Task WriteAsync(CriticalAuditEntry entry, CancellationToken cancellationToken = default) => Task.CompletedTask;
    }
}
