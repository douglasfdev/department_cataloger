using System.Text.Json;
using LozefMesageCatalogService.Adapter.Infrastructure.Configuration;
using LozefMesageCatalogService.Adapter.Infrastructure.Messaging;
using LozefMesageCatalogService.Adapter.Infrastructure.MongoDB;
using LozefMesageCatalogService.Adapter.Infrastructure.PostgreSQL;
using LozefMessageCatalogService.Core.Application.Ports;
using LozefMessageCatalogService.Core.Domain.Contacts;
using LozefMessageCatalogService.Core.Domain.Events;
using LozefMessageCatalogService.IntegrationTests.Fixtures;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Storage;
using Microsoft.Extensions.DependencyInjection;
using MongoDB.Driver;
using Wolverine;
using Wolverine.EntityFrameworkCore;
using Xunit;

namespace LozefMessageCatalogService.IntegrationTests.Messaging;

/// <summary>
/// Integration tests for messaging-by-reference with atomicity using Testcontainers
/// (PostgreSQL + MongoDB + RabbitMQ). Tests the complete flow:
/// 1. EventHandoffRelay writes to MongoDB and claims outbox
/// 2. MongoOutboxDispatcher publishes EventDocumentReference via Wolverine EF Core outbox + records transport receipt
/// 3. EventDocumentReferenceHandler validates, retrieves document, delegates to CatalogEventHandlers, commits transaction
/// 4. CatalogEventHandlers applies business effects + records consumer receipt in same EF transaction
/// </summary>
[Collection("IntegrationTests")]
public sealed class MessagingByReferenceIntegrationTests : IAsyncLifetime
{
    private readonly IntegrationTestFixture _fixture;
    private IServiceProvider _services = null!;

    public MessagingByReferenceIntegrationTests(IntegrationTestFixture fixture)
    {
        _fixture = fixture;
    }

    public async Task InitializeAsync()
    {
        _services = _fixture.ServiceProvider;
        using var scope = _services.CreateScope();
        await EnsureCatalogPublishedAsync(scope);
        // Collection tests run serially; clear only this fixture's owned Mongo database.
        var mongo = scope.ServiceProvider.GetRequiredService<IMongoDatabase>();
        await mongo.GetCollection<MongoDB.Bson.BsonDocument>(MongoEventDocumentStore.DefaultCollectionName)
            .DeleteManyAsync(FilterDefinition<MongoDB.Bson.BsonDocument>.Empty);
    }

    public Task DisposeAsync() => Task.CompletedTask;

