using FluentAssertions;
using LozefMessageCatalogService.Core.Domain.Common;
using LozefMessageCatalogService.Core.Domain.Contacts;
using LozefMessageCatalogService.UnitTests.Common;
using Xunit;

namespace LozefMessageCatalogService.UnitTests.Domain;

public class ProcessingOperationTests
{
    [Fact]
    public void Create_ValidInput_ShouldCreateOperation()
    {
        // Act
        var op = TestDataBuilder.AProcessingOperation().Build();

        // Assert
        op.Should().NotBeNull();
        op.Id.Should().NotBe(Guid.Empty);
        op.ContactId.Should().NotBe(Guid.Empty);
        op.Stage.Should().Be(ProcessingStage.Classify);
        op.Generation.Should().Be(1);
        op.Status.Should().Be(ProcessingStatus.Pending);
        op.AttemptCount.Should().Be(0);
        op.Version.Should().Be(1);
    }

    [Fact]
    public void Claim_ValidLease_ShouldReturnFencingTokenAndSetRunning()
    {
        // Arrange
        var op = TestDataBuilder.AProcessingOperation().Build();
        var leaseOwner = "worker-1";
        var leaseUntil = DateTime.UtcNow.AddSeconds(30);
        var deadline = TimeSpan.FromSeconds(120);

        // Act
        var fencingToken = op.Claim(leaseOwner, leaseUntil, DateTime.UtcNow, deadline);

        // Assert
        fencingToken.Should().Be(1);
        op.Status.Should().Be(ProcessingStatus.Running);
        op.LeaseOwner.Should().Be(leaseOwner);
        op.LeaseUntil.Should().BeCloseTo(leaseUntil, TimeSpan.FromSeconds(1));
        op.DeadlineAt.Should().BeCloseTo(DateTime.UtcNow.Add(deadline), TimeSpan.FromSeconds(2));
        op.Version.Should().Be(2);
    }

    [Fact]
    public void Claim_AlreadyRunningWithActiveLease_ShouldThrow()
    {
        // Arrange
        var op = TestDataBuilder.AProcessingOperation().Build();
        op.Claim("worker-1", DateTime.UtcNow.AddMinutes(1), DateTime.UtcNow, TimeSpan.FromSeconds(120));

        // Act
        var act = () => op.Claim("worker-2", DateTime.UtcNow.AddMinutes(1), DateTime.UtcNow, TimeSpan.FromSeconds(120));

        // Assert
        act.Should().Throw<DomainException>()
            .Where(e => e.Code == "operation_lease_active");
    }

    [Fact]
    public void Claim_CompletedOperation_ShouldThrow()
    {
        // Arrange
        var op = TestDataBuilder.AProcessingOperation().Build();
        op.Claim("worker-1", DateTime.UtcNow.AddMinutes(1), DateTime.UtcNow, TimeSpan.FromSeconds(120));
        op.Complete("worker-1", 1, op.Version);

        // Act
        var act = () => op.Claim("worker-2", DateTime.UtcNow.AddMinutes(1), DateTime.UtcNow, TimeSpan.FromSeconds(120));

        // Assert
        act.Should().Throw<DomainException>()
            .Where(e => e.Code == "operation_not_claimable");
    }

    [Fact]
    public void RenewLease_RunningOperation_ShouldExtendLease()
    {
        // Arrange
        var op = TestDataBuilder.AProcessingOperation().Build();
        op.Claim("worker-1", DateTime.UtcNow.AddMinutes(1), DateTime.UtcNow, TimeSpan.FromSeconds(120));
        var newLeaseUntil = DateTime.UtcNow.AddMinutes(2);

        // Act
        op.RenewLease(newLeaseUntil);

        // Assert
        op.LeaseUntil.Should().BeCloseTo(newLeaseUntil, TimeSpan.FromSeconds(1));
        op.Version.Should().Be(3);
    }

    [Fact]
    public void RecordAttempt_ShouldIncrementAttemptCountAndSetPending()
    {
        // Arrange
        var op = TestDataBuilder.AProcessingOperation().Build();
        op.Claim("worker-1", DateTime.UtcNow.AddMinutes(1), DateTime.UtcNow, TimeSpan.FromSeconds(120));

        // Act
        op.RecordAttempt(2, DateTime.UtcNow.AddMinutes(5), "transient_error", "Temporary failure");

        // Assert
        op.AttemptCount.Should().Be(2);
        op.NextAttemptAt.Should().NotBeNull();
        op.LastErrorCode.Should().Be("transient_error");
        op.SanitizedReason.Should().Be("Temporary failure");
        op.Status.Should().Be(ProcessingStatus.Pending);
        op.LeaseOwner.Should().BeNull();
        op.Version.Should().Be(3);
    }

