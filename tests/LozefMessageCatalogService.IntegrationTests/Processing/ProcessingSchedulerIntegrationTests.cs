using FluentAssertions;
using LozefMesageCatalogService.Adapter.Infrastructure.PostgreSQL;
using LozefMesageCatalogService.Adapter.Infrastructure.PostgreSQL.Repositories;
using LozefMessageCatalogService.Core.Application.Policies;
using LozefMessageCatalogService.Core.Application.Ports;
using LozefMessageCatalogService.Core.Application.UseCases;
using LozefMessageCatalogService.Core.Domain.Common;
using LozefMessageCatalogService.Core.Domain.Contacts;
using LozefMessageCatalogService.Core.Domain.Events;
using LozefMessageCatalogService.IntegrationTests.Fixtures;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Xunit;

namespace LozefMessageCatalogService.IntegrationTests.Processing;

/// <summary>
/// Integration coverage for T026: claim/fencing persistence, recoverable scheduling and the
/// classification flow with a deterministic (mocked) AI provider that must run outside any
/// database transaction.
/// </summary>
[Collection("IntegrationTests")]
public class ProcessingSchedulerIntegrationTests : IDisposable
{
    private const string LeaseOwner = "worker-a";

    private readonly IntegrationTestFixture _fixture;
    private readonly IServiceScope _scope;
    private readonly IContactRepository _contacts;
    private readonly IProcessingOperationRepository _operations;
    private readonly IDepartmentRepository _departments;
    private readonly IDispatchRepository _dispatches;
    private readonly IEventHandoffStore _handoffs;
    private readonly IUnitOfWork _unitOfWork;
    private readonly CatalogDbContext _db;

    public ProcessingSchedulerIntegrationTests(IntegrationTestFixture fixture)
    {
        _fixture = fixture;
        _scope = fixture.CreateScope();
        var sp = _scope.ServiceProvider;
        _contacts = sp.GetRequiredService<IContactRepository>();
        _operations = sp.GetRequiredService<IProcessingOperationRepository>();
        _departments = sp.GetRequiredService<IDepartmentRepository>();
        _dispatches = sp.GetRequiredService<IDispatchRepository>();
        _handoffs = sp.GetRequiredService<IEventHandoffStore>();
        _unitOfWork = sp.GetRequiredService<IUnitOfWork>();
        _db = sp.GetRequiredService<CatalogDbContext>();
    }

    public void Dispose() => _scope.Dispose();

    [Fact]
    public async Task Claim_PersistsFencingTokenAndRejectsStaleCompletion()
    {
        // Arrange
        var contact = await SeedContactAsync();
        var operation = await SeedOperationAsync(contact.Id);

        var startedAt = DateTime.UtcNow;
        var versionBeforeClaim = operation.Version;
        var token1 = operation.Claim(
            LeaseOwner, startedAt.AddSeconds(-1), startedAt.AddMinutes(-1), TimeSpan.FromSeconds(120));

        // Act - persist the claim exactly like the scheduler does before executing work.
        var claimed = await _operations.TryUpdateAsync(operation, versionBeforeClaim, CancellationToken.None);

        // Assert - the claim is durable, including the fencing token.
        claimed.Should().BeTrue();
        var persisted = await LoadOperationAsync(contact.Id);
        persisted.Should().NotBeNull();
        persisted!.Status.Should().Be(ProcessingStatus.Running);
        persisted.FencingToken.Should().Be(1);
        persisted.LeaseOwner.Should().Be(LeaseOwner);
        persisted.Version.Should().Be(versionBeforeClaim + 1);

        // Act - another worker reclaims after the lease expired.
        var versionBeforeReclaim = operation.Version;
        var token2 = operation.Claim(
            "worker-b", DateTime.UtcNow.AddSeconds(30), DateTime.UtcNow, TimeSpan.FromSeconds(120));
        var reclaimed = await _operations.TryUpdateAsync(operation, versionBeforeReclaim, CancellationToken.None);

        // Assert - fencing advances monotonically and is persisted.
        reclaimed.Should().BeTrue();
        token2.Should().Be(token1 + 1);

        var afterReclaim = await LoadOperationAsync(contact.Id);
        afterReclaim!.FencingToken.Should().Be(2);
        afterReclaim.LeaseOwner.Should().Be("worker-b");

        // Act & Assert - the stale worker cannot complete with its old token.
        var staleComplete = () => operation.Complete(LeaseOwner, token1, operation.Version);
        staleComplete.Should().Throw<DomainException>()
            .Where(e => e.Code == "operation_lease_lost");
    }

    [Fact]
    public async Task Recovery_RecordAttempt_PersistsRecoverableSchedule()
    {
        // Arrange
        var contact = await SeedContactAsync();
        var operation = await SeedOperationAsync(contact.Id);

        var startedAt = DateTime.UtcNow.AddMinutes(-5);
        operation.Claim(LeaseOwner, DateTime.UtcNow.AddSeconds(-1), startedAt, TimeSpan.FromSeconds(120));
        (await _operations.TryUpdateAsync(operation, operation.Version - 1, CancellationToken.None)).Should().BeTrue();

        var nextAttemptAt = DateTime.UtcNow.AddSeconds(30);
        var version = operation.Version;

        // Act - mirror the scheduler recovery path.
        operation.RecordAttempt(1, nextAttemptAt, "lease_expired", "Lease expired, scheduling retry.");
        var persisted = await _operations.TryUpdateAsync(operation, version, CancellationToken.None);

        // Assert
        persisted.Should().BeTrue();

        var reloaded = await LoadOperationAsync(contact.Id);
        reloaded!.Status.Should().Be(ProcessingStatus.Pending);
        reloaded.AttemptCount.Should().Be(1);
        reloaded.NextAttemptAt.Should().NotBeNull();
        reloaded.NextAttemptAt!.Value.Should().BeCloseTo(nextAttemptAt, TimeSpan.FromSeconds(2));
        reloaded.LeaseOwner.Should().BeNull();
        reloaded.LeaseUntil.Should().BeNull();
    }

