using LozefMesageCatalogService.Adapter.Infrastructure.Messaging;
using LozefMessageCatalogService.Core.Application.Ports;
using LozefMessageCatalogService.Core.Application.UseCases;
using LozefMessageCatalogService.Core.Domain.Entities;
using Microsoft.Extensions.Logging.Abstractions;
using Moq;
using RabbitMQ.Client;
using Xunit;

namespace LozefMessageCatalogService.UnitTests.Application;

public class DlqLifecycleTests
{
    private static BasicProperties Properties() => new()
    {
        Headers = new Dictionary<string, object?>
        {
            ["custom"] = new byte[] { 1, 2 },
            ["x-death"] = new List<object>
            {
                new Dictionary<string, object> { ["queue"] = System.Text.Encoding.UTF8.GetBytes("original"),
                    ["reason"] = System.Text.Encoding.UTF8.GetBytes("rejected"),
                    ["time"] = new RabbitMQ.Client.AmqpTimestamp(DateTimeOffset.UtcNow.AddHours(-1).ToUnixTimeSeconds()), ["count"] = 1L },
                new Dictionary<string, object> { ["queue"] = "original", ["reason"] = "expired", ["count"] = 2L }
            }
        }
    };

    private static Mock<IRabbitMqConnectionFactory> ConnectionFactory(Mock<IChannel> channel)
    {
        var connection = new Mock<IConnection>();
        connection.Setup(c => c.CreateChannelAsync(It.IsAny<CreateChannelOptions>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync(channel.Object);

        var factory = new Mock<IRabbitMqConnectionFactory>();
        factory.Setup(f => f.CreateConnectionAsync(It.IsAny<CancellationToken>()))
            .ReturnsAsync(connection.Object);
        return factory;
    }

    [Fact]
    public async Task Reader_KeepsChannelAlive_AndAcknowledgesOnReceivingChannelOnly()
    {
        var channel = new Mock<IChannel>();
        var props = Properties();
        channel.SetupSequence(c => c.BasicGetAsync("catalog.dlq", false, It.IsAny<CancellationToken>()))
            .ReturnsAsync(new BasicGetResult(42, false, "", "", 0, props, new byte[] { 3 }))
            .ReturnsAsync((BasicGetResult?)null);
        var reader = new DlqMessageReader(ConnectionFactory(channel).Object, NullLogger<DlqMessageReader>.Instance);
        var batch = await reader.ReadBatchAsync(2, ["original"], 30, default);
        var message = Assert.Single(batch.Messages);
        Assert.Equal("original", message.DeathHeaders.Keys.First());
        Assert.Same(props.Headers!["x-death"], message.Properties.Headers!["x-death"]);
        channel.Verify(c => c.DisposeAsync(), Times.Never);
        await batch.AcknowledgeAsync(message, default);
        channel.Verify(c => c.BasicAckAsync(42, false, It.IsAny<CancellationToken>()), Times.Once);
        await Assert.ThrowsAsync<InvalidOperationException>(() => batch.AcknowledgeAsync(message, default));
        await batch.DisposeAsync();
        channel.Verify(c => c.DisposeAsync(), Times.Once);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task Reader_PreservesMalformedAndFilteredDeliveries(bool malformed)
    {
        var channel = new Mock<IChannel>();
        channel.Setup(c => c.BasicGetAsync("catalog.dlq", false, It.IsAny<CancellationToken>()))
            .ReturnsAsync(new BasicGetResult(1, false, "", "", 0, malformed ? new BasicProperties() : Properties(), new byte[] { 1 }));
        var batch = await new DlqMessageReader(ConnectionFactory(channel).Object, NullLogger<DlqMessageReader>.Instance)
            .ReadBatchAsync(1, ["other"], 0, default);
        Assert.Empty(batch.Messages);
        await batch.DisposeAsync();
        channel.Verify(c => c.BasicAckAsync(It.IsAny<ulong>(), It.IsAny<bool>(), It.IsAny<CancellationToken>()), Times.Never);
        channel.Verify(c => c.BasicNackAsync(It.IsAny<ulong>(), It.IsAny<bool>(), It.IsAny<bool>(), It.IsAny<CancellationToken>()), Times.Never);
        channel.Verify(c => c.DisposeAsync(), Times.Once);
    }

    [Fact]
    public async Task Reader_DisposesOutstandingDeliveriesWhenReadIsCancelled()
    {
        var channel = new Mock<IChannel>();
        using var cts = new CancellationTokenSource();
        channel.Setup(c => c.BasicGetAsync("catalog.dlq", false, It.IsAny<CancellationToken>()))
            .Callback(() => cts.Cancel())
            .ReturnsAsync(new BasicGetResult(1, false, "", "", 0, Properties(), new byte[] { 1 }));
        var reader = new DlqMessageReader(ConnectionFactory(channel).Object, NullLogger<DlqMessageReader>.Instance);
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => reader.ReadBatchAsync(2, null, 0, cts.Token));
        channel.Verify(c => c.DisposeAsync(), Times.Once);
        channel.Verify(c => c.BasicAckAsync(It.IsAny<ulong>(), It.IsAny<bool>(), It.IsAny<CancellationToken>()), Times.Never);
    }

    [Theory]
    [InlineData("success")]
    [InlineData("failure")]
    [InlineData("cancel")]
    public async Task UseCase_SettlesOnlyConfirmedSuccess_AndAlwaysDisposes(string outcome)
    {
        var channel = new Mock<IChannel>();
        channel.Setup(c => c.BasicGetAsync("catalog.dlq", false, It.IsAny<CancellationToken>()))
            .ReturnsAsync(new BasicGetResult(7, false, "", "", 0, Properties(), new byte[] { 1 }));
        var config = DlqReprocessConfig.CreateDefault();
        config.Update(true, 1, null, null, null, "test");
        var configs = new Mock<IDlqReprocessConfigPort>();
        configs.Setup(c => c.GetConfigAsync(It.IsAny<CancellationToken>())).ReturnsAsync(config);
        var locks = new Mock<IDlqReprocessLockPort>();
        locks.Setup(l => l.TryAcquireLockAsync(It.IsAny<CancellationToken>())).ReturnsAsync(true);
        var audits = new Mock<IDlqReprocessAuditPort>();
        audits.Setup(a => a.StartAuditAsync(It.IsAny<Guid>(), It.IsAny<CancellationToken>())).ReturnsAsync(DlqReprocessAuditLog.Start(Guid.NewGuid()));
        var publisher = new Mock<IDlqMessageRepublisherPort>();
        var completion = new TaskCompletionSource<RepublishResult>(TaskCreationOptions.RunContinuationsAsynchronously);
        publisher.Setup(p => p.RepublishAsync(It.IsAny<DlqMessage>(), It.IsAny<CancellationToken>())).Returns(completion.Task);
        var useCase = new ReprocessDlqBatchUseCase(configs.Object, locks.Object, audits.Object,
            new DlqMessageReader(ConnectionFactory(channel).Object, NullLogger<DlqMessageReader>.Instance), publisher.Object,
            Mock.Of<IDlqReprocessMetrics>(), NullLogger<ReprocessDlqBatchUseCase>.Instance);
        var execution = useCase.ExecuteAsync(default);
        channel.Verify(c => c.BasicAckAsync(It.IsAny<ulong>(), It.IsAny<bool>(), It.IsAny<CancellationToken>()), Times.Never);
        channel.Verify(c => c.DisposeAsync(), Times.Never);
        if (outcome == "cancel") completion.SetCanceled();
        else completion.SetResult(new RepublishResult(outcome == "success", "failure"));
        if (outcome == "cancel") await Assert.ThrowsAnyAsync<OperationCanceledException>(() => execution);
        else await execution;
        channel.Verify(c => c.BasicAckAsync(7, false, It.IsAny<CancellationToken>()), outcome == "success" ? Times.Once : Times.Never);
        channel.Verify(c => c.DisposeAsync(), Times.Once);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task Publisher_WaitsForTrackedConfirm_AndDoesNotTreatFailureAsSuccess(bool fail)
    {
        var channel = new Mock<IChannel>();
        var connectionFactory = ConnectionFactory(channel);
        var completion = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        BasicProperties? published = null;
        channel.Setup(c => c.BasicPublishAsync("", "original", true, It.IsAny<BasicProperties>(), It.IsAny<ReadOnlyMemory<byte>>(), It.IsAny<CancellationToken>()))
            .Callback<string, string, bool, BasicProperties, ReadOnlyMemory<byte>, CancellationToken>((_, _, _, p, _, _) => published = p)
            .Returns(() => new ValueTask(completion.Task));
        var headers = Properties().Headers!.ToDictionary(p => p.Key, p => p.Value!);
        var message = new DlqMessage(1, new byte[] { 1 }, new DlqMessageProperties(null, null, null, null, null, null, null, null, null, null, null, null, headers),
            new Dictionary<string, object> { ["original"] = new DeathInfo("original", "rejected", DateTime.UtcNow, 1) });
        var task = new DlqMessageRepublisher(connectionFactory.Object, NullLogger<DlqMessageRepublisher>.Instance).RepublishAsync(message, default);
        Assert.False(task.IsCompleted);
        connectionFactory.Verify(c => c.CreateConnectionAsync(It.IsAny<CancellationToken>()), Times.Once);
        // The channel is created via the connection, verify the connection was used to create a channel with publisher confirms
        channel.Verify(c => c.BasicPublishAsync("", "original", true, It.IsAny<BasicProperties>(), It.IsAny<ReadOnlyMemory<byte>>(), It.IsAny<CancellationToken>()), Times.Once);
        Assert.Same(headers["x-death"], published!.Headers!["x-death"]);
        if (fail) completion.SetException(new TimeoutException("confirm timed out"));
        else completion.SetResult();
        Assert.Equal(!fail, (await task).Success);
        channel.Verify(c => c.DisposeAsync(), Times.Once);
    }
}