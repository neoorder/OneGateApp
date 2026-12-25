using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Diagnostics;
using Microsoft.Extensions.DependencyInjection;
using NeoOrder.OneGate.Data;

namespace OneGateApp.RegressionTests;

sealed class SqliteStore : IDisposable
{
    readonly SqliteConnection connection = new("Data Source=:memory:");
    readonly ServiceProvider services;

    public IServiceScopeFactory ScopeFactory => services.GetRequiredService<IServiceScopeFactory>();
    public ApplicationDbContext Database => services.GetRequiredService<ApplicationDbContext>();

    public SqliteStore(params IInterceptor[] interceptors)
    {
        connection.Open();
        services = new ServiceCollection()
            .AddDbContext<ApplicationDbContext>(options => options
                .UseSqlite(connection)
                .UseQueryTrackingBehavior(QueryTrackingBehavior.NoTracking)
                .AddInterceptors(interceptors))
            .BuildServiceProvider();
        Database.Database.EnsureCreated();
    }

    public void Dispose()
    {
        services.Dispose();
        connection.Dispose();
    }
}
