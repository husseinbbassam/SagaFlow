using MassTransit;
using Microsoft.EntityFrameworkCore;
using SagaFlow.InventoryService.Consumers;
using SagaFlow.OrderService.Persistence;
using SagaFlow.PaymentService.Consumers;

namespace SagaFlow.SagaTests;

public class ServiceContractTests
{
    /// <summary>
    /// The saga sends commands to these queues by name, so renaming a consumer breaks the flow.
    /// </summary>
    [Fact]
    public void Consumers_ListenOnTheQueuesTheSagaSendsTo()
    {
        var names = KebabCaseEndpointNameFormatter.Instance;

        Assert.Equal("process-payment", names.Consumer<ProcessPaymentConsumer>());
        Assert.Equal("refund-payment", names.Consumer<RefundPaymentConsumer>());
        Assert.Equal("reserve-inventory", names.Consumer<ReserveInventoryConsumer>());
    }

    [Fact]
    public void Migrations_MatchTheModel()
    {
        using var db = new OrderSagaDbContext(
            new DbContextOptionsBuilder<OrderSagaDbContext>().UseNpgsql("Host=unused").Options);

        Assert.False(db.Database.HasPendingModelChanges());
    }
}
