using LozefMessageCatalogService.Core.Domain.Common;
using LozefMessageCatalogService.Core.Domain.Contacts;
using LozefMessageCatalogService.Core.Domain.Classification;
using LozefMessageCatalogService.Core.Domain.Departments;
using LozefMessageCatalogService.Core.Domain.Events;

namespace LozefMessageCatalogService.UnitTests.Common;

/// <summary>
/// Fluent builders for creating test domain objects.
/// </summary>
public static class TestDataBuilder
{
    public static ContactBuilder AContact() => new();
    public static DepartmentBuilder ADepartment() => new();
    public static CategoryBuilder ACategory() => new();
    public static DispatchBuilder ADispatch() => new();
    public static ProcessingOperationBuilder AProcessingOperation() => new();
    public static ReviewBuilder AReview() => new();
    public static RecoveryRequestBuilder ARecoveryRequest() => new();
    public static CatalogEventBuilder ACatalogEvent() => new();

    public sealed class ContactBuilder
    {
        private string _customerId = "cust-123";
        private string _channel = "email";
        private string _sourceMessageId = "msg-001";
        private string _content = "Test message content";
        private ContactStatus _status = ContactStatus.Received;
        private ulong _version = 1;
        private Guid _id = Guid.NewGuid();
        private DateTime _receivedAt = DateTime.UtcNow;
        private string? _categoryCode;
        private Priority? _priority;
        private string? _subject;
        private string? _classificationSource;
        private DateTime? _classifiedAt;
        private Guid? _departmentId;
        private string? _failureCode;

        public ContactBuilder WithCustomerId(string customerId) { _customerId = customerId; return this; }
        public ContactBuilder WithChannel(string channel) { _channel = channel; return this; }
        public ContactBuilder WithSourceMessageId(string sourceMessageId) { _sourceMessageId = sourceMessageId; return this; }
        public ContactBuilder WithContent(string content) { _content = content; return this; }
        public ContactBuilder WithStatus(ContactStatus status) { _status = status; return this; }
        public ContactBuilder WithVersion(ulong version) { _version = version; return this; }
        public ContactBuilder WithId(Guid id) { _id = id; return this; }
        public ContactBuilder WithReceivedAt(DateTime receivedAt) { _receivedAt = receivedAt; return this; }
        public ContactBuilder WithClassification(string categoryCode, Priority priority, string subject, string source, DateTime? classifiedAt = null)
        {
            _categoryCode = categoryCode;
            _priority = priority;
            _subject = subject;
            _classificationSource = source;
            _classifiedAt = classifiedAt ?? DateTime.UtcNow;
            return this;
        }
        public ContactBuilder WithDepartment(Guid departmentId) { _departmentId = departmentId; return this; }
        public ContactBuilder WithFailureCode(string failureCode) { _failureCode = failureCode; return this; }

        public Contact Build()
        {
            var contact = Contact.Create(_id, _customerId, _channel, _sourceMessageId, _content, _receivedAt);

            // Apply classification if provided
            if (_categoryCode is not null && _priority.HasValue && _subject is not null)
            {
                contact.ApplyClassification(
                    _categoryCode,
                    _priority.Value,
                    _subject,
                    _classificationSource ?? "automatic",
                    _departmentId ?? Guid.NewGuid(),
                    _classifiedAt ?? DateTime.UtcNow);
            }

            if (_failureCode is not null)
            {
                contact.MarkFailed();
            }

            // Force status if needed (for testing specific states)
            if (_status != ContactStatus.Received)
            {
                var statusField = typeof(Contact).GetField("<Status>k__BackingField",
                    System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Instance);
                statusField?.SetValue(contact, _status);
            }

            // Force version if needed
            if (_version != 1)
            {
                var versionField = typeof(Entity).GetField("<Version>k__BackingField",
                    System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Instance);
                versionField?.SetValue(contact, _version);
            }

            return contact;
        }
    }

    public sealed class DepartmentBuilder
    {
        private string _code = "SUP";
        private string _name = "Support";
        private bool _active = true;
        private Guid _id = Guid.NewGuid();

        public DepartmentBuilder WithCode(string code) { _code = code; return this; }
        public DepartmentBuilder WithName(string name) { _name = name; return this; }
        public DepartmentBuilder WithActive(bool active) { _active = active; return this; }
        public DepartmentBuilder WithId(Guid id) { _id = id; return this; }

        public Department Build()
        {
            var dept = Department.Create(_id, _code, _name);
            if (!_active) dept.Deactivate();
            return dept;
        }
    }

    public sealed class CategoryBuilder
    {
        private string _code = "TECH";
        private string _name = "Technical Support";
        private string? _description = "Technical support issues";
        private Guid _departmentId = Guid.NewGuid();
        private bool _enabled = true;

