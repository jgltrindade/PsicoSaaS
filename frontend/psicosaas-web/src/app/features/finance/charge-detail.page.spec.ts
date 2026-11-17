import { ComponentFixture, TestBed } from '@angular/core/testing';
import { provideRouter } from '@angular/router';
import { of } from 'rxjs';

import { PT_BR_TEST_PROVIDERS } from '../../shared/testing/pt-br-locale';
import { fakeCharge } from './finance-test-data';
import { Charge } from './finance.models';
import { FinanceService } from './finance.service';
import { ChargeDetailPage } from './charge-detail.page';

describe('ChargeDetailPage', () => {
  const service = {
    getCharge: vi.fn(),
    registerPayment: vi.fn(),
    cancelCharge: vi.fn(),
    refundCharge: vi.fn(),
    whatsAppMessages: vi.fn(),
    sendWhatsAppReminder: vi.fn(),
  };
  let fixture: ComponentFixture<ChargeDetailPage>;
  let element: HTMLElement;

  beforeEach(() => Object.values(service).forEach((fn) => fn.mockReset()));

  async function render(charge: Charge): Promise<void> {
    service.getCharge.mockReturnValue(of(charge));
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

  it('sugere o saldo como valor do pagamento e envia o lançamento', async () => {
    service.registerPayment.mockReturnValue(of(fakeCharge({ status: 'Paid', paidAmount: 250, balance: 0 })));
    await render(fakeCharge());

    const amount = element.querySelector<HTMLInputElement>('[data-testid="payment-amount"]')!;
    expect(amount.value).toBe('250');

    amount.value = '100';
    amount.dispatchEvent(new Event('input'));
    element.querySelector<HTMLButtonElement>('[data-testid="register-payment"]')!.click();

    expect(service.registerPayment).toHaveBeenCalledWith('c-1', expect.objectContaining({ amount: 100, method: 'Pix' }));
  });

  it('não envia pagamento acima do saldo', async () => {
    await render(fakeCharge({ status: 'PartiallyPaid', paidAmount: 200, balance: 50 }));

    const amount = element.querySelector<HTMLInputElement>('[data-testid="payment-amount"]')!;
    amount.value = '60';
    amount.dispatchEvent(new Event('input'));
    element.querySelector<HTMLButtonElement>('[data-testid="register-payment"]')!.click();
    fixture.detectChanges();

    expect(service.registerPayment).not.toHaveBeenCalled();
    expect(element.textContent).toContain('O valor não pode ultrapassar o saldo.');
  });

  it('oferece cancelamento sem pagamentos e estorno quando há pagamentos', async () => {
    await render(fakeCharge());
    expect(element.textContent).toContain('Cancelar cobrança');
    expect(element.textContent).not.toContain('Registrar estorno');

    TestBed.resetTestingModule();
    await render(fakeCharge({ status: 'Paid', paidAmount: 250, balance: 0, payments: [] }));
    expect(element.textContent).not.toContain('Cancelar cobrança');
    expect(element.textContent).toContain('Registrar estorno');
    expect(element.querySelector('[data-testid="register-payment"]')).toBeNull();
  });

  it('exibe situação, saldo e lançamentos', async () => {
    await render(
      fakeCharge({
        status: 'Overdue',
        paidAmount: 100,
        balance: 150,
        payments: [{ id: 'pg-1', amount: 100, method: 'Pix', paidOn: '2030-03-04', notes: null, recordedByName: 'Rafael Souza', createdAtUtc: '' }],
      }),
    );

    expect(element.querySelector('[data-testid="charge-status"]')?.textContent).toContain('Vencida');
    expect(element.querySelector('[data-testid="charge-balance"]')?.textContent).toContain('150,00');
    expect(element.textContent).toContain('PIX');
    expect(element.textContent).toContain('Lançado por Rafael Souza');
  });

  it('mostra o motivo de uma cobrança cancelada junto com a consulta', async () => {
    await render(fakeCharge({ status: 'Cancelled', balance: 0, statusReason: 'Cancelada automaticamente: a consulta foi cancelada.' }));

    expect(element.querySelector('[data-testid="charge-status-reason"]')?.textContent).toContain('consulta foi cancelada');
  });

  it('não exibe motivo quando não há', async () => {
    await render(fakeCharge({}));
    expect(element.querySelector('[data-testid="charge-status-reason"]')).toBeNull();
  });
});
