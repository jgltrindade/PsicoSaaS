import { buildChargeTimeline, daysBetween, overdueDays } from './charge-timeline';
import { fakeCharge } from './finance-test-data';
import { Payment } from './finance.models';
import { WhatsAppMessage } from './whatsapp.models';

const payment = (overrides: Partial<Payment>): Payment => ({
  id: 'pg',
  amount: 100,
  method: 'Pix',
  paidOn: '2030-03-03',
  notes: null,
  recordedByName: 'Rafael Souza',
  createdAtUtc: '2030-03-03T15:00:00Z',
  ...overrides,
});

const reminder = (overrides: Partial<WhatsAppMessage> = {}): WhatsAppMessage => ({
  id: 'w-1',
  patientId: 'p-1',
  patientName: 'Paciente Teste',
  chargeId: 'c-1',
  toPhone: '5511987654321',
  provider: 'Demo',
  kind: 'ChargeReminder',
  status: 'Simulated',
  body: 'Lembrete',
  waMeLink: null,
  providerMessageId: null,
  error: null,
  createdByName: 'Carla Mendes',
  createdAtUtc: '2030-03-06T13:12:00Z',
  sentAtUtc: null,
  ...overrides,
});

const normalize = (value: string) => value.replace(/ /g, ' ');

describe('charge timeline', () => {
  it('conta dias corridos e atraso só de cobranças em aberto', () => {
    expect(daysBetween('2030-02-28', '2030-03-02')).toBe(2);
    expect(overdueDays({ status: 'Overdue', dueDate: '2030-03-05' }, '2030-03-07')).toBe(2);
    expect(overdueDays({ status: 'Pending', dueDate: '2030-03-09' }, '2030-03-07')).toBe(0);
    expect(overdueDays({ status: 'Paid', dueDate: '2030-03-01' }, '2030-03-07')).toBe(0);
  });

  it('ordena do mais recente ao mais antigo, com a situação atual no topo', () => {
    const charge = fakeCharge({
      amount: 230,
      paidAmount: 92,
      balance: 138,
      status: 'Overdue',
      dueDate: '2030-03-05',
      createdAtUtc: '2030-03-01T19:50:00Z',
      payments: [payment({ amount: 92 })],
    });

    const events = buildChargeTimeline(charge, [reminder()], '2030-03-07');

    expect(events.map((e) => e.tone)).toEqual(['now', 'reminder', 'due', 'payment', 'created']);
    expect(normalize(events[0].title)).toBe('Faltam R$ 138,00');
    expect(events[0].detail).toBe('Vencida há 2 dias · aguardando o pagamento');
    expect(events[1]).toMatchObject({ dateLabel: '06/03', subLabel: '10:12', detail: 'Gerado por Carla Mendes' });
    expect(normalize(events[2].title)).toBe('Venceu com saldo de R$ 138,00');
    expect(normalize(events[3].pill!)).toBe('R$ 92,00 · PIX');
    expect(normalize(events[3].detail)).toBe('Lançado por Rafael Souza · saldo passou para R$ 138,00');
    expect(events[3].subLabel).toBe('12:00');
    expect(normalize(events[4].title)).toBe('Cobrança criada · R$ 230,00');
  });

  it('calcula o saldo restante a cada pagamento e omite o vencimento quitado antes', () => {
    const charge = fakeCharge({
      amount: 250,
      paidAmount: 250,
      balance: 0,
      status: 'Paid',
      dueDate: '2030-03-05',
      payments: [
        payment({ id: 'b', amount: 150, paidOn: '2030-03-04', createdAtUtc: '' }),
        payment({ id: 'a', amount: 100, paidOn: '2030-03-02', createdAtUtc: '', notes: 'Em dinheiro na recepção' }),
      ],
    });

    const events = buildChargeTimeline(charge, [], '2030-03-10');

    expect(events.map((e) => e.key)).toEqual(['payment-b', 'payment-a', 'created']);
    expect(normalize(events[0].detail)).toBe('Lançado por Rafael Souza · cobrança quitada');
    expect(normalize(events[1].detail)).toBe('Lançado por Rafael Souza · saldo passou para R$ 150,00 · Em dinheiro na recepção');
  });

  it('mostra o estorno com o motivo e não traz situação atual para cobrança paga', () => {
    const refunded = fakeCharge({ status: 'Refunded', paidAmount: 250, balance: 0, statusReason: 'Valor devolvido' });
    const [first] = buildChargeTimeline(refunded, [], '2030-03-01');
    expect(first.tone).toBe('closed');
    expect(normalize(first.title)).toBe('Estorno registrado · R$ 250,00');
    expect(first.detail).toBe('Motivo: Valor devolvido');

    const paid = fakeCharge({ status: 'Paid', paidAmount: 250, balance: 0 });
    expect(buildChargeTimeline(paid, [], '2030-03-01')[0].tone).toBe('created');
  });

  it('cobrança em dia informa o vencimento', () => {
    const events = buildChargeTimeline(fakeCharge({ dueDate: '2030-03-10' }), [], '2030-03-07');
    expect(events[0].detail).toBe('Vence em 10/03/2030');
    expect(buildChargeTimeline(fakeCharge({ dueDate: '2030-03-07' }), [], '2030-03-07')[0].detail).toBe('Vence hoje');
  });
});
