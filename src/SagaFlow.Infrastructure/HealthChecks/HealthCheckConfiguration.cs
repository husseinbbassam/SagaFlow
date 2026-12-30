using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;

namespace SagaFlow.Infrastructure.HealthChecks;

public static class HealthCheckConfiguration
{
    public static IServiceCollection AddInfrastructureHealthChecks(
        this IServiceCollection services,
        IConfiguration configuration)
    {
        var healthChecksBuilder = services.AddHealthChecks();

        var postgresConnectionString = configuration.GetConnectionString("SagaDb");
        if (!string.IsNullOrEmpty(postgresConnectionString))
        {
            healthChecksBuilder.AddNpgSql(
                postgresConnectionString,
                name: "postgresql",
                tags: new[] { "database", "postgres" });
        }

        // RabbitMQ is covered by the bus health check that MassTransit registers.
        return services;
    }
}
