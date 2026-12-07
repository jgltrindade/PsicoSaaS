namespace PsicoSaaS.Application.Abstractions;

/// <summary>
/// Gravação recusada por restrição de unicidade do banco (ex.: duas requisições simultâneas). Casos de uso
/// tratam as restrições que conhecem pelo nome (<see cref="ConstraintName"/>); as demais viram 409.
/// </summary>
public sealed class UniqueConstraintViolationException : Exception
{
    public UniqueConstraintViolationException()
        : this(string.Empty)
    {
    }

    public UniqueConstraintViolationException(string constraintName)
        : base("Registro duplicado.")
    {
        ConstraintName = constraintName;
    }

    public UniqueConstraintViolationException(string constraintName, Exception innerException)
        : base("Registro duplicado.", innerException)
    {
        ConstraintName = constraintName;
    }

    public string ConstraintName { get; }
}

/// <summary>Outra operação alterou os mesmos dados entre a leitura e a gravação (concorrência otimista → 409).</summary>
public sealed class ConcurrencyConflictException : Exception
{
    public ConcurrencyConflictException()
        : base("Os dados foram alterados por outra operação. Recarregue e tente novamente.")
    {
    }

    public ConcurrencyConflictException(string message)
        : base(message)
    {
    }

    public ConcurrencyConflictException(string message, Exception innerException)
        : base(message, innerException)
    {
    }
}

/// <summary>Nomes das restrições de unicidade que os casos de uso tratam (a configuração do EF usa os mesmos).</summary>
public static class UniqueConstraints
{
    /// <summary>No máximo uma cobrança ativa (não cancelada) por consulta.</summary>
    public const string ActiveChargePerAppointment = "UX_Charges_OrganizationId_ActiveAppointmentId";

    /// <summary>Nome de unidade único na organização.</summary>
    public const string UnitNamePerOrganization = "IX_OrganizationUnits_OrganizationId_Name";

    public const string MindMapPerPatient = "UX_PatientMindMaps_OrganizationId_PatientId";
}
