using System.Security.Cryptography;
using BeverageService.Api.Services;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.AspNetCore.TestHost;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Microsoft.Extensions.Time.Testing;

namespace BeverageService.Infrastructure.IntegrationTests;

public sealed class GuestApiFactory : WebApplicationFactory<Program>
{
    private readonly string _connectionString;
    private readonly Action<IServiceCollection>? _configureTestServices;

    public GuestApiFactory(
        string connectionString,
        string? signingKey = null,
        DateTimeOffset? initialTime = null,
        string? employeeSigningKey = null,
        int employeeTokenHours = 12,
        int lockTimeoutMilliseconds = 5_000,
        Action<IServiceCollection>? configureTestServices = null)
    {
        _connectionString = connectionString;
        _configureTestServices = configureTestServices;
        SigningKey = signingKey ?? Convert.ToBase64String(RandomNumberGenerator.GetBytes(32));
        EmployeeSigningKey = employeeSigningKey
            ?? Convert.ToBase64String(RandomNumberGenerator.GetBytes(32));
        EmployeeTokenHours = employeeTokenHours;
        LockTimeoutMilliseconds = lockTimeoutMilliseconds;
        Clock = new FakeTimeProvider(initialTime ?? DateTimeOffset.UtcNow);
    }

    public string SigningKey { get; }

    public string EmployeeSigningKey { get; }

    public int EmployeeTokenHours { get; }

    public int LockTimeoutMilliseconds { get; }

    public FakeTimeProvider Clock { get; }

    protected override void ConfigureWebHost(IWebHostBuilder builder)
    {
        builder.UseEnvironment("Testing");
        builder.ConfigureAppConfiguration((_, configuration) =>
        {
            configuration.AddInMemoryCollection(new Dictionary<string, string?>
            {
                ["ConnectionStrings:Bsms"] = _connectionString,
                ["Guest:SigningKey"] = SigningKey,
                ["Guest:PreOrderTokenMinutes"] = "15",
                ["Guest:SessionTokenHours"] = "12",
                ["Employee:SigningKey"] = EmployeeSigningKey,
                ["Employee:TokenHours"] = EmployeeTokenHours.ToString(
                    System.Globalization.CultureInfo.InvariantCulture),
                ["Database:RowLocks:LockTimeoutMilliseconds"] =
                    LockTimeoutMilliseconds.ToString(System.Globalization.CultureInfo.InvariantCulture)
            });
        });

        builder.ConfigureTestServices(services =>
        {
            services.RemoveAll<TimeProvider>();
            services.AddSingleton<TimeProvider>(Clock);
            _configureTestServices?.Invoke(services);
        });
    }
}
