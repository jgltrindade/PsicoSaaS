import { Charge } from './finance.models';

/** Cobrança fictícia para testes unitários. */
export function fakeCharge(overrides: Partial<Charge> = {}): Charge {
  return {
    id: 'c-1',
    appointmentId: 'a-1',
    appointmentStartsAtUtc: '2030-03-04T20:00:00Z',
    patientId: 'p-1',
    patientName: 'Paciente Teste',
    patientPhone: '11987654321',
    professionalName: 'Bruno Costa',
    amount: 250,
    paidAmount: 0,
    balance: 250,
    dueDate: '2030-03-04',
    description: 'Consulta de 04/03/2030',
    status: 'Pending',
    statusReason: null,
    createdAtUtc: '2030-03-01T12:00:00Z',
    payments: [],
    ...overrides,
  };
}
