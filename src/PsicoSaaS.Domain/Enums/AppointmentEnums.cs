namespace PsicoSaaS.Domain.Enums;

public enum AppointmentStatus
{
    Scheduled = 1,
    Confirmed = 2,
    Completed = 3,
    Cancelled = 4,
    NoShow = 5,
}

public enum AppointmentModality
{
    InPerson = 1,
    Online = 2,
}