    [Fact]
    public async Task EventDocumentReferenceHandler_ValidReference_ProcessesAndCommitsAtomically()
    {
        // Arrange: Write a document to MongoDB event_documents collection
        using var scope = _services.CreateScope();
        var documentStore = scope.ServiceProvider.GetRequiredService<IEventDocumentStore>();
        var eventId = Guid.NewGuid();
        var contactId = Guid.NewGuid();
        
        // Arrange: Pre-create contact so ClassificationOccurred handler can update it
        var dbContext = scope.ServiceProvider.GetRequiredService<CatalogDbContext>();
        await EnsureCatalogPublishedAsync(scope);
        await dbContext.Database.ExecuteSqlRawAsync($"""
            INSERT INTO contacts (id, customer_id, channel, source_message_id, content, content_hash, received_at, expires_at, status, version)
            VALUES ('{contactId}', 'cust-test', 'email', 'msg-{contactId}', 'test content', '{Convert.ToHexString(System.Security.Cryptography.SHA256.HashData(System.Text.Encoding.UTF8.GetBytes("test content"))).ToLowerInvariant()}', '{DateTime.UtcNow:yyyy-MM-ddTHH:mm:ss.fffZ}', '{DateTime.UtcNow.AddDays(30):yyyy-MM-ddTHH:mm:ss.fffZ}', 'Received', 1)
            ON CONFLICT (id) DO NOTHING
        """);

        var payload = JsonDocument.Parse($$"""
        {
            "contactId": "{{contactId}}",
            "categoryCode": "TECH",
            "priority": "High",
            "subject": "Test classification",
            "catalogVersion": "1.0.0",
            "problemId": "11111111-1111-1111-1111-111111111111",
            "needsReview": false,
            "confidence": 0.95
        }
        """).RootElement;

        var metadata = new EventDocumentMetadata(
            EventType: CatalogEventTypes.ClassificationOccurred,
            SchemaVersion: 1,
            CorrelationId: contactId,
            CausationId: null,
            StoreAlias: MongoEventDocumentStore.DefaultStoreAlias,
            ContactId: contactId,
            Sequence: 1,
            OccurredAt: DateTime.UtcNow);

        var outcome = await documentStore.StoreAsync(eventId, metadata, payload, CancellationToken.None);
        Assert.Equal(DocumentStoreOutcome.Inserted, outcome);

        // Act: Handle the EventDocumentReference
        var handler = scope.ServiceProvider.GetRequiredService<IEventDocumentReferenceHandler>();
        var reference = new EventDocumentReference(
            EventId: eventId,
            EventType: CatalogEventTypes.ClassificationOccurred,
            SchemaVersion: 1,
            StoreAlias: MongoEventDocumentStore.DefaultStoreAlias,
            CorrelationId: contactId,
            CausationId: null,
            PayloadHash: ComputeHash(payload),
            Route: "contact-classified");

        await handler.HandleAsync(reference, CancellationToken.None);

        // Assert: Verify contact was updated in PostgreSQL (classification applied)
        var contactRepo = scope.ServiceProvider.GetRequiredService<IContactRepository>();
        var contact = await contactRepo.GetByIdAsync(contactId, CancellationToken.None);
        Assert.NotNull(contact);
        Assert.Equal("TECH", contact.CategoryCode);
        Assert.Equal(Priority.High, contact.Priority);
        Assert.Equal("Test classification", contact.Subject);

        // Assert: Verify consumer receipt was recorded (query via EF Core directly)
        var db = scope.ServiceProvider.GetRequiredService<CatalogDbContext>();
        var receipt = await db.ConsumerReceipts
            .FirstOrDefaultAsync(r => r.ConsumerName == "catalog-handler" && r.EventId == eventId, CancellationToken.None);
        Assert.NotNull(receipt);
        Assert.Equal("catalog-handler", receipt.ConsumerName);
        Assert.Equal(eventId, receipt.EventId);
        Assert.Equal(contactId, receipt.ContactId);
    }

    [Fact]
    public async Task EventDocumentReferenceHandler_MissingDocument_ThrowsForRetry()
    {
        // Arrange: No document in MongoDB
        using var scope = _services.CreateScope();
        var handler = scope.ServiceProvider.GetRequiredService<IEventDocumentReferenceHandler>();
        var eventId = Guid.NewGuid();
        var contactId = Guid.NewGuid();

        var reference = new EventDocumentReference(
            EventId: eventId,
            EventType: CatalogEventTypes.ClassificationOccurred,
            SchemaVersion: 1,
            StoreAlias: MongoEventDocumentStore.DefaultStoreAlias,
            CorrelationId: contactId,
            CausationId: null,
            PayloadHash: "non-existent-hash",
            Route: "contact-classified");

        // Act & Assert: Should throw InvalidOperationException for Wolverine retry
        var ex = await Assert.ThrowsAsync<InvalidOperationException>(() =>
            handler.HandleAsync(reference, CancellationToken.None));
        
        Assert.Contains("Document not found", ex.Message);
    }

    [Fact]
    public async Task EventDocumentReferenceHandler_HashMismatch_ThrowsFailClosed()
    {
        // Arrange: Write document with one hash, reference has different hash
        using var scope = _services.CreateScope();
        var documentStore = scope.ServiceProvider.GetRequiredService<IEventDocumentStore>();
        var eventId = Guid.NewGuid();
        var contactId = Guid.NewGuid();
        
        var payload = JsonDocument.Parse($$"""
        {
            "contactId": "{{contactId}}",
            "categoryCode": "TECH",
            "priority": "Normal",
            "subject": "Test",
            "catalogVersion": "1.0.0",
            "problemId": "11111111-1111-1111-1111-111111111111",
            "needsReview": false,
            "confidence": 0.9
        }
        """).RootElement;

        var metadata = new EventDocumentMetadata(
            EventType: CatalogEventTypes.ClassificationOccurred,
            SchemaVersion: 1,
            CorrelationId: contactId,
            CausationId: null,
            StoreAlias: MongoEventDocumentStore.DefaultStoreAlias,
            ContactId: contactId,
            Sequence: 1,
            OccurredAt: DateTime.UtcNow);

        await documentStore.StoreAsync(eventId, metadata, payload, CancellationToken.None);

        // Act: Reference with wrong hash
        var handler = scope.ServiceProvider.GetRequiredService<IEventDocumentReferenceHandler>();
        var reference = new EventDocumentReference(
            EventId: eventId,
            EventType: CatalogEventTypes.ClassificationOccurred,
            SchemaVersion: 1,
            StoreAlias: MongoEventDocumentStore.DefaultStoreAlias,
            CorrelationId: contactId,
            CausationId: null,
            PayloadHash: "wrong-hash", // Mismatch!
            Route: "contact-classified");

        // Assert: Should throw for hash mismatch
        var ex = await Assert.ThrowsAsync<InvalidOperationException>(() =>
            handler.HandleAsync(reference, CancellationToken.None));
        
        Assert.Contains("PayloadHash mismatch", ex.Message);
    }

