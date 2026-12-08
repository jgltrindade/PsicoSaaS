import { ComponentFixture, TestBed } from '@angular/core/testing';
import { provideRouter } from '@angular/router';
import { of } from 'rxjs';

import { PT_BR_TEST_PROVIDERS } from '../../shared/testing/pt-br-locale';
import { BOARD_COLUMN_SIZE, ChargeBoardComponent } from './charge-board.component';
import { fakeCharge } from './finance-test-data';
import { Charge, PaymentListItem } from './finance.models';
import { FinanceService } from './finance.service';

const TODAY = '2030-03-10';
const page = <T>(items: T[], totalCount = items.length) => of({ items, page: 1, pageSize: BOARD_COLUMN_SIZE, totalCount });

describe('ChargeBoardComponent', () => {
  const service = { listCharges: vi.fn(), listPayments: vi.fn() };
  let fixture: ComponentFixture<ChargeBoardComponent>;
  let element: HTMLElement;

  const overdue = fakeCharge({ id: 'c-late', patientName: 'Tiago Moreira', dueDate: '2030-02-14', status: 'Overdue' });
  const tomorrow = fakeCharge({ id: 'c-soon', patientName: 'Helena Duarte', dueDate: '2030-03-11', paidAmount: 100, balance: 150, status: 'PartiallyPaid' });
  const payment: PaymentListItem = {
    id: 'pg-1',
    chargeId: 'c-paid',
    patientId: 'p-9',
    patientName: 'Ana Clara Souza',
    professionalName: 'Rafael Souza',
    amount: 180,
    method: 'Pix',
    paidOn: TODAY,
    chargeStatus: 'Paid',
    chargeBalance: 0,
  };

  beforeEach(async () => {
    Object.values(service).forEach((fn) => fn.mockReset());
    service.listCharges.mockImplementation((query: { status?: string; dueTo?: string }) => {
      if (query.status === 'Overdue') {
        return page<Charge>([overdue], 45);
      }
      return query.dueTo ? page([tomorrow]) : page<Charge>([]);
    });
    service.listPayments.mockReturnValue(page([payment]));
    await TestBed.configureTestingModule({
      imports: [ChargeBoardComponent],
      providers: [provideRouter([]), { provide: FinanceService, useValue: service }, ...PT_BR_TEST_PROVIDERS],
    }).compileComponents();
    fixture = TestBed.createComponent(ChargeBoardComponent);
    fixture.componentRef.setInput('today', TODAY);
    fixture.componentRef.setInput('month', '2030-03-01');
    fixture.componentRef.setInput('professionalUserId', 'u-psi');
    fixture.componentRef.setInput('search', 'a');
    fixture.detectChanges();
    await fixture.whenStable();
    fixture.detectChanges();
    element = fixture.nativeElement as HTMLElement;
  });

  const column = (key: string) => element.querySelector(`[data-testid="column-${key}"]`)!.textContent!.replace(/ /g, ' ').replace(/\s+/g, ' ');

  it('busca cada coluna com os filtros da lista', () => {
    const common = { professionalUserId: 'u-psi', search: 'a', sort: 'DueDateAsc', page: 1, pageSize: BOARD_COLUMN_SIZE };
    expect(service.listCharges).toHaveBeenCalledWith({ ...common, status: 'Overdue' });
    expect(service.listCharges).toHaveBeenCalledWith({ ...common, open: true, dueFrom: TODAY, dueTo: '2030-03-17' });
    expect(service.listCharges).toHaveBeenCalledWith({ ...common, open: true, dueFrom: '2030-03-18' });
    expect(service.listPayments).toHaveBeenCalledWith(
      expect.objectContaining({ from: '2030-03-01', to: '2030-03-31', professionalUserId: 'u-psi', search: 'a' }),
    );
  });

  it('mostra atraso, vencimento próximo, pagamento parcial e pagamentos do mês', () => {
    expect(column('overdue')).toContain('Vencidas · 45');
    expect(column('overdue')).toContain('Há 24 dias · venceu 14/02');
    expect(column('overdue')).toContain('Mostrando 1 de 45');
    expect(column('soon')).toContain('Vence amanhã, 11/03');
    expect(column('soon')).toContain('Pagou R$ 100,00 de R$ 250,00');
    expect(column('later')).toContain('Nenhuma cobrança.');
    expect(column('received')).toContain('Recebido em mar.');
    expect(column('received')).toContain('Hoje · PIX · quitou');
  });

  it('abre a cobrança pelo botão e pede o lembrete só nas vencidas', () => {
    const reminders: Charge[] = [];
    fixture.componentInstance.remind.subscribe((charge) => reminders.push(charge));

    expect(element.querySelector('[data-testid="column-received"] a')!.getAttribute('href')).toBe('/financeiro/cobrancas/c-paid');
    expect(element.querySelectorAll('[data-testid="board-remind"]').length).toBe(1);
    element.querySelector<HTMLButtonElement>('[data-testid="board-remind"]')!.click();

    expect(reminders.map((c) => c.id)).toEqual(['c-late']);
  });
});
