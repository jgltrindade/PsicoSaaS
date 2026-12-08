import { HttpErrorResponse } from '@angular/common/http';
import { ComponentFixture, TestBed } from '@angular/core/testing';
import { MatSnackBar } from '@angular/material/snack-bar';
import { provideRouter } from '@angular/router';
import { Subject, of, throwError } from 'rxjs';

import { toApiError } from '../../core/http/api-error';
import { addDays, todayKey } from '../../core/time/sao-paulo-time';
import { PT_BR_TEST_PROVIDERS } from '../../shared/testing/pt-br-locale';
import { PatientsService } from '../patients/patients.service';
import { fakeCharge, fakeSummary } from './finance-test-data';
import { ChargeListQuery } from './finance.models';
import { FINANCE_VIEW_KEY, FinancePage } from './finance.page';
import { FinanceService } from './finance.service';
import { WhatsAppMessage } from './whatsapp.models';

const page = <T>(items: T[]) => of({ items, page: 1, pageSize: 20, totalCount: items.length });

describe('FinancePage', () => {
  const today = todayKey();
  const overdueCharge = fakeCharge({
    id: 'c-late',
    patientName: 'Tiago Moreira',
    dueDate: addDays(today, -24),
    status: 'Overdue',
  });
  const service = {
    summary: vi.fn(),
    monthlyTotals: vi.fn(),
    listCharges: vi.fn(),
    listPayments: vi.fn(),
    sendWhatsAppReminder: vi.fn(),
  };
  const snackAction = new Subject<void>();
  const snackBar = { open: vi.fn(() => ({ onAction: () => snackAction })) };
  let fixture: ComponentFixture<FinancePage>;
  let element: HTMLElement;

  beforeEach(() => {
    Object.values(service).forEach((fn) => fn.mockReset());
    snackBar.open.mockClear();
    localStorage.removeItem(FINANCE_VIEW_KEY);
    Element.prototype.scrollIntoView = vi.fn(); // ausente no jsdom
  });

  const norm = (value: string | null | undefined) => (value ?? '').replace(/ /g, ' ').replace(/\s+/g, ' ');
  const text = () => norm(element.textContent);
  const textOf = (selector: string) => norm(element.querySelector(selector)!.textContent);
  const lastListQuery = (): ChargeListQuery => service.listCharges.mock.calls.at(-1)![0] as ChargeListQuery;
  const click = (selector: string) => {
    element.querySelector<HTMLElement>(selector)!.click();
    fixture.detectChanges();
  };

  async function render(): Promise<void> {
    service.summary.mockReturnValue(of(fakeSummary()));
    service.monthlyTotals.mockReturnValue(of([{ month: `${today.slice(0, 7)}-01`, received: 4320, billed: 5138 }]));
    service.listCharges.mockReturnValue(page([overdueCharge]));
    service.listPayments.mockReturnValue(page([]));
    await TestBed.configureTestingModule({
      imports: [FinancePage],
      providers: [
        provideRouter([]),
        { provide: FinanceService, useValue: service },
        { provide: PatientsService, useValue: { professionals: () => of([{ userId: 'u-psi', fullName: 'Rafael Souza' }]) } },
        { provide: MatSnackBar, useValue: snackBar },
        ...PT_BR_TEST_PROVIDERS,
      ],
    }).compileComponents();
    fixture = TestBed.createComponent(FinancePage);
    fixture.detectChanges();
    await fixture.whenStable();
    fixture.detectChanges();
    element = fixture.nativeElement as HTMLElement;
  }

  it('mostra o saldo a receber com as faixas de atraso, o recebido por forma e o faturado do mês', async () => {
    await render();

    const receivable = textOf('[data-testid="receivable"]');
    expect(receivable).toContain('4 cobranças de 2 pacientes');
    expect(receivable).toContain('R$ 950,00');
    expect(element.querySelector('[data-testid="aging-late8To30"]')!.textContent).toContain('1 vencida');
    expect(text()).toContain('PIX R$ 3.640 · Crédito R$ 680');
    expect(textOf('[data-testid="kpi-billed"]')).toContain('R$ 5.138,00');
    expect(text()).toContain('3 vencidas · R$ 700,00');
  });

  it('lista as vencidas da mais antiga para a mais recente em "Para cobrar hoje"', async () => {
    await render();

    expect(service.listCharges).toHaveBeenCalledWith(expect.objectContaining({ status: 'Overdue', sort: 'DueDateAsc', page: 1 }));
    const dueToday = textOf('[data-testid="due-today"]');
    expect(dueToday).toContain('Tiago Moreira');
    expect(dueToday).toContain('há 24 dias');
    expect(element.querySelector('[data-testid="due-today"] a')!.getAttribute('href')).toBe('/financeiro/cobrancas/c-late');
  });

  it('filtra a lista pela faixa clicada e remove o filtro no segundo clique', async () => {
    await render();

    click('[data-testid="aging-late8To30"]');
    expect(lastListQuery()).toEqual(
      expect.objectContaining({ open: true, dueFrom: addDays(today, -30), dueTo: addDays(today, -8), sort: 'DueDateAsc', page: 1 }),
    );
    expect(element.querySelector('[data-testid="aging-late8To30"]')!.getAttribute('aria-pressed')).toBe('true');
    expect(element.querySelector('[data-testid="aging-chip"]')!.textContent).toContain('Faixa: 8 a 30 dias');

    click('[data-testid="aging-late8To30"]');
    expect(lastListQuery().open).toBeUndefined();
    expect(element.querySelector('[data-testid="aging-chip"]')).toBeNull();
  });

  it('"Ver todas as vencidas" filtra a lista pelas vencidas', async () => {
    await render();

    click('[data-testid="show-overdue"]');

    expect(lastListQuery()).toEqual(expect.objectContaining({ status: 'Overdue', sort: 'DueDateAsc' }));
  });

  it('abre a cobrança pelo botão "Abrir" da linha, não pelo nome do paciente', async () => {
    await render();

    const row = element.querySelector('table tbody tr')!;
    expect(row.querySelector('[data-testid="open-charge"]')!.getAttribute('href')).toBe('/financeiro/cobrancas/c-late');
    expect(row.querySelectorAll('a').length).toBe(1);
  });

  it('busca por paciente após uma pausa na digitação', async () => {
    vi.useFakeTimers();
    try {
      await render();
      const input = element.querySelector<HTMLInputElement>('[data-testid="patient-search"]')!;
      input.value = ' Tiago ';
      input.dispatchEvent(new Event('input'));
      vi.advanceTimersByTime(300);

      expect(lastListQuery()).toEqual(expect.objectContaining({ search: 'Tiago', page: 1 }));
    } finally {
      vi.useRealTimers();
    }
  });

  it('alterna para o quadro e guarda a preferência', async () => {
    await render();

    click('[data-testid="view-board"] button');

    expect(element.querySelector('[data-testid="charge-board"]')).not.toBeNull();
    expect(element.querySelector('[data-testid="status-chips"]')).toBeNull();
    expect(localStorage.getItem(FINANCE_VIEW_KEY)).toBe('board');
  });

  it('gera o lembrete e oferece abrir o WhatsApp no modo demonstração', async () => {
    const open = vi.spyOn(window, 'open').mockReturnValue(null);
    service.sendWhatsAppReminder.mockReturnValue(of({ status: 'Simulated', waMeLink: 'https://wa.me/5511987654321?text=oi' } as WhatsAppMessage));
    await render();

    click('[data-testid="remind"]');

    expect(service.sendWhatsAppReminder).toHaveBeenCalledWith('c-late');
    expect(snackBar.open).toHaveBeenCalledWith(expect.stringContaining('modo demonstração'), 'Abrir no WhatsApp', expect.anything());
    snackAction.next();
    expect(open).toHaveBeenCalledWith('https://wa.me/5511987654321?text=oi', '_blank', 'noopener');
    open.mockRestore();
  });

  it('avisa quando já existe um lembrete igual e oferece abrir a cobrança', async () => {
    const duplicate = new HttpErrorResponse({ status: 422, error: { title: 'Duplicado', code: 'whatsapp.reminder-duplicated' } });
    service.sendWhatsAppReminder.mockReturnValue(throwError(() => toApiError(duplicate)));
    await render();

    click('[data-testid="remind"]');

    expect(snackBar.open).toHaveBeenCalledWith(expect.stringContaining('últimas 24 horas'), 'Ver cobrança', expect.anything());
  });
});