    [Fact]
    public void Complete_ValidFencing_ShouldMarkCompleted()
    {
        // Arrange
        var op = TestDataBuilder.AProcessingOperation().Build();
        var fencingToken = op.Claim("worker-1", DateTime.UtcNow.AddMinutes(1), DateTime.UtcNow, TimeSpan.FromSeconds(120));
        var version = op.Version;

        // Act
        op.Complete("worker-1", fencingToken, version);

        // Assert
        op.Status.Should().Be(ProcessingStatus.Completed);
        op.LeaseOwner.Should().BeNull();
        op.Version.Should().Be(version + 1);
    }

    [Fact]
    public void Complete_WrongFencingToken_ShouldThrow()
    {
        // Arrange
        var op = TestDataBuilder.AProcessingOperation().Build();
        op.Claim("worker-1", DateTime.UtcNow.AddMinutes(1), DateTime.UtcNow, TimeSpan.FromSeconds(120));
        var version = op.Version;

        // Act
        var act = () => op.Complete("worker-1", 999, version);

        // Assert
        act.Should().Throw<DomainException>()
            .Where(e => e.Code == "operation_fencing_mismatch");
    }

    [Fact]
    public void Complete_WrongLeaseOwner_ShouldThrow()
    {
        // Arrange
        var op = TestDataBuilder.AProcessingOperation().Build();
        var fencingToken = op.Claim("worker-1", DateTime.UtcNow.AddMinutes(1), DateTime.UtcNow, TimeSpan.FromSeconds(120));
        var version = op.Version;

        // Act
        var act = () => op.Complete("worker-2", fencingToken, version);

        // Assert
        act.Should().Throw<DomainException>()
            .Where(e => e.Code == "operation_lease_lost");
    }

    [Fact]
    public void Complete_WrongVersion_ShouldThrow()
    {
        // Arrange
        var op = TestDataBuilder.AProcessingOperation().Build();
        var fencingToken = op.Claim("worker-1", DateTime.UtcNow.AddMinutes(1), DateTime.UtcNow, TimeSpan.FromSeconds(120));

        // Act
        var act = () => op.Complete("worker-1", fencingToken, op.Version + 100);

        // Assert
        act.Should().Throw<DomainException>()
            .Where(e => e.Code == "operation_version_mismatch");
    }

    [Fact]
    public void Fail_ValidFencing_ShouldMarkFailed()
    {
        // Arrange
        var op = TestDataBuilder.AProcessingOperation().Build();
        var fencingToken = op.Claim("worker-1", DateTime.UtcNow.AddMinutes(1), DateTime.UtcNow, TimeSpan.FromSeconds(120));
        var version = op.Version;

        // Act
        op.Fail("worker-1", fencingToken, version, "permanent_error", "Permanent failure reason");

        // Assert
        op.Status.Should().Be(ProcessingStatus.Failed);
        op.LastErrorCode.Should().Be("permanent_error");
        op.SanitizedReason.Should().Be("Permanent failure reason");
    }

    [Fact]
    public void Suspend_ValidFencing_ShouldMarkSuspended()
    {
        // Arrange
        var op = TestDataBuilder.AProcessingOperation().Build();
        var fencingToken = op.Claim("worker-1", DateTime.UtcNow.AddMinutes(1), DateTime.UtcNow, TimeSpan.FromSeconds(120));
        var version = op.Version;

        // Act
        op.Suspend("worker-1", fencingToken, version, "Manual intervention needed");

        // Assert
        op.Status.Should().Be(ProcessingStatus.Suspended);
        op.SanitizedReason.Should().Be("Manual intervention needed");
    }

    [Fact]
    public void IsLeaseExpired_WhenLeasePassed_ShouldReturnTrue()
    {
        // Arrange
        var op = TestDataBuilder.AProcessingOperation().Build();
        op.Claim("worker-1", DateTime.UtcNow.AddSeconds(-10), DateTime.UtcNow.AddMinutes(-5), TimeSpan.FromSeconds(120));

        // Act
        var expired = op.IsLeaseExpired(DateTime.UtcNow);

        // Assert
        expired.Should().BeTrue();
    }

    [Fact]
    public void IsDeadlineExceeded_WhenDeadlinePassed_ShouldReturnTrue()
    {
        // Arrange
        var op = TestDataBuilder.AProcessingOperation().Build();
        op.Claim("worker-1", DateTime.UtcNow.AddMinutes(10), DateTime.UtcNow.AddMinutes(-5), TimeSpan.FromSeconds(120));

        // Act
        var exceeded = op.IsDeadlineExceeded(DateTime.UtcNow);

        // Assert
        exceeded.Should().BeTrue();
    }
}