    [Fact]
    public async Task Classify_RunsAiOutsideTransaction_AndAppliesVersionedResultWithContiguousSequences()
    {
        // Arrange
        var contact = await SeedContactAsync();
        var operation = await SeedOperationAsync(contact.Id);

        var token = operation.Claim(
            LeaseOwner, DateTime.UtcNow.AddMinutes(1), DateTime.UtcNow, TimeSpan.FromSeconds(120));
        (await _operations.TryUpdateAsync(operation, operation.Version - 1, CancellationToken.None)).Should().BeTrue();
        var operationVersion = operation.Version;

        var classifier = new RecordingClassifier(_db)
        {
            Result = new ClassificationResult(
                false, "TECH", Priority.High, "  Cobrança duplicada  ", null,
                ReasonCode: "classified", Confidence: 0.9, ProblemId: Guid.NewGuid(), "1.0.0")
        };

        var sut = new ClassifyContact(
            _contacts, _departments, _dispatches, _operations, _handoffs,
            new OperationalOccurrenceRepository(_db),
            classifier, new AutomaticClassificationPolicy(), _unitOfWork, new SystemClock());

        // Act
        await sut.ExecuteAsync(contact.Id, 1, LeaseOwner, token, operationVersion, CancellationToken.None);

        // Assert - AI never ran inside a transaction.
        classifier.TransactionWasActive.Should().BeFalse();

        var reloadedContact = await LoadContactAsync(contact.Id);
        reloadedContact.Should().NotBeNull();
        reloadedContact!.Status.Should().Be(ContactStatus.AwaitingDispatch);
        reloadedContact.CategoryCode.Should().Be("TECH");
        reloadedContact.Priority.Should().Be(Priority.High);
        reloadedContact.Subject.Should().Be("Cobrança duplicada");
        reloadedContact.Content.Should().Be(contact.Content);
        reloadedContact.ContentHash.Should().Be(contact.ContentHash);

        var reloadedOperation = await LoadOperationAsync(contact.Id);
        reloadedOperation!.Status.Should().Be(ProcessingStatus.Completed);
        reloadedOperation.FencingToken.Should().Be(token);
        reloadedOperation.Version.Should().Be(operationVersion + 1);

        var events = await LoadEventsAsync(contact.Id);
        events.Should().HaveCount(2);
        events.Select(e => e.Sequence).Should().Equal(1L, 2L);
        events[0].EventType.Should().Be(CatalogEventTypes.ClassificationOccurred);
        events[1].EventType.Should().Be(CatalogEventTypes.DispatchRequested);

        using var verificationScope = _fixture.CreateScope();
        var verificationDb = verificationScope.ServiceProvider.GetRequiredService<CatalogDbContext>();
        var dispatch = await verificationDb.Dispatches
            .SingleOrDefaultAsync(d => d.ContactId == contact.Id);
        dispatch.Should().NotBeNull();
        dispatch!.DepartmentId.Should().NotBe(Guid.Empty);
    }

    private async Task<Contact> SeedContactAsync()
    {
        var suffix = Guid.NewGuid().ToString("N");
        var contact = Contact.Create(
            Guid.NewGuid(), $"cust-{suffix}", "email", $"msg-{suffix}", "Conteúdo original", DateTime.UtcNow);

        await _contacts.CreateAsync(contact, CancellationToken.None);
        await _unitOfWork.CommitAsync(CancellationToken.None);
        return contact;
    }

    private async Task<ProcessingOperation> SeedOperationAsync(Guid contactId)
    {
        var operation = ProcessingOperation.Create(
            Guid.NewGuid(), contactId, ProcessingStage.Classify, 1, "1.0", DateTime.UtcNow);

        await _operations.AddAsync(operation, CancellationToken.None);
        await _unitOfWork.SaveChangesAsync(CancellationToken.None);
        return operation;
    }

    private async Task<Contact?> LoadContactAsync(Guid contactId)
    {
        using var scope = _fixture.CreateScope();
        return await scope.ServiceProvider.GetRequiredService<IContactRepository>()
            .GetByIdAsync(contactId, CancellationToken.None);
    }

    private async Task<ProcessingOperation?> LoadOperationAsync(Guid contactId)
    {
        using var scope = _fixture.CreateScope();
        return await scope.ServiceProvider.GetRequiredService<IProcessingOperationRepository>()
            .GetByGenerationAsync(contactId, ProcessingStage.Classify, 1, CancellationToken.None);
    }

    private async Task<List<EventHandoffRow>> LoadEventsAsync(Guid contactId)
    {
        using var scope = _fixture.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<CatalogDbContext>();
        return await db.EventHandoffs
            .Where(h => h.ContactId == contactId)
            .OrderBy(h => h.Sequence)
            .ToListAsync(CancellationToken.None);
    }

    private sealed class RecordingClassifier(CatalogDbContext db) : IMessageClassifier
    {
        public ClassificationResult Result { get; set; } =
            new(false, "TECH", Priority.Normal, "Assunto", null);

        public bool TransactionWasActive { get; private set; }

        public Task<ClassificationResult> ClassifyAsync(
            Contact contact,
            IReadOnlyCollection<string> availableCategories,
            CancellationToken ct)
        {
            TransactionWasActive = db.Database.CurrentTransaction is not null;
            return Task.FromResult(Result);
        }
    }
}
