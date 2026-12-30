using System.Data;
using MassTransit;
using Microsoft.EntityFrameworkCore;
using SagaFlow.Infrastructure.HealthChecks;
using SagaFlow.Infrastructure.Messaging;
using SagaFlow.OrderService.Persistence;
using SagaFlow.OrderService.Sagas;

var builder = WebApplication.CreateBuilder(args);

// Add services to the container
builder.Services.AddOpenApi();
builder.Services.AddControllers();

// Configure PostgreSQL for Saga persistence
builder.Services.AddDbContext<OrderSagaDbContext>(options =>
    options.UseNpgsql(builder.Configuration.GetConnectionString("SagaDb")));

// Configure MassTransit with RabbitMQ and Saga
builder.Services.AddMassTransitWithRabbitMq(builder.Configuration, cfg =>
{
    cfg.AddSagaStateMachine<OrderStateMachine, OrderState>()
        .EntityFrameworkRepository(r =>
        {
            r.ExistingDbContext<OrderSagaDbContext>();
            r.UsePostgres();

            // Each saga row is locked while it is handled. The default, Serializable, also makes
            // unrelated orders conflict with each other.
            r.IsolationLevel = IsolationLevel.ReadCommitted;
        });
});

// Add Health Checks
builder.Services.AddInfrastructureHealthChecks(builder.Configuration);

var app = builder.Build();

// Used by docker-compose. Elsewhere, apply migrations with "dotnet ef database update".
if (app.Configuration.GetValue<bool>("MigrateOnStartup"))
{
    using var scope = app.Services.CreateScope();
    scope.ServiceProvider.GetRequiredService<OrderSagaDbContext>().Database.Migrate();
}

// Configure the HTTP request pipeline
if (app.Environment.IsDevelopment())
{
    app.MapOpenApi();
}

app.UseHttpsRedirection();
app.MapControllers();
app.MapHealthChecks("/health");

app.Run();
