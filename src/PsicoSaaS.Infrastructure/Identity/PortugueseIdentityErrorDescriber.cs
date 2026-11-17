using System.Globalization;
using Microsoft.AspNetCore.Identity;

namespace PsicoSaaS.Infrastructure.Identity;

/// <summary>Mensagens do Identity em português para os erros exibidos ao usuário.</summary>
public sealed class PortugueseIdentityErrorDescriber : IdentityErrorDescriber
{
    private static readonly CultureInfo PtBr = CultureInfo.GetCultureInfo("pt-BR");

    public override IdentityError DefaultError() =>
        Error(nameof(DefaultError), "Ocorreu um erro ao processar a solicitação.");

    public override IdentityError DuplicateEmail(string email) =>
        Error(nameof(DuplicateEmail), "Não foi possível usar este e-mail. Se você já tem conta, entre ou use \"Esqueci minha senha\".");

    public override IdentityError DuplicateUserName(string userName) =>
        Error(nameof(DuplicateUserName), "Não foi possível usar este e-mail. Se você já tem conta, entre ou use \"Esqueci minha senha\".");

    public override IdentityError InvalidEmail(string? email) =>
        Error(nameof(InvalidEmail), "Informe um e-mail válido.");

    public override IdentityError InvalidUserName(string? userName) =>
        Error(nameof(InvalidUserName), "Informe um e-mail válido.");

    public override IdentityError PasswordTooShort(int length) =>
        Error(nameof(PasswordTooShort), string.Format(PtBr, "A senha deve ter pelo menos {0} caracteres.", length));

    public override IdentityError PasswordRequiresDigit() =>
        Error(nameof(PasswordRequiresDigit), "A senha deve conter ao menos um número.");

    public override IdentityError PasswordRequiresLower() =>
        Error(nameof(PasswordRequiresLower), "A senha deve conter ao menos uma letra minúscula.");

    public override IdentityError PasswordRequiresUpper() =>
        Error(nameof(PasswordRequiresUpper), "A senha deve conter ao menos uma letra maiúscula.");

    public override IdentityError PasswordRequiresNonAlphanumeric() =>
        Error(nameof(PasswordRequiresNonAlphanumeric), "A senha deve conter ao menos um caractere especial.");

    public override IdentityError PasswordRequiresUniqueChars(int uniqueChars) =>
        Error(nameof(PasswordRequiresUniqueChars), string.Format(PtBr, "A senha deve conter ao menos {0} caracteres diferentes.", uniqueChars));

    private static IdentityError Error(string code, string description) => new() { Code = code, Description = description };
}
