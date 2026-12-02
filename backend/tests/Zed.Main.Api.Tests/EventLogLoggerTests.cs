using Microsoft.AspNetCore.Builder;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Zed.Core.Data;
using Zed.Core.Http;

namespace Zed.Main.Api.Tests;

/// <summary>
/// 2026-12-02: the server log of 30 Nov showed "Hosting failed to start ... Cannot open log for source '.NET Runtime'": the
/// default builder's Windows Event Log logger could not write, and the portal did not start. The ZED services drop it; the
/// file log keeps every warning and error.
/// </summary>
public sealed class EventLogLoggerTests
{
    [Fact]
    public void The_ZED_services_drop_the_Windows_Event_Log_logger_and_keep_the_file_log()
    {
        var builder = WebApplication.CreateBuilder(new WebApplicationOptions { EnvironmentName = "Development" });
        builder.Configuration.AddInMemoryCollection(new Dictionary<string, string?>
        {
            ["ConnectionStrings:" + ZedDatabases.Main] = "Server=(local);Database=x;Integrated Security=true;TrustServerCertificate=true",
        });
        builder.Services.AddZedServices(builder.Configuration, ZedDatabases.Main);

        var providers = builder.Services.Where(d => d.ServiceType == typeof(ILoggerProvider)).ToList();
        Assert.DoesNotContain(providers, d => d.ImplementationType?.Name == "EventLogLoggerProvider");
        Assert.Contains(providers, d => d.ImplementationFactory is not null || d.ImplementationType == typeof(Zed.Core.Logging.FileLoggerProvider));
    }
}
