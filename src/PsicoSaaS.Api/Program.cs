using System.Text.Json.Serialization;
using Microsoft.AspNetCore.Mvc;
using PsicoSaaS.Api.Auth;
using PsicoSaaS.Api.Extensions;
using PsicoSaaS.Api.Middleware;
using PsicoSaaS.Infrastructure;
using PsicoSaaS.Infrastructure.Seeding;

var builder = WebApplication.CreateBuilder(args);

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
