using FluentAssertions;
using LozefMessageCatalogService.Core.Application.Errors;
using LozefMessageCatalogService.Core.Application.Policies;
using LozefMessageCatalogService.Core.Application.Ports;
using LozefMessageCatalogService.Core.Application.UseCases;
using LozefMessageCatalogService.Core.Domain.Common;
using LozefMessageCatalogService.Core.Domain.Contacts;
using LozefMessageCatalogService.Core.Domain.Departments;
using LozefMessageCatalogService.Core.Domain.Events;
using LozefMessageCatalogService.UnitTests.Common;
using Moq;
using Xunit;

namespace LozefMessageCatalogService.UnitTests.Application;

public class ClassifyContactTests
{
    private static readonly Guid TechDepartmentId = Guid.Parse("11111111-1111-1111-1111-111111111111");

    // Helper to create v2-shaped classification results for positive-path tests.
    private static ClassificationResult V2(
        string categoryCode = "TECH",
        Priority priority = Priority.Normal,
        string subject = "Assunto") =>
        new(false, categoryCode, priority, subject, null,
            ReasonCode: "classified", Confidence: 0.9, ProblemId: Guid.NewGuid(), "1.0.0");

    private readonly Mock<IContactRepository> _contacts;
    private readonly Mock<IDepartmentRepository> _departments;
    private readonly Mock<IDispatchRepository> _dispatches;
    private readonly Mock<IProcessingOperationRepository> _operations;
    private readonly Mock<IEventHandoffStore> _handoffs;
    private readonly Mock<IOperationalOccurrenceStore> _occurrences;
    private readonly Mock<IMessageClassifier> _classifier;
    private readonly Mock<IUnitOfWork> _unitOfWork;
    private readonly TestClock _clock;
    private readonly ClassifyContact _sut;

