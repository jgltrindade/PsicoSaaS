using Microsoft.AspNetCore.Http;

namespace PsicoSaaS.Api.Middleware;

/// <summary>
/// Títulos e mensagens em pt-BR para respostas sem corpo geradas pelo pipeline (ex.: 401/403
/// da autorização, 404 de rota). Respostas com detail próprio não são alteradas.
/// </summary>
internal static class ProblemDetailsDefaults
{
    private static readonly Dictionary<int, (string Title, string Detail)> Messages = new()
    {
        [StatusCodes.Status401Unauthorized] = ("Não autenticado", "Entre novamente para continuar."),
        [StatusCodes.Status403Forbidden] = ("Acesso negado", "Você não tem permissão para realizar esta operação."),
        [StatusCodes.Status404NotFound] = ("Não encontrado", "Recurso não encontrado."),
        [StatusCodes.Status429TooManyRequests] = ("Muitas tentativas", "Aguarde um instante e tente novamente."),
    };

    public static void Localize(ProblemDetailsContext context)
    {
        var problem = context.ProblemDetails;
        if (problem.Status is { } status && Messages.TryGetValue(status, out var message) && string.IsNullOrEmpty(problem.Detail))
        {
            problem.Title = message.Title;
            problem.Detail = message.Detail;
        }
    }
}
