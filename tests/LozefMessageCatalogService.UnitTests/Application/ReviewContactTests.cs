using System.Text.Json;
using FluentAssertions;
using LozefMessageCatalogService.Core.Application.Errors;
using LozefMessageCatalogService.Core.Application.Policies;
using LozefMessageCatalogService.Core.Application.Ports;
using LozefMessageCatalogService.Core.Application.UseCases;
using LozefMessageCatalogService.Core.Domain.Classification;
using LozefMessageCatalogService.Core.Domain.Contacts;
using LozefMessageCatalogService.Core.Domain.Departments;
using LozefMessageCatalogService.UnitTests.Common;
using Moq;
using Xunit;

namespace LozefMessageCatalogService.UnitTests.Application;

public class ReviewContactTests
{
    private readonly Mock<IContactRepository> contacts = new();
    private readonly Mock<IDepartmentRepository> departments = new();
    private readonly Mock<IDispatchRepository> dispatches = new();
    private readonly Mock<IReviewRepository> reviews = new();
    private readonly Mock<IEventHandoffStore> handoffs = new();
    private readonly Mock<IUnitOfWork> uow = new();
    private Review? receipt;
    private readonly Contact contact = TestDataBuilder.AContact().Build();
    private readonly Department department = TestDataBuilder.ADepartment().Build();
    private ReviewContact Sut => new(contacts.Object, departments.Object, dispatches.Object, reviews.Object,
        handoffs.Object, new HumanReviewPolicy(), uow.Object, new SystemClock());
    private ReviewContactCommand Command => new(contact.Id, Guid.NewGuid(), contact.Version, "TECH", Priority.High, "Subject", "Reason", "operator-1");

    public ReviewContactTests()
    {
        contact.MoveToPendingReview();
        contacts.Setup(x => x.GetByIdAsync(contact.Id, It.IsAny<CancellationToken>())).ReturnsAsync(contact);
        contacts.Setup(x => x.TryUpdateAsync(contact, It.IsAny<ulong>(), It.IsAny<CancellationToken>())).ReturnsAsync(true);
        departments.Setup(x => x.GetCategoryAsync("TECH", It.IsAny<CancellationToken>()))
            .ReturnsAsync(TestDataBuilder.ACategory().WithCode("TECH").WithDepartmentId(department.Id).WithEnabled(true).Build());
        departments.Setup(x => x.GetByIdAsync(department.Id, It.IsAny<CancellationToken>())).ReturnsAsync(department);
        reviews.Setup(x => x.AddAsync(It.IsAny<Review>(), It.IsAny<CancellationToken>()))
            .Callback<Review, CancellationToken>((r, _) => receipt = r).Returns(Task.CompletedTask);
        reviews.Setup(x => x.GetByOperationIdAsync(It.IsAny<Guid>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync(() => receipt);
    }

    [Fact]
    public async Task Review_retains_AI_and_original_and_records_separate_decision()
    {
        var original = contact.Content;
        var ai = JsonSerializer.Serialize(new ClassificationResult(false, "TECH", Priority.Normal, "AI subject", null));
        contact.RecordAiAnalysis(ai);
        var result = await Sut.ExecuteAsync(Command, default);
        result.Status.Should().Be(ContactStatus.AwaitingDispatch);
        contact.AiAnalysisJson.Should().Be(ai);
        contact.Content.Should().Be(original);
        contact.ClassificationSource.Should().Be("manual");
        receipt!.NewSubject.Should().Be("Subject");
    }

    [Fact]
    public async Task No_AI_result_is_not_fabricated_by_review()
    {
        await Sut.ExecuteAsync(Command, default);
        contact.AiAnalysisJson.Should().BeNull();
    }

    [Fact]
    public async Task Stale_ETag_is_rejected_without_writes()
    {
        var command = Command with { ExpectedVersion = 0 };
        await FluentActions.Awaiting(() => Sut.ExecuteAsync(command, default)).Should().ThrowAsync<PreconditionFailedException>();
        uow.Verify(x => x.BeginTransactionAsync(It.IsAny<CancellationToken>()), Times.Never);
    }

    [Fact]
    public async Task Lost_contact_write_rolls_back_without_review_or_dispatch()
    {
        contacts.Setup(x => x.TryUpdateAsync(contact, It.IsAny<ulong>(), It.IsAny<CancellationToken>())).ReturnsAsync(false);
        await FluentActions.Awaiting(() => Sut.ExecuteAsync(Command, default)).Should().ThrowAsync<PreconditionFailedException>();
        uow.Verify(x => x.RollbackAsync(It.IsAny<CancellationToken>()), Times.Once);
        reviews.Verify(x => x.AddAsync(It.IsAny<Review>(), It.IsAny<CancellationToken>()), Times.Never);
        dispatches.Verify(x => x.AddAsync(It.IsAny<Dispatch>(), It.IsAny<CancellationToken>()), Times.Never);
    }

    [Fact]
    public async Task Exact_retry_reuses_receipt_despite_old_ETag()
    {
        var command = Command;
        await Sut.ExecuteAsync(command, default);
        (await Sut.ExecuteAsync(command, default)).AlreadyApplied.Should().BeTrue();
        reviews.Verify(x => x.AddAsync(It.IsAny<Review>(), It.IsAny<CancellationToken>()), Times.Once);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task Retry_cannot_change_audit_justification_or_actor(bool changeActor)
    {
        var command = Command;
        await Sut.ExecuteAsync(command, default);
        var changed = changeActor ? command with { ActorId = "another" } : command with { Justification = "different" };
        await FluentActions.Awaiting(() => Sut.ExecuteAsync(changed, default)).Should().ThrowAsync<ConflictException>();
    }

    [Fact]
    public async Task Existing_dispatch_uses_original_version_and_lost_write_rolls_back()
    {
        var dispatch = Dispatch.Create(Guid.NewGuid(), contact.Id, department.Id, contact.Version);
        var expected = dispatch.Version;
        dispatches.Setup(x => x.GetByContactAsync(contact.Id, It.IsAny<CancellationToken>())).ReturnsAsync(dispatch);
        dispatches.Setup(x => x.TryUpdateAsync(dispatch, expected, It.IsAny<CancellationToken>())).ReturnsAsync(false);
        await FluentActions.Awaiting(() => Sut.ExecuteAsync(Command, default)).Should().ThrowAsync<PreconditionFailedException>();
        dispatches.Verify(x => x.TryUpdateAsync(dispatch, expected, It.IsAny<CancellationToken>()), Times.Once);
        uow.Verify(x => x.RollbackAsync(It.IsAny<CancellationToken>()), Times.Once);
        Assert.Null(receipt);
    }

    [Fact]
    public void Automatic_classifier_cannot_bypass_pending_human_review()
    {
        Action act = () => contact.ApplyClassification("TECH", Priority.Normal, "subject", "automatic", department.Id, DateTime.UtcNow);
        act.Should().Throw<LozefMessageCatalogService.Core.Domain.Common.DomainException>();
    }

    [Fact]
    public async Task Nonpending_contact_is_conflict()
    {
        await Sut.ExecuteAsync(Command, default);
        receipt = null;
        await FluentActions.Awaiting(() => Sut.ExecuteAsync(Command, default)).Should().ThrowAsync<ConflictException>();
    }
}