    public ClassifyContactTests()
    {
        _contacts = new Mock<IContactRepository>();
        _departments = new Mock<IDepartmentRepository>();
        _dispatches = new Mock<IDispatchRepository>();
        _operations = new Mock<IProcessingOperationRepository>();
        _handoffs = new Mock<IEventHandoffStore>();
        _occurrences = new Mock<IOperationalOccurrenceStore>();
        _classifier = new Mock<IMessageClassifier>();
        _unitOfWork = new Mock<IUnitOfWork>();
        _clock = new TestClock(new DateTime(2026, 11, 24, 12, 0, 0, DateTimeKind.Utc));

        _sut = new ClassifyContact(
            _contacts.Object, _departments.Object, _dispatches.Object, _operations.Object,
            _handoffs.Object, _occurrences.Object, _classifier.Object, new AutomaticClassificationPolicy(),
            _unitOfWork.Object, _clock);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task Structured_analysis_is_persisted_even_when_review_has_no_proposal(bool noProposal)
    {
        var contact = ReceivedContact();
        var operation = RunningOperation(out var owner, out var token, out var version);
        var result = noProposal ? ClassificationResult.Review("insufficient_context") : V2();
        ArrangeSuccessfulClassification(contact, operation, owner, token, version, result);
        await _sut.ExecuteAsync(contact.Id, 1, owner, token, version, default);
        System.Text.Json.JsonSerializer.Deserialize<ClassificationResult>(contact.AiAnalysisJson!).Should().Be(result);
    }

    private static Contact ReceivedContact() => TestDataBuilder.AContact().Build();

    private static ProcessingOperation RunningOperation(out string leaseOwner, out long fencingToken, out ulong operationVersion)
    {
        var op = TestDataBuilder.AProcessingOperation().Build();
        leaseOwner = "worker-1";
        fencingToken = op.Claim(leaseOwner, DateTime.UtcNow.AddSeconds(30), DateTime.UtcNow, TimeSpan.FromSeconds(120));
        operationVersion = op.Version;
        return op;
    }

    private static Category TechCategory() => TestDataBuilder
        .ACategory()
        .WithCode("TECH")
        .WithName("Technical Support")
        .WithDepartmentId(TechDepartmentId)
        .WithEnabled(true)
        .Build();

    private static Department SupportDepartment() => TestDataBuilder
        .ADepartment()
        .WithId(TechDepartmentId)
        .WithCode("SUP")
        .WithName("Support")
        .WithActive(true)
        .Build();

    private void ArrangeSuccessfulClassification(
        Contact contact,
        ProcessingOperation operation,
        string leaseOwner,
        long fencingToken,
        ulong operationVersion,
        ClassificationResult result)
    {
        _contacts.Setup(c => c.GetByIdAsync(contact.Id, It.IsAny<CancellationToken>()))
            .ReturnsAsync(contact);

        _operations.Setup(o => o.GetByGenerationAsync(
                contact.Id, ProcessingStage.Classify, 1, It.IsAny<CancellationToken>()))
            .ReturnsAsync(operation);

        _departments.Setup(d => d.GetEnabledCategoriesAsync(It.IsAny<CancellationToken>()))
            .ReturnsAsync(new List<Category> { TechCategory() });

        _departments.Setup(d => d.GetByIdAsync(TechDepartmentId, It.IsAny<CancellationToken>()))
            .ReturnsAsync(SupportDepartment());

        _classifier.Setup(c => c.ClassifyAsync(contact, It.IsAny<IReadOnlyCollection<string>>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync(result);

        _contacts.Setup(c => c.NextSequenceAsync(contact.Id, It.IsAny<CancellationToken>()))
            .ReturnsAsync(1UL);
        _contacts.Setup(c => c.TryUpdateAsync(contact, contact.Version, It.IsAny<CancellationToken>()))
            .ReturnsAsync(true);
        _dispatches.Setup(d => d.AddAsync(It.IsAny<Dispatch>(), It.IsAny<CancellationToken>()))
            .Returns(Task.CompletedTask);
        _operations.Setup(o => o.TryUpdateAsync(operation, operationVersion, It.IsAny<CancellationToken>()))
            .ReturnsAsync(true);

        _unitOfWork.Setup(u => u.BeginTransactionAsync(It.IsAny<CancellationToken>()))
            .Returns(Task.CompletedTask);
        _unitOfWork.Setup(u => u.CommitAsync(It.IsAny<CancellationToken>()))
            .Returns(Task.CompletedTask);
        _unitOfWork.Setup(u => u.RollbackAsync(It.IsAny<CancellationToken>()))
            .Returns(Task.CompletedTask);

        _handoffs.Setup(h => h.CreatePendingAsync(It.IsAny<OutboundEvent>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync(Guid.NewGuid());
    }

    [Fact]
    public async Task ExecuteAsync_AutomaticRoute_ShouldApplyClassificationWithTrimmedSubjectAndPreservePriority()
    {
        // Arrange
        var contact = ReceivedContact();
        var operation = RunningOperation(out var leaseOwner, out var fencingToken, out var operationVersion);
        var subject = "  Technical Issue  ";
        var result = V2(priority: Priority.High, subject: subject);

        ArrangeSuccessfulClassification(contact, operation, leaseOwner, fencingToken, operationVersion, result);

        // Act
        await _sut.ExecuteAsync(contact.Id, 1, leaseOwner, fencingToken, operationVersion, CancellationToken.None);

        // Assert - subject trimmed and priority preserved from the AI result
        contact.CategoryCode.Should().Be("TECH");
        contact.Priority.Should().Be(Priority.High);
        contact.Subject.Should().Be("Technical Issue");
        contact.Status.Should().Be(ContactStatus.AwaitingDispatch);
        contact.ClassifiedAt.Should().Be(_clock.UtcNow);

        // Dispatch created for the enabled category's single active department
        _dispatches.Verify(d => d.AddAsync(
            It.Is<Dispatch>(d => d.ContactId == contact.Id && d.DepartmentId == TechDepartmentId),
            It.IsAny<CancellationToken>()), Times.Once);

        // Two contiguous, collision-free sequences: classification then dispatch
        var handoffCalls = _handoffs.Invocations
            .Select(i => (OutboundEvent)i.Arguments[0])
            .ToList();
        handoffCalls.Should().HaveCount(2);
        handoffCalls[0].Sequence.Should().Be(1UL);
        handoffCalls[0].EventType.Should().Be(CatalogEventTypes.ClassificationOccurred);
        handoffCalls[1].Sequence.Should().Be(2UL);
        handoffCalls[1].EventType.Should().Be(CatalogEventTypes.DispatchRequested);

        // Fenced operation completed with the exact token/version handed to the worker
        _operations.Verify(o => o.TryUpdateAsync(operation, operationVersion, It.IsAny<CancellationToken>()), Times.Once);
        _unitOfWork.Verify(u => u.CommitAsync(It.IsAny<CancellationToken>()), Times.Once);
    }

    [Theory]
    [InlineData(Priority.Low)]
    [InlineData(Priority.Normal)]
    [InlineData(Priority.High)]
    [InlineData(Priority.Urgent)]
    public async Task ExecuteAsync_ShouldPreserveEveryDeclaredPriority(Priority priority)
    {
        // Arrange
        var contact = ReceivedContact();
        var operation = RunningOperation(out var leaseOwner, out var fencingToken, out var operationVersion);
        var result = V2(priority: priority);

        ArrangeSuccessfulClassification(contact, operation, leaseOwner, fencingToken, operationVersion, result);

        // Act
        await _sut.ExecuteAsync(contact.Id, 1, leaseOwner, fencingToken, operationVersion, CancellationToken.None);

        // Assert
        contact.Priority.Should().Be(priority);
        contact.Status.Should().Be(ContactStatus.AwaitingDispatch);
    }

    [Fact]
    public async Task ExecuteAsync_InconclusiveClassification_ShouldMoveToPendingReviewWithoutDispatch()
    {
        // Arrange
        var contact = ReceivedContact();
        var operation = RunningOperation(out var leaseOwner, out var fencingToken, out var operationVersion);
        var result = ClassificationResult.Review("categoria ambigua para o atendente");

        ArrangeSuccessfulClassification(contact, operation, leaseOwner, fencingToken, operationVersion, result);

        // Act
        await _sut.ExecuteAsync(contact.Id, 1, leaseOwner, fencingToken, operationVersion, CancellationToken.None);

        // Assert
        contact.Status.Should().Be(ContactStatus.PendingReview);
        contact.CategoryCode.Should().BeNull();

        _dispatches.Verify(d => d.AddAsync(It.IsAny<Dispatch>(), It.IsAny<CancellationToken>()), Times.Never);
        _handoffs.Verify(h => h.CreatePendingAsync(
            It.Is<OutboundEvent>(e => e.EventType == CatalogEventTypes.ManualReviewRequested && e.Sequence == 1UL),
            It.IsAny<CancellationToken>()), Times.Once);

        _operations.Verify(o => o.TryUpdateAsync(operation, operationVersion, It.IsAny<CancellationToken>()), Times.Once);
        _unitOfWork.Verify(u => u.CommitAsync(It.IsAny<CancellationToken>()), Times.Once);
    }

    [Fact]
    public async Task ExecuteAsync_AiRunsOutsideTransaction()
    {
        // Arrange
        var contact = ReceivedContact();
        var operation = RunningOperation(out var leaseOwner, out var fencingToken, out var operationVersion);
        var order = new List<string>();

        _contacts.Setup(c => c.GetByIdAsync(contact.Id, It.IsAny<CancellationToken>()))
            .Callback(() => order.Add("contact"))
            .ReturnsAsync(contact);
        _operations.Setup(o => o.GetByGenerationAsync(
                contact.Id, ProcessingStage.Classify, 1, It.IsAny<CancellationToken>()))
            .ReturnsAsync(operation);
        _departments.Setup(d => d.GetEnabledCategoriesAsync(It.IsAny<CancellationToken>()))
            .ReturnsAsync(new List<Category> { TechCategory() });
        _departments.Setup(d => d.GetByIdAsync(TechDepartmentId, It.IsAny<CancellationToken>()))
            .ReturnsAsync(SupportDepartment());
        _classifier.Setup(c => c.ClassifyAsync(contact, It.IsAny<IReadOnlyCollection<string>>(), It.IsAny<CancellationToken>()))
            .Callback(() => order.Add("ai"))
            .ReturnsAsync(V2());

        _contacts.Setup(c => c.NextSequenceAsync(contact.Id, It.IsAny<CancellationToken>())).ReturnsAsync(1UL);
        _contacts.Setup(c => c.TryUpdateAsync(contact, contact.Version, It.IsAny<CancellationToken>())).ReturnsAsync(true);
        _dispatches.Setup(d => d.AddAsync(It.IsAny<Dispatch>(), It.IsAny<CancellationToken>())).Returns(Task.CompletedTask);
        _operations.Setup(o => o.TryUpdateAsync(operation, operationVersion, It.IsAny<CancellationToken>())).ReturnsAsync(true);
        _unitOfWork.Setup(u => u.BeginTransactionAsync(It.IsAny<CancellationToken>()))
            .Callback(() => order.Add("transaction"))
            .Returns(Task.CompletedTask);
        _unitOfWork.Setup(u => u.CommitAsync(It.IsAny<CancellationToken>())).Returns(Task.CompletedTask);
        _unitOfWork.Setup(u => u.RollbackAsync(It.IsAny<CancellationToken>())).Returns(Task.CompletedTask);
        _handoffs.Setup(h => h.CreatePendingAsync(It.IsAny<OutboundEvent>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync(Guid.NewGuid());

        // Act
        await _sut.ExecuteAsync(contact.Id, 1, leaseOwner, fencingToken, operationVersion, CancellationToken.None);

        // Assert - AI call must happen before any transaction is opened.
        order.IndexOf("ai").Should().BeLessThan(order.IndexOf("transaction"));
    }

    [Fact]
    public async Task ExecuteAsync_AlreadyCompletedOperation_ShouldBeIdempotent()
    {
        // Arrange
        var contact = ReceivedContact();
        var operation = RunningOperation(out var leaseOwner, out var fencingToken, out var operationVersion);
        operation.Complete(leaseOwner, fencingToken, operationVersion);
        _contacts.Setup(c => c.GetByIdAsync(contact.Id, It.IsAny<CancellationToken>())).ReturnsAsync(contact);
        _operations.Setup(o => o.GetByGenerationAsync(
                contact.Id, ProcessingStage.Classify, 1, It.IsAny<CancellationToken>()))
            .ReturnsAsync(operation);

        // Act
        await _sut.ExecuteAsync(contact.Id, 1, leaseOwner, fencingToken, operationVersion, CancellationToken.None);

        // Assert - nothing is written and no transaction is opened.
        _contacts.Verify(c => c.TryUpdateAsync(It.IsAny<Contact>(), It.IsAny<ulong>(), It.IsAny<CancellationToken>()), Times.Never);
        _dispatches.Verify(d => d.AddAsync(It.IsAny<Dispatch>(), It.IsAny<CancellationToken>()), Times.Never);
        _handoffs.Verify(h => h.CreatePendingAsync(It.IsAny<OutboundEvent>(), It.IsAny<CancellationToken>()), Times.Never);
        _operations.Verify(o => o.TryUpdateAsync(It.IsAny<ProcessingOperation>(), It.IsAny<ulong>(), It.IsAny<CancellationToken>()), Times.Never);
        _unitOfWork.Verify(u => u.BeginTransactionAsync(It.IsAny<CancellationToken>()), Times.Never);
        _unitOfWork.Verify(u => u.CommitAsync(It.IsAny<CancellationToken>()), Times.Never);
    }

    [Fact]
    public async Task ExecuteAsync_StaleLeaseBeforeAi_ShouldRejectWithoutAiCall()
    {
        // Arrange
        var contact = ReceivedContact();
        var operation = RunningOperation(out var leaseOwner, out var fencingToken, out var operationVersion);

        _contacts.Setup(c => c.GetByIdAsync(contact.Id, It.IsAny<CancellationToken>())).ReturnsAsync(contact);
        _operations.Setup(o => o.GetByGenerationAsync(
                contact.Id, ProcessingStage.Classify, 1, It.IsAny<CancellationToken>()))
            .ReturnsAsync(operation);

        var act = async () => await _sut.ExecuteAsync(
            contact.Id, 1, "another-worker", fencingToken, operationVersion, CancellationToken.None);

        // Act & Assert
        await act.Should().ThrowAsync<PreconditionFailedException>();
        _classifier.Verify(c => c.ClassifyAsync(It.IsAny<Contact>(), It.IsAny<IReadOnlyCollection<string>>(), It.IsAny<CancellationToken>()), Times.Never);
        _unitOfWork.Verify(u => u.BeginTransactionAsync(It.IsAny<CancellationToken>()), Times.Never);
    }

    [Fact]
    public async Task ExecuteAsync_StaleFencingTokenBeforeAi_ShouldReject()
    {
        // Arrange
        var contact = ReceivedContact();
        var operation = RunningOperation(out var leaseOwner, out var fencingToken, out var operationVersion);

        _contacts.Setup(c => c.GetByIdAsync(contact.Id, It.IsAny<CancellationToken>())).ReturnsAsync(contact);
        _operations.Setup(o => o.GetByGenerationAsync(
                contact.Id, ProcessingStage.Classify, 1, It.IsAny<CancellationToken>()))
            .ReturnsAsync(operation);

        var act = async () => await _sut.ExecuteAsync(
            contact.Id, 1, leaseOwner, fencingToken + 7, operationVersion, CancellationToken.None);

        await act.Should().ThrowAsync<PreconditionFailedException>();
        _classifier.Verify(c => c.ClassifyAsync(It.IsAny<Contact>(), It.IsAny<IReadOnlyCollection<string>>(), It.IsAny<CancellationToken>()), Times.Never);
    }

    [Fact]
    public async Task ExecuteAsync_ContactUpdatedConcurrently_ShouldRollbackAndFailPrecondition()
    {
        // Arrange
        var contact = ReceivedContact();
        var operation = RunningOperation(out var leaseOwner, out var fencingToken, out var operationVersion);
        var result = V2();

        ArrangeSuccessfulClassification(contact, operation, leaseOwner, fencingToken, operationVersion, result);
        _contacts.Setup(c => c.TryUpdateAsync(contact, contact.Version, It.IsAny<CancellationToken>()))
            .ReturnsAsync(false);

        // Act
        var act = async () => await _sut.ExecuteAsync(
            contact.Id, 1, leaseOwner, fencingToken, operationVersion, CancellationToken.None);

        // Assert
        await act.Should().ThrowAsync<PreconditionFailedException>();
        _unitOfWork.Verify(u => u.RollbackAsync(It.IsAny<CancellationToken>()), Times.Once);
        _unitOfWork.Verify(u => u.CommitAsync(It.IsAny<CancellationToken>()), Times.Never);
    }

    [Fact]
    public async Task ExecuteAsync_OperationUpdatedConcurrently_ShouldRollbackAndFailPrecondition()
    {
        // Arrange
        var contact = ReceivedContact();
        var operation = RunningOperation(out var leaseOwner, out var fencingToken, out var operationVersion);
        var result = V2();

        ArrangeSuccessfulClassification(contact, operation, leaseOwner, fencingToken, operationVersion, result);
        _operations.Setup(o => o.TryUpdateAsync(operation, operationVersion, It.IsAny<CancellationToken>()))
            .ReturnsAsync(false);

        // Act
        var act = async () => await _sut.ExecuteAsync(
            contact.Id, 1, leaseOwner, fencingToken, operationVersion, CancellationToken.None);

        // Assert
        await act.Should().ThrowAsync<PreconditionFailedException>();
        _unitOfWork.Verify(u => u.RollbackAsync(It.IsAny<CancellationToken>()), Times.Once);
        _unitOfWork.Verify(u => u.CommitAsync(It.IsAny<CancellationToken>()), Times.Never);
    }

    [Fact]
    public async Task ExecuteAsync_SubjectTooLong_ShouldRollbackAndThrowValidation()
    {
        // Arrange
        var contact = ReceivedContact();
        var operation = RunningOperation(out var leaseOwner, out var fencingToken, out var operationVersion);
        var result = V2(subject: new string('a', 201));

        ArrangeSuccessfulClassification(contact, operation, leaseOwner, fencingToken, operationVersion, result);

        // Act
        var act = async () => await _sut.ExecuteAsync(
            contact.Id, 1, leaseOwner, fencingToken, operationVersion, CancellationToken.None);

        // Assert
        await act.Should().ThrowAsync<DomainException>()
            .Where(e => e.Code == "subject_invalid");
        _unitOfWork.Verify(u => u.RollbackAsync(It.IsAny<CancellationToken>()), Times.Once);
        _unitOfWork.Verify(u => u.CommitAsync(It.IsAny<CancellationToken>()), Times.Never);
    }
}