import { ComponentFixture, TestBed } from '@angular/core/testing';

import { PT_BR_TEST_PROVIDERS } from '../../shared/testing/pt-br-locale';
import { MonthlyTotals } from './finance.models';
import { MonthlyTotalsChartComponent, niceCeiling } from './monthly-totals-chart.component';

describe('MonthlyTotalsChartComponent', () => {
  let fixture: ComponentFixture<MonthlyTotalsChartComponent>;
  let element: HTMLElement;
  const norm = (value: string | null | undefined) => (value ?? '').replace(/ /g, ' ');
  const note = () => norm(element.querySelector('[data-testid="monthly-note"]')!.textContent);

  async function render(totals: MonthlyTotals[], today: string): Promise<void> {
    await TestBed.configureTestingModule({ imports: [MonthlyTotalsChartComponent], providers: [...PT_BR_TEST_PROVIDERS] }).compileComponents();
    fixture = TestBed.createComponent(MonthlyTotalsChartComponent);
    fixture.componentRef.setInput('totals', totals);
    fixture.componentRef.setInput('today', today);
    fixture.detectChanges();
    element = fixture.nativeElement as HTMLElement;
  }

  const totals: MonthlyTotals[] = [
    { month: '2026-10-01', received: 9000, billed: 9500 },
    { month: '2026-11-01', received: 8000, billed: 9800 },
    { month: '2026-12-01', received: 4320, billed: 5138 },
  ];

  it('marca o mês corrente como parcial e calcula a média dos meses fechados', async () => {
    await render(totals, '2026-12-07');

    expect(element.querySelectorAll('rect').length).toBe(6);
    expect(element.querySelector('.month--current')!.textContent!.trim()).toBe('dez*');
    expect(note()).toBe('* Dezembro até hoje. Média recebida nos 2 meses fechados: R$ 8.500,00.');
    expect(norm(element.querySelector('svg')!.getAttribute('aria-label'))).toContain('dezembro de 2026 (até hoje): faturado R$ 5.138,00, recebido R$ 4.320,00');
  });

  it('em meses passados, a média considera todos os meses exibidos', async () => {
    await render(totals.slice(0, 2), '2026-12-07');

    expect(element.querySelector('.month--current')).toBeNull();
    expect(note()).toBe('Média recebida nos 2 meses fechados: R$ 8.500,00.');
  });

  it('usa uma escala redonda acima do maior valor', () => {
    expect(niceCeiling(9800)).toBe(10000);
    expect(niceCeiling(250)).toBe(400);
    expect(niceCeiling(0)).toBe(1000);
    expect(niceCeiling(4600)).toBe(5000);
  });
});