        public CategoryBuilder WithCode(string code) { _code = code; return this; }
        public CategoryBuilder WithName(string name) { _name = name; return this; }
        public CategoryBuilder WithDescription(string? description) { _description = description; return this; }
        public CategoryBuilder WithDepartmentId(Guid departmentId) { _departmentId = departmentId; return this; }
        public CategoryBuilder WithEnabled(bool enabled) { _enabled = enabled; return this; }

        public Category Build() => Category.Create(_code, _name, _description, _departmentId, _enabled);
    }

    public sealed class DispatchBuilder
    {
        private Guid _contactId = Guid.NewGuid();
        private Guid _departmentId = Guid.NewGuid();
        private ulong _contactVersion = 1;
        private Guid _id = Guid.NewGuid();

        public DispatchBuilder WithContactId(Guid contactId) { _contactId = contactId; return this; }
        public DispatchBuilder WithDepartmentId(Guid departmentId) { _departmentId = departmentId; return this; }
        public DispatchBuilder WithContactVersion(ulong version) { _contactVersion = version; return this; }
        public DispatchBuilder WithId(Guid id) { _id = id; return this; }

        public Dispatch Build() => Dispatch.Create(_id, _contactId, _departmentId, _contactVersion);
    }

    public sealed class ProcessingOperationBuilder
    {
        private Guid _contactId = Guid.NewGuid();
        private ProcessingStage _stage = ProcessingStage.Classify;
        private int _generation = 1;
        private string _policyVersion = "1.0";
        private DateTime _createdAt = DateTime.UtcNow;
        private Guid _id = Guid.NewGuid();
        private ProcessingStatus _status = ProcessingStatus.Pending;
        private int _attemptCount = 0;
        private DateTime? _nextAttemptAt;
        private string? _lastErrorCode;
        private string? _sanitizedReason;

        public ProcessingOperationBuilder WithContactId(Guid contactId) { _contactId = contactId; return this; }
        public ProcessingOperationBuilder WithStage(ProcessingStage stage) { _stage = stage; return this; }
        public ProcessingOperationBuilder WithGeneration(int generation) { _generation = generation; return this; }
        public ProcessingOperationBuilder WithPolicyVersion(string version) { _policyVersion = version; return this; }
        public ProcessingOperationBuilder WithCreatedAt(DateTime createdAt) { _createdAt = createdAt; return this; }
        public ProcessingOperationBuilder WithId(Guid id) { _id = id; return this; }
        public ProcessingOperationBuilder WithStatus(ProcessingStatus status) { _status = status; return this; }
        public ProcessingOperationBuilder WithAttemptCount(int count) { _attemptCount = count; return this; }
        public ProcessingOperationBuilder WithNextAttemptAt(DateTime? nextAttemptAt) { _nextAttemptAt = nextAttemptAt; return this; }
        public ProcessingOperationBuilder WithLastError(string errorCode, string? reason = null) { _lastErrorCode = errorCode; _sanitizedReason = reason; return this; }

        public ProcessingOperation Build()
        {
            var op = ProcessingOperation.Create(_id, _contactId, _stage, _generation, _policyVersion, _createdAt);

            var type = typeof(ProcessingOperation);
            if (_status != ProcessingStatus.Pending)
                type.GetField("<Status>k__BackingField", System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Instance)?.SetValue(op, _status);
            if (_attemptCount > 0)
                type.GetField("<AttemptCount>k__BackingField", System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Instance)?.SetValue(op, _attemptCount);
            if (_nextAttemptAt.HasValue)
                type.GetField("<NextAttemptAt>k__BackingField", System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Instance)?.SetValue(op, _nextAttemptAt);
            if (_lastErrorCode is not null)
                type.GetField("<LastErrorCode>k__BackingField", System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Instance)?.SetValue(op, _lastErrorCode);
            if (_sanitizedReason is not null)
                type.GetField("<SanitizedReason>k__BackingField", System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Instance)?.SetValue(op, _sanitizedReason);

            return op;
        }
    }

    public sealed class ReviewBuilder
    {
        private Guid _contactId = Guid.NewGuid();
        private Guid _operationId = Guid.NewGuid();
        private string _actorId = "reviewer-123";
        private string _justification = "Customer needs technical assistance";
        private string? _oldCategoryCode = "OLD";
        private Priority? _oldPriority = Priority.Normal;
        private string? _oldSubject = "Old Subject";
        private string _newCategoryCode = "TECH";
        private Priority _newPriority = Priority.Normal;
        private string _newSubject = "Technical Issue";
        private string _requestHash = "hash123";
        private DateTime _createdAt = DateTime.UtcNow;
        private Guid _id = Guid.NewGuid();

