import { PatientListItem, PatientSummary } from '../patients.models';

/** "Agora" fixo dos testes: terça, 08/12/2026, 10:00 em São Paulo. */
export const NOW = new Date('2026-12-08T13:00:00Z');

/** Paciente ativo com consulta marcada para quinta (10/12) às 14:00 de São Paulo. */
export function patientItem(overrides: Partial<PatientListItem> = {}): PatientListItem {
  return {
    id: 'p-1',
    fullName: 'Mariana Alves',
    phone: '11987650001',
    email: null,
    status: 'Active',
    professionals: [{ userId: 'u-1', fullName: 'Ana Ribeiro' }],
    isNew: false,
    followUp: 'Scheduled',
    nextAppointment: { appointmentId: 'a-9', startsAtUtc: '2026-12-10T17:00:00Z', professionalUserId: 'u-1', sessionNumber: 12 },
    lastCompletedAtUtc: '2026-12-03T17:00:00Z',
    missedSinceLast: null,
    rhythm: 'Weekly',
    balance: null,
    ...overrides,
  };
}

export function patientSummary(overrides: Partial<PatientSummary> = {}): PatientSummary {
  return {
    total: 40,
    active: 32,
    inactive: 8,
    today: 3,
    next7Days: 14,
    noReturn: 6,
    noReturnOver30Days: 2,
    new: 4,
    noProfessional: 1,
    overdue: null,
    overdueAmount: null,
    ...overrides,
  };
}
