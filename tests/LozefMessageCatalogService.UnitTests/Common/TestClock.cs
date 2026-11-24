using LozefMessageCatalogService.Core.Application.Ports;

namespace LozefMessageCatalogService.UnitTests.Common;

/// <summary>
/// Controllable clock for deterministic time-dependent tests.
/// </summary>
public sealed class TestClock : IClock
{
    private DateTime _utcNow;

    public TestClock(DateTime? initialTime = null)
    {
        _utcNow = initialTime ?? DateTime.UtcNow;
    }

    public DateTime UtcNow => _utcNow;

    public void Advance(TimeSpan amount) => _utcNow = _utcNow.Add(amount);
    public void Set(DateTime utcNow) => _utcNow = DateTime.SpecifyKind(utcNow, DateTimeKind.Utc);
}