    [Fact]
    public async Task EventDocumentReferenceHandler_UnknownEventType_ThrowsFailClosed()
    {
        // Arrange
        using var scope = _services.CreateScope();
        var handler = scope.ServiceProvider.GetRequiredService<IEventDocumentReferenceHandler>();
        var eventId = Guid.NewGuid();
        var contactId = Guid.NewGuid();

        var reference = new EventDocumentReference(
            EventId: eventId,
            EventType: "UnknownEventType",
            SchemaVersion: 1,
            StoreAlias: MongoEventDocumentStore.DefaultStoreAlias,
            CorrelationId: contactId,
            CausationId: null,
            PayloadHash: "hash",
            Route: "contact-classified");

        // Act & Assert
        var ex = await Assert.ThrowsAsync<InvalidOperationException>(() =>
            handler.HandleAsync(reference, CancellationToken.None));
        
        Assert.Contains("Unknown event type", ex.Message);
    }

    [Fact]
    public async Task EventDocumentReferenceHandler_UnknownStoreAlias_ThrowsFailClosed()
    {
        // Arrange
        using var scope = _services.CreateScope();
        var handler = scope.ServiceProvider.GetRequiredService<IEventDocumentReferenceHandler>();
        var eventId = Guid.NewGuid();
        var contactId = Guid.NewGuid();

        var reference = new EventDocumentReference(
            EventId: eventId,
            EventType: CatalogEventTypes.ClassificationOccurred,
            SchemaVersion: 1,
            StoreAlias: "unknown-store",
            CorrelationId: contactId,
            CausationId: null,
            PayloadHash: "hash",
            Route: "contact-classified");

        // Act & Assert
        var ex = await Assert.ThrowsAsync<InvalidOperationException>(() =>
            handler.HandleAsync(reference, CancellationToken.None));
        
        Assert.Contains("Unknown store alias", ex.Message);
    }

    [Fact]
    public async Task MongoEventOutbox_ClaimBatch_ReturnsClaimedRecords()
    {
        // Arrange: Insert an outbound event via UpsertInsertOnlyAsync
        using var scope = _services.CreateScope();
        var mongoOutbox = scope.ServiceProvider.GetRequiredService<IMongoEventOutbox>();
        var eventId = Guid.NewGuid();
        var contactId = Guid.NewGuid();
        
        var payload = JsonDocument.Parse($$"""
        {
            "contactId": "{{contactId}}",
            "categoryCode": "TECH",
            "priority": "Normal",
            "subject": "Test dispatch",
            "catalogVersion": "1.0.0",
            "problemId": "11111111-1111-1111-1111-111111111111",
            "needsReview": false,
            "confidence": 0.9
        }
        """).RootElement;

        var outboundEvent = new OutboundEvent(
            EventId: eventId,
            ContactId: contactId,
            Sequence: 1,
            EventType: CatalogEventTypes.DispatchRequested,
            SchemaVersion: 1,
            OccurredAt: DateTime.UtcNow,
            CorrelationId: contactId,
            CausationId: null,
            Payload: payload,
            PayloadHash: ComputeHash(payload));

        var outcome = await mongoOutbox.UpsertInsertOnlyAsync(outboundEvent, CancellationToken.None);
        Assert.Equal(MongoWriteOutcome.Inserted, outcome);

        // Act: Claim the batch
        var owner = $"test-{Guid.NewGuid():N}";
        var batch = await mongoOutbox.ClaimBatchAsync(10, owner, TimeSpan.FromSeconds(30), DateTime.UtcNow, CancellationToken.None);
        
        // Assert
        Assert.Single(batch);
        Assert.Equal(eventId, batch[0].EventId);
        Assert.Equal(contactId, batch[0].ContactId);
        Assert.Equal(CatalogEventTypes.DispatchRequested, batch[0].EventType);
        Assert.Equal(1, batch[0].Attempts);
    }

