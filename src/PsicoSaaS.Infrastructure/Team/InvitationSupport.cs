using System.Globalization;
using System.Security.Cryptography;
using System.Text;
using Microsoft.IdentityModel.Tokens;
using PsicoSaaS.Domain.Enums;

namespace PsicoSaaS.Infrastructure.Team;

public sealed class InvitationOptions
{
    public const string SectionName = "Invitations";

    public int LifespanDays { get; set; } = 7;
}

/// <summary>Token do convite: 256 bits aleatórios no link; no banco, apenas o SHA-256 (hex).</summary>
internal static class InvitationTokens
{
    public static string Generate() => Base64UrlEncoder.Encode(RandomNumberGenerator.GetBytes(32));

    public static string Hash(string token) =>
        Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(token.Trim())));
}

internal static class InvitationEmail
{
    private static readonly Dictionary<OrganizationRole, string> RoleLabels = new()
    {
        [OrganizationRole.Owner] = "Proprietário(a)",
        [OrganizationRole.ClinicAdmin] = "Administração",
        [OrganizationRole.Psychologist] = "Psicólogo(a)",
        [OrganizationRole.Receptionist] = "Recepção",
        [OrganizationRole.Financial] = "Financeiro",
    };

    /// <summary>Mesmo texto para contas novas e existentes: o gestor não sabe qual é o caso.</summary>
    public static string Body(string fullName, string inviterName, string organizationName, IEnumerable<OrganizationRole> roles, Uri link, DateTime expiresAtUtc) =>
        new StringBuilder()
            .AppendLine(CultureInfo.InvariantCulture, $"Olá, {fullName}.")
            .AppendLine()
            .AppendLine(CultureInfo.InvariantCulture,
                $"{inviterName} convidou você para participar de \"{organizationName}\" no PsicoSaaS ({string.Join(", ", roles.Select(r => RoleLabels[r]))}).")
            .AppendLine()
            .AppendLine("Para aceitar, abra o link abaixo:")
            .AppendLine(link.ToString())
            .AppendLine()
            .AppendLine("Se você já tem conta no PsicoSaaS com este e-mail, basta confirmar sua senha. Caso contrário, você criará a sua senha ao aceitar.")
            .AppendLine(CultureInfo.InvariantCulture, $"O convite expira em {expiresAtUtc:yyyy-MM-dd HH:mm} (UTC) e só pode ser usado uma vez.")
            .Append("Se não esperava este convite, ignore esta mensagem.")
            .ToString();
}
