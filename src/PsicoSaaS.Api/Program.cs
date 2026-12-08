using System.Text.Json.Serialization;
using Microsoft.AspNetCore.Mvc;
using PsicoSaaS.Api.Auth;
using PsicoSaaS.Api.Extensions;
using PsicoSaaS.Api.Maintenance;
using PsicoSaaS.Api.Middleware;
using PsicoSaaS.Infrastructure;
using PsicoSaaS.Infrastructure.LocalData;
using PsicoSaaS.Infrastructure.Seeding;

string[] maintenanceSwitches = [ProtectedDataCommand.Switch, DemoDataCommand.SeedSwitch, DemoDataCommand.ResetSwitch];
var verifyProtectedData = args.Contains(ProtectedDataCommand.Switch);
var seedDemoData = args.Contains(DemoDataCommand.SeedSwitch);
var resetDemoData = args.Contains(DemoDataCommand.ResetSwitch);
var builder = WebApplication.CreateBuilder(args.Where(a => !maintenanceSwitches.Contains(a)).ToArray());

// Não anuncia o servidor ("Server: Kestrel").
builder.WebHost.ConfigureKestrel(options => options.AddServerHeader = false);

builder.Services
    .AddControllers()
    .AddJsonOptions(options => options.JsonSerializerOptions.Converters.Add(new JsonStringEnumConverter()))
    .ConfigureApiBehaviorOptions(options =>
    {
        options.InvalidModelStateResponseFactory = context =>
        {
            var problem = new ValidationProblemDetails(context.ModelState)
            {
                Status = StatusCodes.Status400BadRequest,
                Title = "Dados inválidos.",
                Detail = "Revise os campos informados.",
            };
            return new BadRequestObjectResult(problem);
        };
    });

builder.Services.AddProblemDetails(options => options.CustomizeProblemDetails = ProblemDetailsDefaults.Localize);
builder.Services.AddExceptionHandler<ApiExceptionHandler>();
builder.Services.AddOpenApi();
builder.Services.AddHealthChecks();

builder.Services.AddInfrastructure(builder.Configuration);
builder.Services.AddApiAuthentication();
builder.Services.AddApiRateLimiting(builder.Configuration);

var app = builder.Build();

// Antes de qualquer uso do Data Protection: traz chaves/áudios de locais antigos (idempotente).
if (app.Configuration.GetValue("LocalData:MigrateLegacyData", true))
{
    app.Services.GetRequiredService<LegacyLocalDataMigrator>().Migrate(LegacyLocalDataLocations.Default(app.Environment.ContentRootPath));
}

if (verifyProtectedData)
{
    return await ProtectedDataCommand.RunAsync(app.Services, Console.Out);
}

// Massa de demonstração (ADR-035): comandos explícitos, só em Development; a API não sobe.
if (seedDemoData)
{
    return await DemoDataCommand.SeedAsync(app.Services, app.Environment, Console.Out);
}

if (resetDemoData)
{
    return await DemoDataCommand.ResetAsync(app.Services, app.Environment, Console.In, Console.Out);
}

app.UseSecurityHeaders();
app.UseExceptionHandler();

if (app.Environment.IsDevelopment())
{
    // Documento OpenAPI em /openapi/v1.json e Swagger UI em /swagger, somente em Development.
    app.MapOpenApi().AllowAnonymous();
    app.UseSwaggerUI(options =>
    {
        options.SwaggerEndpoint("/openapi/v1.json", "PsicoSaaS API v1");
        options.DocumentTitle = "PsicoSaaS API";
    });
}
else
{
    app.UseHsts();
}

app.UseStatusCodePages();
app.UseHttpsRedirection();

app.UseAuthentication();
app.UseRateLimiter();
app.UseAuthorization();

app.MapHealthChecks("/api/health").AllowAnonymous();
app.MapControllers();

if (app.Environment.IsDevelopment() && app.Configuration.GetValue("Seed:Enabled", true))
{
    await using var scope = app.Services.CreateAsyncScope();
    await scope.ServiceProvider.GetRequiredService<DevelopmentDataSeeder>().SeedAsync(CancellationToken.None);
}

await app.RunAsync();
return 0;