    [Fact]
    public async Task WolverineEventReferencePublisher_PublishesToOutbox_AtomicallyWithReceipt()
    {
        // This test verifies the publisher enqueues in Wolverine's EF Core outbox
        // We use the pattern from WolverineEfOutboxTransactionTests
        
        using var scope = _services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<CatalogDbContext>();
        var outbox = scope.ServiceProvider.GetRequiredService<IDbContextOutbox>();
        var publisher = scope.ServiceProvider.GetRequiredService<IEventReferencePublisher>();
        
        var eventId = Guid.NewGuid();
        var contactId = Guid.NewGuid();
        
        var reference = new EventDocumentReference(
            EventId: eventId,
            EventType: CatalogEventTypes.DispatchRequested,
            SchemaVersion: 1,
            StoreAlias: MongoEventDocumentStore.DefaultStoreAlias,
            CorrelationId: contactId,
            CausationId: null,
            PayloadHash: "test-hash",
            Route: "contact-classified");

        // Match the explicit EF transaction used by the production dispatcher.
        await using (var transaction = await db.Database.BeginTransactionAsync())
        {
            outbox.Enroll(db);
            await publisher.PublishAsync(reference, CancellationToken.None);
            await db.SaveChangesAsync();

            // Row must be visible inside the caller-owned EF transaction.
            // Do not flush delivery before commit.
            await using (var countCmd = db.Database.GetDbConnection().CreateCommand())
            {
                countCmd.Transaction = transaction.GetDbTransaction();
                countCmd.CommandText =
                    "select count(*) from public.wolverine_outgoing_envelopes";
                var count = (long)(await countCmd.ExecuteScalarAsync())!;
                Assert.True(count == 1L, $"Expected 1 outbox row, got {count}");
            }

            await transaction.RollbackAsync();
        }
        
        // After rollback, no row should exist
        using var scope2 = _services.CreateScope();
        var db2 = scope2.ServiceProvider.GetRequiredService<CatalogDbContext>();
        await using var connection = new Npgsql.NpgsqlConnection(db2.Database.GetConnectionString());
        await using var cmd = new Npgsql.NpgsqlCommand(
            "select count(*) from public.wolverine_outgoing_envelopes",
            connection);
        await connection.OpenAsync();
        var countAfterRollback = (long)(await cmd.ExecuteScalarAsync())!;
        Assert.Equal(0L, countAfterRollback);
    }

