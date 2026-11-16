namespace PsicoSaaS.Domain.Common;

/// <summary>
/// Marca entidades que pertencem a uma organização (tenant). Todas recebem filtro global
/// de consulta e validação de escrita pelo <c>OrganizationId</c> ativo.
/// </summary>
public interface ITenantOwned
{
    Guid OrganizationId { get; }
}
