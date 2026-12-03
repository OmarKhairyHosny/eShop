using Aspire.Hosting;
using Aspire.Hosting.ApplicationModel;
using Aspire.Hosting.Dotnet;
using eShop.EventBus.Events;
using eShop.Ordering.API.Application.IntegrationEvents;
using eShop.Ordering.API.Infrastructure.Services;
using eShop.Tests.Shared;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.Extensions.Hosting;

namespace eShop.Ordering.FunctionalTests;

public sealed class OrderingApiFixture : WebApplicationFactory<Program>, IAsyncLifetime
{
    internal const string CallerProbePath = "/_test/caller";

    private readonly IHost _app;

    public IResourceBuilder<PostgresServerResource> Postgres { get; private set; }
    public IResourceBuilder<PostgresServerResource> IdentityDB { get; private set; }
    public IResourceBuilder<DotnetProjectResource> IdentityApi { get; private set; }

    private string _postgresConnectionString;

    public OrderingApiFixture()
    {
        var options = new DistributedApplicationOptions { AssemblyName = typeof(OrderingApiFixture).Assembly.FullName, DisableDashboard = true };
        var appBuilder = DistributedApplication.CreateBuilder(options);
        Postgres = appBuilder.AddPostgres("OrderingDB");
        IdentityDB = appBuilder.AddPostgres("IdentityDB");
        IdentityApi = appBuilder.AddDotnetProject("identity-api", RepositoryPaths.ProjectPath("Identity.API", "Identity.API.csproj")).WithReference(IdentityDB);
        _app = appBuilder.Build();
    }

    protected override IHost CreateHost(IHostBuilder builder)
    {
        builder.ConfigureHostConfiguration(config =>
        {
            config.AddInMemoryCollection(new Dictionary<string, string>
            {
                { $"ConnectionStrings:{Postgres.Resource.Name}", _postgresConnectionString },
                { "Identity:Url", IdentityApi.GetEndpoint("http").Url }
            });
        });
        builder.ConfigureServices(services =>
        {
            services.AddSingleton<IStartupFilter>(new AutoAuthorizeStartupFilter());

            services.AddTransient<OrderingIntegrationEventService>();
            services.AddTransient<IOrderingIntegrationEventService, OutboxOnlyIntegrationEventService>();
        });
        return base.CreateHost(builder);
    }

    public new async Task DisposeAsync()
    {
        await base.DisposeAsync();
        await _app.StopAsync();
        if (_app is IAsyncDisposable asyncDisposable)
        {
            await asyncDisposable.DisposeAsync().ConfigureAwait(false);
        }
        else
        {
            _app.Dispose();
        }
    }

    public async ValueTask InitializeAsync()
    {
        await _app.StartAsync();
        _postgresConnectionString = await Postgres.Resource.GetConnectionStringAsync();
    }

    /// <summary>
    /// Saves integration events to the outbox but never publishes them. The functional tests run
    /// without an event bus, and publishing fails under the test host anyway: IntegrationEventLogService
    /// resolves event types from the entry assembly, which here is the test runner, so any command
    /// that raises an integration event would answer 500 after its transaction had committed.
    /// </summary>
    private sealed class OutboxOnlyIntegrationEventService(OrderingIntegrationEventService inner) : IOrderingIntegrationEventService
    {
        public Task AddAndSaveEventAsync(IntegrationEvent evt) => inner.AddAndSaveEventAsync(evt);

        public Task PublishEventsThroughEventBusAsync(Guid transactionId) => Task.CompletedTask;
    }

    private class AutoAuthorizeStartupFilter : IStartupFilter
    {
        public Action<IApplicationBuilder> Configure(Action<IApplicationBuilder> next)
        {
            return builder =>
            {
                builder.UseMiddleware<AutoAuthorizeMiddleware>();
                builder.Map(CallerProbePath, probe => probe.Run(DescribeCaller));
                next(builder);
            };
        }

        // Reports the Caller exactly as Ordering.API will see it: `sub` through
        // IIdentityService, and the role through the same check RequireRole uses.
        private static Task DescribeCaller(HttpContext context)
        {
            var identityService = context.RequestServices.GetRequiredService<IIdentityService>();

            return context.Response.WriteAsJsonAsync(new CallerProbeResult(
                identityService.GetUserIdentity(),
                identityService.GetUserName(),
                context.User.IsInRole(TestCaller.AdministratorRole)));
        }
    }
}

public sealed record CallerProbeResult(string Sub, string Name, bool IsAdministrator);
