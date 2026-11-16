using System.Security.Cryptography;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using PsicoSaaS.Infrastructure.Persistence;

namespace PsicoSaaS.Tests.Integration.Infrastructure;

/// <summary>
/// API em memória apontando para o MySQL de testes. O banco é apagado e recriado pelas
/// migrations uma vez por execução; cada teste cria seus próprios usuários e organizações.
/// </summary>
public sealed class PsicoSaaSApiFactory : WebApplicationFactory<Program>, IAsyncLifetime
{
    private readonly string _signingKey = Convert.ToBase64String(RandomNumberGenerator.GetBytes(64));

    public async ValueTask InitializeAsync()
    {
        if (!MySqlTestSettings.IsConfigured)
        {
            return;
        }

        await using var scope = Services.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
        await db.Database.EnsureDeletedAsync();
        await db.Database.MigrateAsync();
    }

    public HttpClient CreateApiClient() => CreateClient(new WebApplicationFactoryClientOptions
    {
        BaseAddress = new Uri("https://localhost"),
        HandleCookies = false,
        AllowAutoRedirect = false,
    });

    protected override void ConfigureWebHost(IWebHostBuilder builder)
    {
        // "Testing": sem seed e sem Swagger. UseSetting aplica antes do registro de serviços.
        builder.UseEnvironment("Testing");
        builder.UseSetting("ConnectionStrings:DefaultConnection", MySqlTestSettings.IsConfigured ? MySqlTestSettings.RequireSafeConnectionString() : string.Empty);
        builder.UseSetting("Jwt:SigningKey", _signingKey);
        builder.UseSetting("Seed:Enabled", "false");
        builder.UseSetting("RateLimiting:AuthPermitLimit", "100000");
    }

    public override async ValueTask DisposeAsync()
    {
        await base.DisposeAsync();
        GC.SuppressFinalize(this);
    }
}

[CollectionDefinition(Name)]
public sealed class MySqlTestGroup : ICollectionFixture<PsicoSaaSApiFactory>
{
    public const string Name = "MySQL";
}
