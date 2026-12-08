import { CurrencyPipe } from '@angular/common';
import { ChangeDetectionStrategy, Component, DestroyRef, computed, effect, inject, input, output, signal, untracked } from '@angular/core';
import { MatButtonModule } from '@angular/material/button';
import { MatProgressBarModule } from '@angular/material/progress-bar';
import { RouterLink } from '@angular/router';
import { Subscription, forkJoin } from 'rxjs';

import { toApiError } from '../../core/http/api-error';
import { addDays, addMonths, dateKeyOf, formatDateKey } from '../../core/time/sao-paulo-time';
import { PagedResult } from '../patients/patients.models';
import { brl, dayMonth, daysAgo, daysBetween, shortMonth } from './finance-format';
import { Charge, ChargeListQuery, PAYMENT_METHOD_SHORT_LABELS, PaymentListItem } from './finance.models';
import { FinanceService } from './finance.service';

/** Cartões por coluna; acima disso a coluna avisa quantos ficaram de fora. */
export const BOARD_COLUMN_SIZE = 30;

interface BoardColumn {
  key: 'overdue' | 'soon' | 'later';
  title: string;
  charges: Charge[];
  total: number;
}

/** Visualização em quadro: vencidas, a vencer em 7 dias, depois, e pagamentos do mês. */
@Component({
  selector: 'app-charge-board',
  imports: [CurrencyPipe, RouterLink, MatButtonModule, MatProgressBarModule],
  templateUrl: './charge-board.component.html',
  styleUrl: './charge-board.component.scss',
  changeDetection: ChangeDetectionStrategy.OnPush,
})
export class ChargeBoardComponent {
  private readonly finance = inject(FinanceService);

  readonly today = input.required<string>();
  /** Mês selecionado (primeiro dia), para a coluna de pagamentos. */
  readonly month = input.required<string>();
  readonly professionalUserId = input<string | null>(null);
  readonly search = input('');
  /** Cobrança com lembrete sendo gerado (botão desabilitado). */
  readonly remindingId = input<string | null>(null);
  readonly remind = output<Charge>();

  protected readonly loading = signal(false);
  protected readonly errorMessage = signal<string | null>(null);
  protected readonly columns = signal<BoardColumn[]>([]);
  protected readonly payments = signal<PagedResult<PaymentListItem> | null>(null);
  protected readonly methodLabels = PAYMENT_METHOD_SHORT_LABELS;

  protected readonly paymentsTitle = computed(() => `Recebido em ${shortMonth(this.month())}.`);
  protected readonly paymentsSum = computed(() => (this.payments()?.items ?? []).reduce((sum, p) => sum + p.amount, 0));

  private subscription?: Subscription;

  constructor() {
    effect(() => {
      const filters = { today: this.today(), month: this.month(), professionalUserId: this.professionalUserId(), search: this.search() };
      untracked(() => this.load(filters));
    });
    inject(DestroyRef).onDestroy(() => this.subscription?.unsubscribe());
  }

  protected dueDay(charge: Charge): string {
    return dayMonth(charge.dueDate);
  }

  protected sum(charges: Charge[]): number {
    return charges.reduce((total, charge) => total + charge.balance, 0);
  }

  protected lateText(charge: Charge): string {
    const days = daysBetween(charge.dueDate, this.today());
    return `${daysAgo(days).replace('há', 'Há')} · venceu ${dayMonth(charge.dueDate)}`;
  }

  protected dueText(charge: Charge): string {
    const days = daysBetween(this.today(), charge.dueDate);
    if (days === 0) {
      return 'Vence hoje';
    }
    if (days === 1) {
      return `Vence amanhã, ${dayMonth(charge.dueDate)}`;
    }
    return `Vence ${formatDateKey(charge.dueDate, { weekday: 'short' }).replace('.', '')}, ${dayMonth(charge.dueDate)}`;
  }

  protected sessionText(charge: Charge): string {
    return `Sessão ${dayMonth(dateKeyOf(charge.appointmentStartsAtUtc))} · ${charge.professionalName}`;
  }

  protected paidPercent(charge: Charge): number {
    return charge.amount > 0 ? Math.round((charge.paidAmount / charge.amount) * 100) : 0;
  }

  protected paymentText(payment: PaymentListItem): string {
    const day = payment.paidOn === this.today() ? 'Hoje' : dayMonth(payment.paidOn);
    const status = payment.chargeBalance === 0 ? 'quitou' : `resta ${brl(payment.chargeBalance)}`;
    return `${day} · ${this.methodLabels[payment.method]} · ${status}`;
  }

  private load(filters: { today: string; month: string; professionalUserId: string | null; search: string }): void {
    this.subscription?.unsubscribe();
    this.loading.set(true);
    this.errorMessage.set(null);
    const { today, month } = filters;
    const common: Pick<ChargeListQuery, 'professionalUserId' | 'search' | 'sort' | 'page' | 'pageSize'> = {
      professionalUserId: filters.professionalUserId,
      search: filters.search,
      sort: 'DueDateAsc',
      page: 1,
      pageSize: BOARD_COLUMN_SIZE,
    };
    this.subscription = forkJoin({
      overdue: this.finance.listCharges({ ...common, status: 'Overdue' }),
      soon: this.finance.listCharges({ ...common, open: true, dueFrom: today, dueTo: addDays(today, 7) }),
      later: this.finance.listCharges({ ...common, open: true, dueFrom: addDays(today, 8) }),
      payments: this.finance.listPayments({
        from: month,
        to: addDays(addMonths(month, 1), -1),
        professionalUserId: filters.professionalUserId,
        search: filters.search,
        page: 1,
        pageSize: BOARD_COLUMN_SIZE,
      }),
    }).subscribe({
      next: ({ overdue, soon, later, payments }) => {
        this.columns.set([
          { key: 'overdue', title: 'Vencidas', charges: overdue.items, total: overdue.totalCount },
          { key: 'soon', title: 'Até 7 dias', charges: soon.items, total: soon.totalCount },
          { key: 'later', title: 'Depois', charges: later.items, total: later.totalCount },
        ]);
        this.payments.set(payments);
        this.loading.set(false);
      },
      error: (error: unknown) => {
        this.loading.set(false);
        this.errorMessage.set(toApiError(error).userMessage);
      },
    });
  }
}