    [Fact]
    public async Task CatalogEventHandlers_DispatchRequested_CreatesDispatchAndWorkItem()
    {
        // Arrange: Create contact in PostgreSQL first
        using var scope = _services.CreateScope();
        var contactRepo = scope.ServiceProvider.GetRequiredService<IContactRepository>();
        var contactId = Guid.NewGuid();
        var customerId = Guid.Parse("cccccccc-cccc-cccc-cccc-cccccccccccc"); // Seed customer
        
        var contact = Contact.Create(
            contactId, 
            customerId.ToString(), 
            "test-channel", 
            $"test-message-{contactId:N}", 
            "Test subject", 
            DateTime.UtcNow);
        
        var createResult = await contactRepo.CreateAsync(contact, CancellationToken.None);
        Assert.True(createResult.Created);
        await scope.ServiceProvider.GetRequiredService<IUnitOfWork>().SaveChangesAsync(CancellationToken.None);

        // Write ClassificationOccurred document to MongoDB to simulate prior step
        var documentStore = scope.ServiceProvider.GetRequiredService<IEventDocumentStore>();
        var classEventId = Guid.NewGuid();
        var classPayload = JsonDocument.Parse($$"""
        {
            "contactId": "{{contactId}}",
            "categoryCode": "TECH",
            "priority": "High",
            "subject": "Test subject",
            "catalogVersion": "1.0.0",
            "problemId": "11111111-1111-1111-1111-111111111111",
            "needsReview": false,
            "confidence": 0.95
        }
        """).RootElement;

        var classMetadata = new EventDocumentMetadata(
            EventType: CatalogEventTypes.ClassificationOccurred,
            SchemaVersion: 1,
            CorrelationId: contactId,
            CausationId: null,
            StoreAlias: MongoEventDocumentStore.DefaultStoreAlias,
            ContactId: contactId,
            Sequence: 1,
            OccurredAt: DateTime.UtcNow);
        await documentStore.StoreAsync(classEventId, classMetadata, classPayload, CancellationToken.None);

        // Persist the classification through the real handler before requesting dispatch.
        var classificationHandler = scope.ServiceProvider.GetRequiredService<IEventDocumentReferenceHandler>();
        await classificationHandler.HandleAsync(new EventDocumentReference(
            classEventId, CatalogEventTypes.ClassificationOccurred, 1,
            MongoEventDocumentStore.DefaultStoreAlias, contactId, null,
            ComputeHash(classPayload), "contact-classified"), CancellationToken.None);
        Assert.Equal(ContactStatus.AwaitingDispatch, contact.Status);
        Assert.Equal("TECH", contact.CategoryCode);
        var classifiedVersion = contact.Version;

        // Now test DispatchRequested handling
        var dispatchEventId = Guid.NewGuid();
        var dispatchPayload = JsonDocument.Parse($$"""
        {
            "contactId": "{{contactId}}",
            "departmentId": "11111111-1111-1111-1111-111111111111",
            "expectedContactVersion": {{contact.Version}}
        }
        """).RootElement;

        var dispatchMetadata = new EventDocumentMetadata(
            EventType: CatalogEventTypes.DispatchRequested,
            SchemaVersion: 1,
            CorrelationId: contactId,
            CausationId: classEventId,
            StoreAlias: MongoEventDocumentStore.DefaultStoreAlias,
            ContactId: contactId,
            Sequence: 2,
            OccurredAt: DateTime.UtcNow);
        await documentStore.StoreAsync(dispatchEventId, dispatchMetadata, dispatchPayload, CancellationToken.None);

        // Act: Handle via EventDocumentReferenceHandler
        var handler = scope.ServiceProvider.GetRequiredService<IEventDocumentReferenceHandler>();
        var reference = new EventDocumentReference(
            EventId: dispatchEventId,
            EventType: CatalogEventTypes.DispatchRequested,
            SchemaVersion: 1,
            StoreAlias: MongoEventDocumentStore.DefaultStoreAlias,
            CorrelationId: contactId,
            CausationId: classEventId,
            PayloadHash: ComputeHash(dispatchPayload),
            Route: "contact-classified");

        await handler.HandleAsync(reference, CancellationToken.None);

        // Assert: Dispatch and work item created
        var dispatchRepo = scope.ServiceProvider.GetRequiredService<IDispatchRepository>();
        var dispatches = await dispatchRepo.GetByContactAsync(contactId, CancellationToken.None);
        Assert.NotNull(dispatches);
        Assert.Equal(Guid.Parse("11111111-1111-1111-1111-111111111111"), dispatches.DepartmentId);
        Assert.Equal(classifiedVersion, dispatches.ExpectedContactVersion);

        // Query work items via EF Core directly (ListAsync requires departmentId)
        var db = scope.ServiceProvider.GetRequiredService<CatalogDbContext>();
        var workItems = await db.DepartmentWorkItems
            .Where(w => w.ContactId == contactId)
            .ToListAsync(CancellationToken.None);
        Assert.Single(workItems);
        Assert.Equal(contactId, workItems[0].ContactId);
        Assert.Equal(Guid.Parse("11111111-1111-1111-1111-111111111111"), workItems[0].DepartmentId);

        // Assert: Contact marked as forwarded
        var updatedContact = await contactRepo.GetByIdAsync(contactId, CancellationToken.None);
        Assert.Equal(ContactStatus.Forwarded, updatedContact!.Status);

        // Assert: Consumer receipt recorded
        var receipt = await db.ConsumerReceipts
            .FirstOrDefaultAsync(r => r.ConsumerName == "catalog-handler" && r.EventId == dispatchEventId, CancellationToken.None);
        Assert.NotNull(receipt);
    }

