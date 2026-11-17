using Microsoft.AspNetCore.Diagnostics;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using PsicoSaaS.Application.Abstractions;
using PsicoSaaS.Application.Auditing;
using PsicoSaaS.Application.Auth;
using PsicoSaaS.Domain.Exceptions;

namespace PsicoSaaS.Api.Middleware;

/// <summary>
/// Converte exceções esperadas em Problem Details com mensagens em pt-BR. Exceções
/// inesperadas recebem resposta genérica (sem stack trace nem detalhes internos).
/// </summary>
internal sealed partial class ApiExceptionHandler(
    IProblemDetailsService problemDetailsService,
    ILogger<ApiExceptionHandler> logger) : IExceptionHandler
{
    public async ValueTask<bool> TryHandleAsync(HttpContext httpContext, Exception exception, CancellationToken cancellationToken)
    {
        var (status, title, detail) = exception switch
        {
            AuthenticationFailedException e => (StatusCodes.Status401Unauthorized, "Não autenticado", e.Message),
            ForbiddenAccessException e => (StatusCodes.Status403Forbidden, "Acesso negado", e.Message),
            NotFoundException e => (StatusCodes.Status404NotFound, "Não encontrado", e.Message),

            // Violação de isolamento responde como 404 para não revelar recursos de outro tenant.
            TenantIsolationException => (StatusCodes.Status404NotFound, "Não encontrado", "Recurso não encontrado."),
            BusinessRuleException e => (StatusCodes.Status422UnprocessableEntity, "Regra de negócio violada", e.Message),
            ConcurrentRefreshException e => (StatusCodes.Status409Conflict, "Renovação em andamento", e.Message),
            ConcurrencyConflictException e => (StatusCodes.Status409Conflict, "Conflito", e.Message),
            UniqueConstraintViolationException => (StatusCodes.Status409Conflict, "Conflito", "Já existe um registro igual. Recarregue e verifique."),
            DbUpdateConcurrencyException => (StatusCodes.Status409Conflict, "Conflito", "Os dados foram alterados por outra operação. Recarregue e tente novamente."),
            ProtectedContentUnreadableException e => (StatusCodes.Status500InternalServerError, "Conteúdo indisponível", e.Message),
            _ => (StatusCodes.Status500InternalServerError, "Erro interno", "Ocorreu um erro inesperado. Tente novamente."),
        };

        if (exception is TenantIsolationException)
        {
            LogTenantIsolationViolation(logger, httpContext.Request.Method, httpContext.Request.Path);
            await RecordAsync(httpContext, SecurityEventTypes.CrossTenantAttempt, "tentativa de gravar fora da organização ativa");
        }
        else if (exception is ForbiddenAccessException)
        {
            await RecordAsync(httpContext, SecurityEventTypes.AccessDenied, "regra de acesso do recurso");
        }
        else if (status == StatusCodes.Status500InternalServerError && exception is not ProtectedContentUnreadableException)
        {
            // Apenas o tipo da exceção e a rota: mensagens podem conter dados de entrada.
            LogUnhandledException(logger, exception.GetType().FullName ?? exception.GetType().Name, httpContext.Request.Method, httpContext.Request.Path);
        }

        httpContext.Response.StatusCode = status;
        var problem = new ProblemDetails { Status = status, Title = title, Detail = detail };
        if (exception is BusinessRuleException rule)
        {
            problem.Extensions["code"] = rule.Code;
        }

        return await problemDetailsService.TryWriteAsync(new ProblemDetailsContext
        {
            HttpContext = httpContext,
            ProblemDetails = problem,
            Exception = exception,
        });
    }

    private static Task RecordAsync(HttpContext httpContext, string eventType, string reason)
    {
        var tenant = httpContext.RequestServices.GetRequiredService<ITenantContext>().Current;
        return httpContext.RequestServices.GetRequiredService<ISecurityEventRecorder>().RecordAsync(new SecurityEventEntry(
            eventType, tenant?.UserId, tenant?.OrganizationId, Details: $"{httpContext.Request.Method} {httpContext.Request.Path} — {reason}."));
    }

    [LoggerMessage(EventId = 1001, Level = LogLevel.Warning,
        Message = "Tentativa de acesso fora da organização ativa: {Method} {Path}.")]
    private static partial void LogTenantIsolationViolation(ILogger logger, string method, PathString path);

    [LoggerMessage(EventId = 1002, Level = LogLevel.Error,
        Message = "Exceção não tratada {ExceptionType} em {Method} {Path}.")]
    private static partial void LogUnhandledException(ILogger logger, string exceptionType, string method, PathString path);
}
