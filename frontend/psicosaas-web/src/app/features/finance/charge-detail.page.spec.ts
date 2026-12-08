import { ComponentFixture, TestBed } from '@angular/core/testing';
import { provideRouter } from '@angular/router';
import { of } from 'rxjs';

import { PT_BR_TEST_PROVIDERS } from '../../shared/testing/pt-br-locale';
import { fakeCharge } from './finance-test-data';
import { Charge, Payment } from './finance.models';
import { FinanceService } from './finance.service';
import { ChargeDetailPage } from './charge-detail.page';

const pixPayment = (overrides: Partial<Payment> = {}): Payment => ({
  id: 'pg-1',
  amount: 100,
  method: 'Pix',
  paidOn: '2030-03-04',
  notes: null,
  recordedByName: 'Rafael Souza',
  createdAtUtc: '',
  ...overrides,
});

describe('ChargeDetailPage', () => {
  const service = {
    getCharge: vi.fn(),
    listCharges: vi.fn(),
    registerPayment: vi.fn(),
    cancelCharge: vi.fn(),
    refundCharge: vi.fn(),
    whatsAppMessages: vi.fn(),
    sendWhatsAppReminder: vi.fn(),
  };
  let fixture: ComponentFixture<ChargeDetailPage>;
  let element: HTMLElement;

  beforeEach(() => Object.values(service).forEach((fn) => fn.mockReset()));

  const text = () => (element.textContent ?? '').replace(/ /g, ' ').replace(/\s+/g, ' ');

  async function render(charge: Charge, patientCharges: Charge[] = [charge]): Promise<void> {
    service.getCharge.mockReturnValue(of(charge));
    service.listCharges.mockReturnValue(of({ items: patientCharges, page: 1, pageSize: 100, totalCount: patientCharges.length }));
    service.whatsAppMessages.mockReturnValue(of({ items: [], page: 1, pageSize: 10, totalCount: 0 }));
    await TestBed.configureTestingModule({
      imports: [ChargeDetailPage],
      providers: [provideRouter([]), { provide: FinanceService, useValue: service }, ...PT_BR_TEST_PROVIDERS],
    }).compileComponents();
    fixture = TestBed.createComponent(ChargeDetailPage);
    fixture.componentRef.setInput('id', charge.id);
    fixture.detectChanges();
    await fixture.whenStable();
    fixture.detectChanges();
    element = fixture.nativeElement as HTMLElement;
  }

  function type(selector: string, value: string): void {
    const field = element.querySelector<HTMLInputElement | HTMLTextAreaElement>(selector)!;
    field.value = value;
    field.dispatchEvent(new Event('input'));
    fixture.detectChanges();
  }

  it('sugere o saldo como valor do pagamento e envia o lançamento', async () => {
    service.registerPayment.mockReturnValue(of(fakeCharge({ status: 'Paid', paidAmount: 250, balance: 0 })));
    await render(fakeCharge());

    const amount = element.querySelector<HTMLInputElement>('[data-testid="payment-amount"]')!;
    expect(amount.value).toBe('250');

    type('[data-testid="payment-amount"]', '100');
    element.querySelector<HTMLButtonElement>('[data-testid="register-payment"]')!.click();

    expect(service.registerPayment).toHaveBeenCalledWith('c-1', expect.objectContaining({ amount: 100, method: 'Pix' }));
  });

  it('mostra quanto vai restar e a forma escolhida nos botões', async () => {
    service.registerPayment.mockReturnValue(of(fakeCharge()));
    await render(fakeCharge());

    expect(element.querySelector('[data-testid="payment-hint"]')?.textContent).toContain('a cobrança fica paga');
    type('[data-testid="payment-amount"]', '100');
    expect(element.querySelector('[data-testid="payment-hint"]')?.textContent?.replace(/ /g, ' ')).toContain('Restarão R$ 150,00 em aberto.');
    expect(element.querySelector('[data-testid="register-payment"]')?.textContent?.replace(/ /g, ' ')).toContain('Registrar R$ 100,00');

    element.querySelector<HTMLButtonElement>('[data-testid="method-Cash"] button')!.click();
    fixture.detectChanges();
    element.querySelector<HTMLButtonElement>('[data-testid="register-payment"]')!.click();
    expect(service.registerPayment).toHaveBeenCalledWith('c-1', expect.objectContaining({ amount: 100, method: 'Cash' }));
  });

  it('não envia pagamento acima do saldo', async () => {
    await render(fakeCharge({ status: 'PartiallyPaid', paidAmount: 200, balance: 50 }));

    type('[data-testid="payment-amount"]', '60');
    element.querySelector<HTMLButtonElement>('[data-testid="register-payment"]')!.click();
    fixture.detectChanges();

    expect(service.registerPayment).not.toHaveBeenCalled();
    expect(text()).toContain('O valor não pode ultrapassar o saldo.');
  });

  it('oferece cancelamento sem pagamentos e a área de estorno quando há pagamentos', async () => {
    await render(fakeCharge());
    expect(element.querySelector('[data-testid="cancel-area"]')).not.toBeNull();
    expect(element.querySelector('[data-testid="refund-area"]')).toBeNull();

    TestBed.resetTestingModule();
    await render(fakeCharge({ status: 'Paid', paidAmount: 250, balance: 0, payments: [pixPayment({ amount: 250 })] }));
    expect(element.querySelector('[data-testid="cancel-area"]')).toBeNull();
    expect(element.querySelector('[data-testid="refund-area"]')).not.toBeNull();
    expect(text()).toContain('Registrar estorno de R$ 250,00');
    expect(element.querySelector('[data-testid="register-payment"]')).toBeNull();
  });

  it('cancela com motivo', async () => {
    service.cancelCharge.mockReturnValue(of(fakeCharge({ status: 'Cancelled', balance: 0, statusReason: 'Sessão não realizada' })));
    await render(fakeCharge());

    element.querySelector<HTMLButtonElement>('[data-testid="confirm-cancel"]')!.click();
    expect(service.cancelCharge).not.toHaveBeenCalled();

    type('[data-testid="cancel-reason"]', 'Sessão não realizada');
    element.querySelector<HTMLButtonElement>('[data-testid="confirm-cancel"]')!.click();
    expect(service.cancelCharge).toHaveBeenCalledWith('c-1', 'Sessão não realizada');
  });

  it('estorno exige motivo e confirmação', async () => {
    const partial = fakeCharge({ status: 'PartiallyPaid', paidAmount: 100, balance: 150, payments: [pixPayment()] });
    service.refundCharge.mockReturnValue(of({ ...partial, status: 'Refunded', balance: 0, statusReason: 'Valor devolvido' }));
    await render(partial);

    expect(text()).toContain('Confirmo que R$ 100,00 foram devolvidos ao paciente e que os R$ 150,00 em aberto deixarão de ser cobrados.');
    const confirm = element.querySelector<HTMLButtonElement>('[data-testid="confirm-refund"]')!;
    confirm.click();
    fixture.detectChanges();
    expect(service.refundCharge).not.toHaveBeenCalled();

    type('[data-testid="refund-reason"]', 'Valor devolvido');
    confirm.click();
    fixture.detectChanges();
    expect(service.refundCharge).not.toHaveBeenCalled();
    expect(text()).toContain('Marque a confirmação');

    element.querySelector<HTMLInputElement>('[data-testid="refund-confirm"] input')!.click();
    fixture.detectChanges();
    confirm.click();
    fixture.detectChanges();
    expect(service.refundCharge).toHaveBeenCalledWith('c-1', 'Valor devolvido');
    expect(element.querySelector('[data-testid="charge-status"]')?.textContent).toContain('Estornada');
    expect(element.querySelector('[data-testid="charge-status-reason"]')?.textContent).toContain('Valor devolvido');
  });

  it('exibe situação, saldo e o pagamento no histórico', async () => {
    await render(fakeCharge({ status: 'Overdue', paidAmount: 100, balance: 150, payments: [pixPayment()] }));

    expect(element.querySelector('[data-testid="charge-status"]')?.textContent).toContain('Vencida há');
    expect(text()).toContain('Parcialmente paga');
    expect(element.querySelector('[data-testid="charge-balance"]')?.textContent).toContain('150,00');
    const payment = element.querySelector('[data-testid="timeline-payment"]')?.textContent?.replace(/ /g, ' ');
    expect(payment).toContain('R$ 100,00 · PIX');
    expect(payment).toContain('Lançado por Rafael Souza · saldo passou para R$ 150,00');
    expect(element.querySelector('[data-testid="timeline-now"]')?.textContent?.replace(/ /g, ' ')).toContain('Faltam R$ 150,00');
  });

  it('mostra o total em aberto do paciente e marca a cobrança atual', async () => {
    const current = fakeCharge({ status: 'PartiallyPaid', paidAmount: 100, balance: 150 });
    const others = [
      fakeCharge({ id: 'c-2', status: 'Overdue', balance: 250, appointmentStartsAtUtc: '2030-02-25T20:00:00Z' }),
      fakeCharge({ id: 'c-3', status: 'Paid', paidAmount: 250, balance: 0, appointmentStartsAtUtc: '2030-02-18T20:00:00Z' }),
    ];
    await render(current, [current, ...others]);

    expect(service.listCharges).toHaveBeenCalledWith(expect.objectContaining({ patientId: 'p-1' }));
    expect(element.querySelector('[data-testid="patient-open-total"]')?.textContent).toContain('400,00');
    expect(text()).toContain('1 cobrança vencida');
    const items = element.querySelectorAll('[data-testid="patient-charges"] li a');
    expect(items.length).toBe(3);
    expect(items[0].getAttribute('aria-current')).toBe('page');
    expect(items[0].textContent).toContain('· esta');
  });

  it('mostra o motivo de uma cobrança cancelada', async () => {
    await render(fakeCharge({ status: 'Cancelled', balance: 0, statusReason: 'Cancelada automaticamente: a consulta foi cancelada.' }));

    expect(element.querySelector('[data-testid="charge-status-reason"]')?.textContent).toContain('consulta foi cancelada');
    expect(element.querySelector('[data-testid="cancel-area"]')).toBeNull();
    expect(element.querySelector('[data-testid="timeline-closed"]')?.textContent).toContain('Cobrança cancelada');
  });

  it('não exibe motivo quando não há', async () => {
    await render(fakeCharge({}));
    expect(element.querySelector('[data-testid="charge-status-reason"]')).toBeNull();
  });

  it('recarrega ao abrir outra cobrança na mesma rota', async () => {
    await render(fakeCharge());
    service.getCharge.mockReturnValue(of(fakeCharge({ id: 'c-2', patientName: 'Outra Paciente' })));

    fixture.componentRef.setInput('id', 'c-2');
    fixture.detectChanges();
    await fixture.whenStable();
    fixture.detectChanges();

    expect(service.getCharge).toHaveBeenLastCalledWith('c-2');
    expect(service.whatsAppMessages).toHaveBeenLastCalledWith(expect.objectContaining({ chargeId: 'c-2' }));
    expect(text()).toContain('Outra Paciente');
  });
});