    [Fact]
    public async Task CatalogEventHandlers_ObsoleteCatalogVersion_MovesToReview()
    {
        // Arrange: Contact with current classification
        using var scope = _services.CreateScope();
        var contactRepo = scope.ServiceProvider.GetRequiredService<IContactRepository>();
        var contactId = Guid.NewGuid();
        var customerId = Guid.Parse("cccccccc-cccc-cccc-cccc-cccccccccccc");
        
        var contact = Contact.Create(
            contactId, 
            customerId.ToString(), 
            "test-channel", 
            $"test-message-{contactId:N}", 
            "Test", 
            DateTime.UtcNow);
        await contactRepo.CreateAsync(contact, CancellationToken.None);
        await scope.ServiceProvider.GetRequiredService<IUnitOfWork>().SaveChangesAsync(CancellationToken.None);

        // Write ClassificationOccurred with OLD catalog version
        var documentStore = scope.ServiceProvider.GetRequiredService<IEventDocumentStore>();
        var eventId = Guid.NewGuid();
        var payload = JsonDocument.Parse($$"""
        {
            "contactId": "{{contactId}}",
            "categoryCode": "TECH",
            "priority": "Normal",
            "subject": "Test",
            "catalogVersion": "v999",
            "problemId": "11111111-1111-1111-1111-111111111111",
            "needsReview": false,
            "confidence": 0.95
        }
        """).RootElement;

        var metadata = new EventDocumentMetadata(
            EventType: CatalogEventTypes.ClassificationOccurred,
            SchemaVersion: 1,
            CorrelationId: contactId,
            CausationId: null,
            StoreAlias: MongoEventDocumentStore.DefaultStoreAlias,
            ContactId: contactId,
            Sequence: 1,
            OccurredAt: DateTime.UtcNow);
        await documentStore.StoreAsync(eventId, metadata, payload, CancellationToken.None);

        // Act
        var handler = scope.ServiceProvider.GetRequiredService<IEventDocumentReferenceHandler>();
        var reference = new EventDocumentReference(
            EventId: eventId,
            EventType: CatalogEventTypes.ClassificationOccurred,
            SchemaVersion: 1,
            StoreAlias: MongoEventDocumentStore.DefaultStoreAlias,
            CorrelationId: contactId,
            CausationId: null,
            PayloadHash: ComputeHash(payload),
            Route: "contact-classified");

        await handler.HandleAsync(reference, CancellationToken.None);

        // Assert: Contact moved to PendingReview (not classified)
        var updated = await contactRepo.GetByIdAsync(contactId, CancellationToken.None);
        Assert.Equal(ContactStatus.PendingReview, updated!.Status);
    }