        public ReviewBuilder WithContactId(Guid contactId) { _contactId = contactId; return this; }
        public ReviewBuilder WithOperationId(Guid operationId) { _operationId = operationId; return this; }
        public ReviewBuilder WithActorId(string actorId) { _actorId = actorId; return this; }
        public ReviewBuilder WithJustification(string justification) { _justification = justification; return this; }
        public ReviewBuilder WithOldCategoryCode(string? code) { _oldCategoryCode = code; return this; }
        public ReviewBuilder WithOldPriority(Priority? priority) { _oldPriority = priority; return this; }
        public ReviewBuilder WithOldSubject(string? subject) { _oldSubject = subject; return this; }
        public ReviewBuilder WithNewCategoryCode(string code) { _newCategoryCode = code; return this; }
        public ReviewBuilder WithNewPriority(Priority priority) { _newPriority = priority; return this; }
        public ReviewBuilder WithNewSubject(string subject) { _newSubject = subject; return this; }
        public ReviewBuilder WithRequestHash(string hash) { _requestHash = hash; return this; }
        public ReviewBuilder WithCreatedAt(DateTime createdAt) { _createdAt = createdAt; return this; }
        public ReviewBuilder WithId(Guid id) { _id = id; return this; }

        public Review Build() => Review.Create(
            _id, _contactId, _actorId, _justification,
            _oldCategoryCode, _oldPriority, _oldSubject,
            _newCategoryCode, _newPriority, _newSubject,
            _operationId, _requestHash, _createdAt);
    }

    public sealed class RecoveryRequestBuilder
    {
        private Guid _contactId = Guid.NewGuid();
        private Guid _operationId = Guid.NewGuid();
        private string _actorId = "operator-123";
        private string _justification = "Retry after fixing root cause";
        private ulong _expectedVersion = 1;
        private int _generation = 1;
        private DateTime _createdAt = DateTime.UtcNow;

        public RecoveryRequestBuilder WithContactId(Guid contactId) { _contactId = contactId; return this; }
        public RecoveryRequestBuilder WithOperationId(Guid operationId) { _operationId = operationId; return this; }
        public RecoveryRequestBuilder WithActorId(string actorId) { _actorId = actorId; return this; }
        public RecoveryRequestBuilder WithJustification(string justification) { _justification = justification; return this; }
        public RecoveryRequestBuilder WithExpectedVersion(ulong version) { _expectedVersion = version; return this; }
        public RecoveryRequestBuilder WithGeneration(int generation) { _generation = generation; return this; }
        public RecoveryRequestBuilder WithCreatedAt(DateTime createdAt) { _createdAt = createdAt; return this; }

        public RecoveryRequest Build() => RecoveryRequest.Create(
            _operationId, _contactId, _actorId, _justification,
            _expectedVersion, _generation, _createdAt);
    }

    public sealed class CatalogEventBuilder
    {
        private Guid _eventId = Guid.NewGuid();
        private Guid _contactId = Guid.NewGuid();
        private ulong _sequence = 1;
        private string _eventType = "ContactReceived";
        private DateTime _occurredAt = DateTime.UtcNow;
        private object _payload = new { };
        private Guid _correlationId;
        private Guid? _causationId;

        public CatalogEventBuilder WithEventId(Guid eventId) { _eventId = eventId; return this; }
        public CatalogEventBuilder WithContactId(Guid contactId) { _contactId = contactId; return this; }
        public CatalogEventBuilder WithSequence(ulong sequence) { _sequence = sequence; return this; }
        public CatalogEventBuilder WithType(string type) { _eventType = type; return this; }
        public CatalogEventBuilder WithOccurredAt(DateTime occurredAt) { _occurredAt = occurredAt; return this; }
        public CatalogEventBuilder WithPayload(object payload) { _payload = payload; return this; }
        public CatalogEventBuilder WithCorrelationId(Guid correlationId) { _correlationId = correlationId; return this; }
        public CatalogEventBuilder WithCausationId(Guid? causationId) { _causationId = causationId; return this; }

        public CatalogEvent Build()
        {
            return new LozefMessageCatalogService.Core.Domain.Events.CatalogEventBuilder()
                .WithEventId(_eventId)
                .ForContact(_contactId)
                .WithSequence(_sequence)
                .OfType(_eventType)
                .OccurredAt(_occurredAt)
                .WithCorrelation(_correlationId == Guid.Empty ? _contactId : _correlationId)
                .WithCausation(_causationId)
                .WithPayload(_payload)
                .Build();
        }
    }
}