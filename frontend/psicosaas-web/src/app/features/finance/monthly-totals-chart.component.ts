import { ChangeDetectionStrategy, Component, computed, input } from '@angular/core';

import { formatDateKey, startOfMonth } from '../../core/time/sao-paulo-time';
import { brl, shortMonth } from './finance-format';
import { MonthlyTotals } from './finance.models';

const LEFT = 40;
const RIGHT = 510;
const BASELINE = 180;
const TOP = 20;
const BAR = 24;

interface BarGroup {
  month: string;
  label: string;
  center: number;
  billed: { y: number; height: number };
  received: { y: number; height: number };
  title: string;
  partial: boolean;
}

/** Barras de faturado x recebido por mês; o mês corrente aparece marcado como parcial. */
@Component({
  selector: 'app-monthly-totals-chart',
  template: `
    <section class="chart" aria-labelledby="grafico-mensal">
      <div class="chart__header">
        <h2 id="grafico-mensal" class="chart__title">Recebido e faturado · {{ totals().length }} meses</h2>
        <div class="chart__legend" aria-hidden="true">
          <span><span class="swatch swatch--billed"></span>Faturado</span>
          <span><span class="swatch swatch--received"></span>Recebido</span>
        </div>
      </div>
      <div class="chart__body">
        <svg role="img" [attr.aria-label]="description()" viewBox="0 0 520 210" data-testid="monthly-chart">
          <line class="axis" [attr.x1]="left" [attr.x2]="right" [attr.y1]="baseline" [attr.y2]="baseline" />
          @for (tick of ticks(); track tick.y) {
            <line class="grid" [attr.x1]="left" [attr.x2]="right" [attr.y1]="tick.y" [attr.y2]="tick.y" />
            <text class="tick" x="0" [attr.y]="tick.y + 4">{{ tick.label }}</text>
          }
          @for (group of groups(); track group.month) {
            <g>
              <title>{{ group.title }}</title>
              <rect class="bar--billed" [attr.x]="group.center - bar - 2" [attr.y]="group.billed.y" [attr.width]="bar" [attr.height]="group.billed.height" rx="3" />
              <rect class="bar--received" [attr.x]="group.center + 2" [attr.y]="group.received.y" [attr.width]="bar" [attr.height]="group.received.height" rx="3" />
            </g>
            <text class="month" [class.month--current]="group.partial" [attr.x]="group.center" y="200" text-anchor="middle">
              {{ group.label }}{{ group.partial ? '*' : '' }}
            </text>
          }
        </svg>
      </div>
      <p class="chart__note" data-testid="monthly-note">{{ note() }}</p>
    </section>
  `,
  styles: `
    :host {
      display: block;
      // Par validado para daltonismo e contraste sobre o card (#fffdf8).
      --finance-billed: #cf8034;
      --finance-received: #1a7d5e;
    }
    .chart {
      display: flex;
      flex-direction: column;
      gap: 12px;
      height: 100%;
      box-sizing: border-box;
      padding: 20px 24px;
      border: 1px solid var(--app-line);
      border-radius: var(--app-radius);
      background: var(--app-card);
    }
    .chart__header {
      display: flex;
      flex-wrap: wrap;
      gap: 8px;
      align-items: center;
      justify-content: space-between;
    }
    .chart__title {
      margin: 0;
      font-family: var(--app-font-serif);
      font-weight: 400;
      font-size: 1.75rem;
      line-height: 1.15;
    }
    .chart__legend {
      display: flex;
      gap: 14px;
      font: var(--mat-sys-body-small);
      color: var(--mat-sys-on-surface-variant);
    }
    .chart__legend > span {
      display: flex;
      align-items: center;
      gap: 6px;
    }
    .swatch {
      width: 10px;
      height: 10px;
      border-radius: 2px;
    }
    .swatch--billed,
    .bar--billed {
      background: var(--finance-billed);
      fill: var(--finance-billed);
    }
    .swatch--received,
    .bar--received {
      background: var(--finance-received);
      fill: var(--finance-received);
    }
    .chart__body {
      flex: 1 1 auto;
      display: flex;
      align-items: center;
    }
    svg {
      width: 100%;
      height: auto;
    }
    .axis {
      stroke: var(--mat-sys-outline-variant);
    }
    .grid {
      stroke: var(--app-line-soft);
    }
    .tick {
      font-family: var(--app-font-mono);
      font-size: 10px;
      fill: var(--mat-sys-on-surface-variant);
    }
    .month {
      font-size: 12px;
      fill: var(--mat-sys-on-surface-variant);
    }
    .month--current {
      fill: var(--mat-sys-on-surface);
      font-weight: 500;
    }
    .chart__note {
      margin: 0;
      font: var(--mat-sys-body-small);
      color: var(--mat-sys-on-surface-variant);
    }
  `,
  changeDetection: ChangeDetectionStrategy.OnPush,
})
export class MonthlyTotalsChartComponent {
  readonly totals = input.required<MonthlyTotals[]>();
  /** Hoje (yyyy-MM-dd), para marcar o mês ainda em andamento. */
  readonly today = input.required<string>();