    [Fact]
    public async Task CatalogEventHandlers_VersionMismatchOnDispatch_ThrowsConcurrency()
    {
        // Arrange
        using var scope = _services.CreateScope();
        var contactRepo = scope.ServiceProvider.GetRequiredService<IContactRepository>();
        var contactId = Guid.NewGuid();
        var customerId = Guid.Parse("cccccccc-cccc-cccc-cccc-cccccccccccc");
        
        var contact = Contact.Create(
            contactId, 
            customerId.ToString(), 
            "test-channel", 
            $"test-message-{contactId:N}", 
            "Test", 
            DateTime.UtcNow);
        await contactRepo.CreateAsync(contact, CancellationToken.None);
        await scope.ServiceProvider.GetRequiredService<IUnitOfWork>().SaveChangesAsync(CancellationToken.None);

        var documentStore = scope.ServiceProvider.GetRequiredService<IEventDocumentStore>();
        var eventId = Guid.NewGuid();
        var payload = JsonDocument.Parse($$"""
        {
            "contactId": "{{contactId}}",
            "departmentId": "11111111-1111-1111-1111-111111111111",
            "expectedContactVersion": 999
        }
        """).RootElement;

        var metadata = new EventDocumentMetadata(
            EventType: CatalogEventTypes.DispatchRequested,
            SchemaVersion: 1,
            CorrelationId: contactId,
            CausationId: null,
            StoreAlias: MongoEventDocumentStore.DefaultStoreAlias,
            ContactId: contactId,
            Sequence: 1,
            OccurredAt: DateTime.UtcNow);
        await documentStore.StoreAsync(eventId, metadata, payload, CancellationToken.None);

        // Act & Assert
        var handler = scope.ServiceProvider.GetRequiredService<IEventDocumentReferenceHandler>();
        var reference = new EventDocumentReference(
            EventId: eventId,
            EventType: CatalogEventTypes.DispatchRequested,
            SchemaVersion: 1,
            StoreAlias: MongoEventDocumentStore.DefaultStoreAlias,
            CorrelationId: contactId,
            CausationId: null,
            PayloadHash: ComputeHash(payload),
            Route: "contact-classified");

        var ex = await Assert.ThrowsAsync<InvalidOperationException>(() =>
            handler.HandleAsync(reference, CancellationToken.None));
        
        Assert.Contains("version mismatch", ex.Message, StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public async Task MongoEventOutbox_HashConflictOnUpsert_ReturnsConflict()
    {
        // Arrange
        using var scope = _services.CreateScope();
        var mongoOutbox = scope.ServiceProvider.GetRequiredService<IMongoEventOutbox>();
        var eventId = Guid.NewGuid();
        var contactId = Guid.NewGuid();
        
        var payload1 = JsonDocument.Parse($$"""
        {
            "contactId": "{{contactId}}",
            "data": "version1"
        }
        """).RootElement;

        var payload2 = JsonDocument.Parse($$"""
        {
            "contactId": "{{contactId}}",
            "data": "version2"
        }
        """).RootElement;

        var outboundEvent1 = new OutboundEvent(
            EventId: eventId,
            ContactId: contactId,
            Sequence: 1,
            EventType: CatalogEventTypes.ClassificationOccurred,
            SchemaVersion: 1,
            OccurredAt: DateTime.UtcNow,
            CorrelationId: contactId,
            CausationId: null,
            Payload: payload1,
            PayloadHash: ComputeHash(payload1));

        var outboundEvent2 = new OutboundEvent(
            EventId: eventId,
            ContactId: contactId,
            Sequence: 1,
            EventType: CatalogEventTypes.ClassificationOccurred,
            SchemaVersion: 1,
            OccurredAt: DateTime.UtcNow,
            CorrelationId: contactId,
            CausationId: null,
            Payload: payload2,
            PayloadHash: ComputeHash(payload2));

        // Act: First insert succeeds
        var outcome1 = await mongoOutbox.UpsertInsertOnlyAsync(outboundEvent1, CancellationToken.None);
        Assert.Equal(MongoWriteOutcome.Inserted, outcome1);

        // Second insert with different hash fails
        var outcome2 = await mongoOutbox.UpsertInsertOnlyAsync(outboundEvent2, CancellationToken.None);
        Assert.Equal(MongoWriteOutcome.HashConflict, outcome2);
    }

    [Fact]
    public async Task MongoEventOutbox_IdempotentUpsertSameHash_ReturnsAlreadyPresent()
    {
        // Arrange
        using var scope = _services.CreateScope();
        var mongoOutbox = scope.ServiceProvider.GetRequiredService<IMongoEventOutbox>();
        var eventId = Guid.NewGuid();
        var contactId = Guid.NewGuid();
        
        var payload = JsonDocument.Parse($$"""
        {
            "contactId": "{{contactId}}",
            "data": "test"
        }
        """).RootElement;

        var outboundEvent = new OutboundEvent(
            EventId: eventId,
            ContactId: contactId,
            Sequence: 1,
            EventType: CatalogEventTypes.ClassificationOccurred,
            SchemaVersion: 1,
            OccurredAt: DateTime.UtcNow,
            CorrelationId: contactId,
            CausationId: null,
            Payload: payload,
            PayloadHash: ComputeHash(payload));

        // Act: First insert
        var outcome1 = await mongoOutbox.UpsertInsertOnlyAsync(outboundEvent, CancellationToken.None);
        Assert.Equal(MongoWriteOutcome.Inserted, outcome1);

        // Second insert with same hash
        var outcome2 = await mongoOutbox.UpsertInsertOnlyAsync(outboundEvent, CancellationToken.None);
        Assert.Equal(MongoWriteOutcome.AlreadyPresent, outcome2);
    }

    [Fact]
    public async Task EventDocumentReferenceHandler_RollbackOnFailure_NoConsumerReceipt()
    {
        // Arrange: Write document that will cause validation failure
        using var scope = _services.CreateScope();
        var documentStore = scope.ServiceProvider.GetRequiredService<IEventDocumentStore>();
        var eventId = Guid.NewGuid();
        var contactId = Guid.NewGuid();
        
        var db = scope.ServiceProvider.GetRequiredService<CatalogDbContext>();
        var contactRepo = scope.ServiceProvider.GetRequiredService<IContactRepository>();
        var original = Contact.Create(contactId, "cust-test", "email", $"rollback-{contactId:N}",
            "Rollback test", DateTime.UtcNow);
        Assert.True((await contactRepo.CreateAsync(original, CancellationToken.None)).Created);
        await db.SaveChangesAsync();
        var originalVersion = original.Version;

        // Fail while saving the receipt in the same transaction as the business effects.
        // The trigger is restricted to this event and exists only in the owned test database.
        var triggerName = $"fail_receipt_{eventId:N}";
        await db.Database.ExecuteSqlRawAsync($"""
            CREATE FUNCTION {triggerName}() RETURNS trigger LANGUAGE plpgsql AS $body$
            BEGIN
                RAISE EXCEPTION 'injected receipt commit failure';
            END;
            $body$;
            CREATE CONSTRAINT TRIGGER {triggerName}
            AFTER INSERT ON consumer_receipts DEFERRABLE INITIALLY IMMEDIATE
            FOR EACH ROW WHEN (NEW.event_id = '{eventId}')
            EXECUTE FUNCTION {triggerName}();
            """);

        // A valid classification would succeed without the injected commit failure.
        var payload = JsonDocument.Parse($$"""
        {
            "contactId": "{{contactId}}",
            "categoryCode": "TECH",
            "priority": "Normal",
            "subject": "Test",
            "catalogVersion": "1.0.0",
            "problemId": "11111111-1111-1111-1111-111111111111",
            "needsReview": false,
            "confidence": 0.95
        }
        """).RootElement;

        var metadata = new EventDocumentMetadata(
            EventType: CatalogEventTypes.ClassificationOccurred,
            SchemaVersion: 1,
            CorrelationId: contactId,
            CausationId: null,
            StoreAlias: MongoEventDocumentStore.DefaultStoreAlias,
            ContactId: contactId,
            Sequence: 1,
            OccurredAt: DateTime.UtcNow);
        await documentStore.StoreAsync(eventId, metadata, payload, CancellationToken.None);

        // Act: the receipt constraint fails SaveChanges and the handler rolls back.
        var handler = scope.ServiceProvider.GetRequiredService<IEventDocumentReferenceHandler>();
        var reference = new EventDocumentReference(
            EventId: eventId,
            EventType: CatalogEventTypes.ClassificationOccurred,
            SchemaVersion: 1,
            StoreAlias: MongoEventDocumentStore.DefaultStoreAlias,
            CorrelationId: contactId,
            CausationId: null,
            PayloadHash: ComputeHash(payload),
            Route: "contact-classified");

        try
        {
            var ex = await Assert.ThrowsAsync<DbUpdateException>(() =>
                handler.HandleAsync(reference, CancellationToken.None));
            var databaseError = Assert.IsType<Npgsql.PostgresException>(ex.InnerException);
            Assert.Equal("P0001", databaseError.SqlState);
            Assert.Contains("injected receipt commit failure", databaseError.MessageText);

            // Use a fresh context: tracked state must not mask the persisted rollback.
            using var verification = _services.CreateScope();
            var persisted = verification.ServiceProvider.GetRequiredService<CatalogDbContext>();
            var contact = await persisted.Contacts.AsNoTracking().SingleAsync(c => c.Id == contactId);
            Assert.Equal(ContactStatus.Received, contact.Status);
            Assert.Equal(originalVersion, contact.Version);
            Assert.Null(contact.CategoryCode);
            Assert.False(await persisted.ConsumerReceipts.AnyAsync(r => r.EventId == eventId));
        }
        finally
        {
            using var cleanup = _services.CreateScope();
            await cleanup.ServiceProvider.GetRequiredService<CatalogDbContext>().Database.ExecuteSqlRawAsync(
                $"DROP TRIGGER {triggerName} ON consumer_receipts; DROP FUNCTION {triggerName}();");
        }
    }

    private static async Task EnsureCatalogPublishedAsync(IServiceScope scope)
    {
        var admin = scope.ServiceProvider.GetRequiredService<ICatalogAdministrationPort>();
        var db = scope.ServiceProvider.GetRequiredService<CatalogDbContext>();
        if ((await db.CatalogPublications.Select(p => p.RevisionId).FirstOrDefaultAsync()) is not null)
            return;

        var problemId = Guid.Parse("11111111-1111-1111-1111-111111111111");
        var departmentId = Guid.Parse("11111111-1111-1111-1111-111111111111");
        var problem = new ProblemContent(problemId, "TECH", "Test problem", null,
            [], [], [], [], [], [], true, 0);
        var content = new CatalogRevisionContent(
            [new CategoryContent("TECH", "Technical", null, departmentId, true, [problemId])],
            [problem]);

        var revision = await admin.CreateDraftRevisionAsync("1.0.0", "test", "test");
        await admin.UpdateDraftRevisionAsync(revision.Id, content, "test");
        await admin.PublishRevisionAsync(revision.Id, "test", "test");
    }

    private static string ComputeHash(JsonElement payload)
        => EventDocumentHashing.Compute(payload);
}