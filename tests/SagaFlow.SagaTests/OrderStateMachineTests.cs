using MassTransit;
using MassTransit.Testing;
using Microsoft.Extensions.DependencyInjection;
using SagaFlow.Contracts.Commands;
using SagaFlow.Contracts.Events;
using SagaFlow.OrderService.Sagas;

namespace SagaFlow.SagaTests;

public class OrderStateMachineTests : IAsyncLifetime
{
    private readonly ServiceProvider _provider = new ServiceCollection()
        .AddMassTransitTestHarness(cfg => cfg
            .AddSagaStateMachine<OrderStateMachine, OrderState>()
            .InMemoryRepository())
        .BuildServiceProvider(true);

    private readonly Guid _orderId = Guid.NewGuid();
    private ITestHarness _harness = null!;
    private ISagaStateMachineTestHarness<OrderStateMachine, OrderState> _saga = null!;

    public async Task InitializeAsync()
    {
        _harness = _provider.GetRequiredService<ITestHarness>();
        _saga = _harness.GetSagaStateMachineHarness<OrderStateMachine, OrderState>();
        await _harness.Start();
    }

    public async Task DisposeAsync() => await _provider.DisposeAsync();

    [Fact]
    public async Task OrderSubmitted_SendsProcessPayment()
    {
        await SubmitOrderAsync();

        var command = await SentAsync<ProcessPayment>("process-payment");
        Assert.Equal(_orderId, command.OrderId);
        Assert.Equal(199.98m, command.Amount);
    }

    [Fact]
    public async Task PaymentApproved_SendsReserveInventory_WithTheOrderedItems()
    {
        await SubmitOrderAsync();
        await ApprovePaymentAsync();

        var command = await SentAsync<ReserveInventory>("reserve-inventory");
        Assert.Equal(new OrderItem("PROD-123", 2, 99.99m), Assert.Single(command.Items));
    }

    [Fact]
    public async Task PaymentFailed_CancelsTheOrder_WithoutARefund()
    {
        await SubmitOrderAsync();
        await _harness.Bus.Publish(new PaymentFailed(_orderId, "declined", DateTime.UtcNow));

        var cancelled = await PublishedAsync<OrderCancelled>();
        Assert.Contains("declined", cancelled.Reason);
        Assert.Null(await _saga.NotExists(_orderId));
        Assert.Empty(_harness.Sent.Select<RefundPayment>());
    }

    [Fact]
    public async Task InventoryReserved_CompletesTheOrder()
    {
        await SubmitOrderAsync();
        await ApprovePaymentAsync();
        await _harness.Bus.Publish(new InventoryReserved(_orderId, "RES-1", DateTime.UtcNow));

        Assert.Equal(_orderId, (await PublishedAsync<OrderCompleted>()).OrderId);
        Assert.Null(await _saga.NotExists(_orderId));
        Assert.Empty(_harness.Sent.Select<RefundPayment>());
    }

    [Fact]
    public async Task StockUnavailable_RefundsThePayment_AndCancelsOnlyAfterTheRefund()
    {
        await SubmitOrderAsync();
        await ApprovePaymentAsync();
        await _harness.Bus.Publish(new StockUnavailable(_orderId, ["PROD-123"], DateTime.UtcNow));

        var refund = await SentAsync<RefundPayment>("refund-payment");
        Assert.Equal("TXN-1", refund.TransactionId);
        Assert.Equal(199.98m, refund.Amount);
        Assert.NotNull(await _saga.Exists(_orderId, x => x.Compensating));

        var refundedAt = DateTime.UtcNow;
        await _harness.Bus.Publish(new PaymentRefunded(_orderId, "TXN-1", 199.98m, refundedAt));

        var cancelled = await PublishedAsync<OrderCancelled>();
        Assert.Contains("PROD-123", cancelled.Reason);
        Assert.True(cancelled.CancelledAt >= refundedAt, "cancelled before the refund was confirmed");
        Assert.Null(await _saga.NotExists(_orderId));
    }

    private async Task SubmitOrderAsync()
    {
        await _harness.Bus.Publish(new OrderSubmitted(
            _orderId, "CUST-1", 199.98m, [new OrderItem("PROD-123", 2, 99.99m)], DateTime.UtcNow));
        Assert.NotNull(await _saga.Exists(_orderId, x => x.ProcessingPayment));
    }

    private async Task ApprovePaymentAsync()
    {
        await _harness.Bus.Publish(new PaymentApproved(_orderId, "TXN-1", 199.98m, DateTime.UtcNow));
        Assert.NotNull(await _saga.Exists(_orderId, x => x.ReservingInventory));
    }

    private async Task<T> SentAsync<T>(string queue) where T : class
    {
        await foreach (var sent in _harness.Sent.SelectAsync<T>())
        {
            Assert.EndsWith("/" + queue, sent.Context.DestinationAddress!.AbsolutePath);
            return sent.Context.Message;
        }

        throw new InvalidOperationException($"{typeof(T).Name} was not sent");
    }

    private async Task<T> PublishedAsync<T>() where T : class
    {
        await foreach (var published in _harness.Published.SelectAsync<T>())
        {
            return published.Context.Message;
        }

        throw new InvalidOperationException($"{typeof(T).Name} was not published");
    }
}
