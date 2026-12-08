import { Charge, FinanceSummary } from './finance.models';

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

/** Resumo fictício do mês: R$ 950,00 em aberto, R$ 700,00 vencidos em três faixas. */
export function fakeSummary(overrides: Partial<FinanceSummary> = {}): FinanceSummary {
  return {
    from: '2030-03-01',
    to: '2030-03-31',
    receivedInPeriod: 4320,
    billedInPeriod: 5138,
    openBalance: 950,
    overdueBalance: 700,
    openCharges: 4,
    overdueCharges: 3,
    receivedByMethod: [
      { method: 'CreditCard', amount: 680 },
      { method: 'Pix', amount: 3640 },
    ],
    openPatients: 2,
    aging: {
      notDue: { balance: 250, charges: 1 },
      late1To7: { balance: 200, charges: 1 },
      late8To30: { balance: 250, charges: 1 },
      late31Plus: { balance: 250, charges: 1 },
    },
    ...overrides,
  };
}