  protected readonly left = LEFT;
  protected readonly right = RIGHT;
  protected readonly baseline = BASELINE;
  protected readonly bar = BAR;

  /** Topo da escala: um valor "redondo" acima do maior mês. */
  private readonly scaleMax = computed(() => niceCeiling(Math.max(0, ...this.totals().flatMap((t) => [t.billed, t.received]))));

  protected readonly ticks = computed(() => {
    const max = this.scaleMax();
    const compact = new Intl.NumberFormat('pt-BR', { notation: 'compact' });
    return [max / 2, max].map((value) => ({ y: this.y(value), label: compact.format(value) }));
  });

  protected readonly groups = computed<BarGroup[]>(() => {
    const totals = this.totals();
    const width = (RIGHT - LEFT) / Math.max(totals.length, 1);
    const current = startOfMonth(this.today());
    return totals.map((t, i) => {
      const partial = t.month === current;
      const name = formatDateKey(t.month, { month: 'long', year: 'numeric' });
      return {
        month: t.month,
        label: shortMonth(t.month),
        center: LEFT + width * (i + 0.5),
        billed: this.barOf(t.billed),
        received: this.barOf(t.received),
        title: `${name}${partial ? ' (até hoje)' : ''}: faturado ${brl(t.billed)}, recebido ${brl(t.received)}`,
        partial,
      };
    });
  });

  protected readonly description = computed(() => {
    const groups = this.groups();
    if (groups.length === 0) {
      return 'Sem dados de faturamento.';
    }
    return `Faturado e recebido por mês. ${groups.map((g) => g.title).join('. ')}.`;
  });

  protected readonly note = computed(() => {
    const totals = this.totals();
    const closed = totals.filter((t) => t.month !== startOfMonth(this.today()));
    const average = closed.length ? closed.reduce((sum, t) => sum + t.received, 0) / closed.length : 0;
    const months = closed.length === 1 ? 'no mês fechado' : `nos ${closed.length} meses fechados`;
    const partial = this.groups().find((g) => g.partial);
    const prefix = partial ? `* ${capitalize(formatDateKey(partial.month, { month: 'long' }))} até hoje. ` : '';
    return closed.length ? `${prefix}Média recebida ${months}: ${brl(average)}.` : prefix.trim();
  });

  private y(value: number): number {
    return BASELINE - (value / this.scaleMax()) * (BASELINE - TOP);
  }

  private barOf(value: number): { y: number; height: number } {
    const y = this.y(value);
    return { y, height: BASELINE - y };
  }
}

/** Menor valor 1, 2 ou 5 × 10ⁿ (dobrado, para ter duas linhas de grade redondas) acima de `value`. */
export function niceCeiling(value: number): number {
  if (value <= 0) {
    return 1000;
  }
  const half = value / 2;
  const magnitude = 10 ** Math.floor(Math.log10(half));
  const step = [1, 2, 2.5, 5, 10].map((m) => m * magnitude).find((candidate) => candidate >= half) ?? 10 * magnitude;
  return step * 2;
}

function capitalize(text: string): string {
  return text.charAt(0).toUpperCase() + text.slice(1);
}
