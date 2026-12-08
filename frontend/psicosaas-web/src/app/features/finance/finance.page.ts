import { CurrencyPipe } from '@angular/common';
import { ChangeDetectionStrategy, Component, DestroyRef, ElementRef, OnInit, computed, inject, signal, viewChild } from '@angular/core';
import { takeUntilDestroyed } from '@angular/core/rxjs-interop';
import { MatButtonModule } from '@angular/material/button';
import { MatButtonToggleModule } from '@angular/material/button-toggle';
import { MatChipsModule } from '@angular/material/chips';
import { MatDialog } from '@angular/material/dialog';
import { MatFormFieldModule } from '@angular/material/form-field';
import { MatIconModule } from '@angular/material/icon';
import { MatInputModule } from '@angular/material/input';
import { MatPaginatorIntl, MatPaginatorModule, PageEvent } from '@angular/material/paginator';
import { MatProgressBarModule } from '@angular/material/progress-bar';
import { MatSelectModule } from '@angular/material/select';
import { MatSnackBar } from '@angular/material/snack-bar';
import { MatTableModule } from '@angular/material/table';
import { Router, RouterLink } from '@angular/router';
import { Subject, Subscription, forkJoin, debounceTime, distinctUntilChanged } from 'rxjs';

import { toApiError } from '../../core/http/api-error';
import { addDays, addMonths, dateKeyOf, formatDateKey, startOfMonth, todayKey } from '../../core/time/sao-paulo-time';
import { DateOnlyPipe } from '../../shared/format.pipes';
import { PtBrPaginatorIntl } from '../../shared/paginator-intl';
import { PatientsService } from '../patients/patients.service';
import { Professional } from '../patients/patients.models';
import { ChargeBoardComponent } from './charge-board.component';
import { brlWhole, dayMonth, daysAgo, daysBetween, plural } from './finance-format';
import {
  AgingBucket,
  CHARGE_STATUS_LABELS,
  Charge,
  ChargeListQuery,
  FinanceSummary,
  MonthlyTotals,
  PAYMENT_METHOD_LABELS,
  PAYMENT_METHOD_SHORT_LABELS,
} from './finance.models';
import { FinanceService } from './finance.service';
import { MonthlyTotalsChartComponent } from './monthly-totals-chart.component';
import { NewChargeDialogComponent } from './new-charge-dialog.component';
import { isDuplicateReminder } from './whatsapp.models';

export type ChargeFilter = 'all' | 'open' | 'overdue' | 'paid' | AgingKey;
export type AgingKey = 'notDue' | 'late1To7' | 'late8To30' | 'late31Plus';
export type FinanceViewMode = 'list' | 'board';

/** Preferência local de cada navegador (não vai para a API). */
export const FINANCE_VIEW_KEY = 'psicosaas.finance.view';

/** Quantas cobranças vencidas o card "Para cobrar hoje" carrega (a lista rola). */
export const OVERDUE_LIST_SIZE = 50;

interface AgingSegment {
  key: AgingKey;
  label: string;
  bucket: AgingBucket;
  percent: number;
  countLabel: string;
  late: boolean;
}

const AGING_LABELS: Readonly<Record<AgingKey, string>> = {
  notDue: 'A vencer',
  late1To7: '1 a 7 dias',
  late8To30: '8 a 30 dias',
  late31Plus: 'Mais de 30 dias',
};

function readViewPreference(): FinanceViewMode {
  try {
    return localStorage.getItem(FINANCE_VIEW_KEY) === 'board' ? 'board' : 'list';
  } catch {
    return 'list';
  }
}

function storeViewPreference(mode: FinanceViewMode): void {
  try {
    localStorage.setItem(FINANCE_VIEW_KEY, mode);
  } catch {
    // Sem armazenamento: a escolha vale até sair da página.
  }
}

@Component({
  selector: 'app-finance-page',
  imports: [
    RouterLink,
    CurrencyPipe,
    DateOnlyPipe,
    MatButtonModule,
    MatButtonToggleModule,
    MatChipsModule,
    MatIconModule,
    MatFormFieldModule,
    MatInputModule,
    MatSelectModule,
    MatTableModule,
    MatPaginatorModule,
    MatProgressBarModule,
    ChargeBoardComponent,
    MonthlyTotalsChartComponent,
  ],
  providers: [{ provide: MatPaginatorIntl, useClass: PtBrPaginatorIntl }],
  templateUrl: './finance.page.html',
  styleUrl: './finance.page.scss',
  changeDetection: ChangeDetectionStrategy.OnPush,
})
export class FinancePage implements OnInit {
  private readonly finance = inject(FinanceService);
  private readonly patients = inject(PatientsService);
  private readonly dialog = inject(MatDialog);
  private readonly snackBar = inject(MatSnackBar);
  private readonly router = inject(Router);
  private readonly destroyRef = inject(DestroyRef);
  private readonly chargesSection = viewChild<ElementRef<HTMLElement>>('chargesSection');

  protected readonly columns = ['dueDate', 'patient', 'professional', 'session', 'amount', 'balance', 'status', 'actions'];

  protected readonly today = todayKey();
  /** Mês do painel (primeiro dia, yyyy-MM-dd). */
  protected readonly month = signal(startOfMonth(this.today));
  protected readonly monthLabel = computed(() => formatDateKey(this.month(), { month: 'long', year: 'numeric' }));
  protected readonly monthName = computed(() => formatDateKey(this.month(), { month: 'long' }));
  protected readonly summary = signal<FinanceSummary | null>(null);
  protected readonly monthly = signal<MonthlyTotals[]>([]);
  protected readonly overdue = signal<Charge[]>([]);

  protected readonly view = signal<FinanceViewMode>(readViewPreference());
  protected readonly filter = signal<ChargeFilter>('all');
  protected readonly professionals = signal<Professional[]>([]);
  protected readonly professionalId = signal<string | null>(null);
  protected readonly search = signal('');
  private readonly searchInput = new Subject<string>();
  private panelSubscription?: Subscription;
  private chargesSubscription?: Subscription;

  protected readonly charges = signal<Charge[]>([]);
  protected readonly totalCount = signal(0);
  protected readonly pageIndex = signal(0);
  protected readonly pageSize = signal(20);
  protected readonly loading = signal(false);
  protected readonly errorMessage = signal<string | null>(null);
  protected readonly remindingId = signal<string | null>(null);

  protected readonly aging = computed<AgingSegment[]>(() => {
    const summary = this.summary();
    if (!summary) {
      return [];
    }
    const total = summary.openBalance;
    return (Object.keys(AGING_LABELS) as AgingKey[]).map((key) => {
      const bucket = summary.aging[key];
      const late = key !== 'notDue';
      const noun = late ? plural(bucket.charges, 'vencida', 'vencidas') : plural(bucket.charges, 'cobrança', 'cobranças');
      return {
        key,
        label: AGING_LABELS[key],
        bucket,
        percent: total > 0 ? (bucket.balance / total) * 100 : 0,
        countLabel: bucket.charges === 0 ? 'nenhuma' : noun,
        late,
      };
    });
  });

  /** Rótulo da faixa usada como filtro (para o chip "Faixa: ..."). */
  protected readonly activeAgingLabel = computed(() => {
    const filter = this.filter();
    return filter in AGING_LABELS ? AGING_LABELS[filter as AgingKey] : null;
  });

  protected readonly agingDescription = computed(() =>
    this.aging()
      .map((segment) => `${segment.label}: ${brlWhole(segment.bucket.balance)}`)
      .join('; '),
  );

  protected readonly openCaption = computed(() => {
    const summary = this.summary();
    return summary
      ? `${plural(summary.openCharges, 'cobrança', 'cobranças')} de ${plural(summary.openPatients, 'paciente', 'pacientes')}`
      : '';
  });

  /** Recebido por forma de pagamento, do maior para o menor. */
  protected readonly receivedSplit = computed(() => {
    const summary = this.summary();
    if (!summary) {
      return [];
    }
    const total = summary.receivedInPeriod;
    return [...summary.receivedByMethod]
      .sort((a, b) => b.amount - a.amount)
      .map((entry, index) => ({
        ...entry,
        index,
        percent: total > 0 ? (entry.amount / total) * 100 : 0,
        short: `${PAYMENT_METHOD_SHORT_LABELS[entry.method]} ${brlWhole(entry.amount)}`,
        full: `${PAYMENT_METHOD_LABELS[entry.method]} ${brlWhole(entry.amount)}`,
      }));
  });

  protected readonly receivedDescription = computed(() =>
    this.receivedSplit()
      .map((entry) => entry.full)
      .join(', '),
  );

  constructor() {
    this.searchInput.pipe(debounceTime(300), distinctUntilChanged(), takeUntilDestroyed()).subscribe((term) => {
      this.search.set(term);
      this.reloadList();
    });
    this.destroyRef.onDestroy(() => {
      this.panelSubscription?.unsubscribe();
      this.chargesSubscription?.unsubscribe();
    });
  }

  ngOnInit(): void {
    this.loadPanel();
    this.loadOverdue();
    this.loadCharges();
    this.patients.professionals().subscribe({ next: (list) => this.professionals.set(list) });
  }

  protected moveMonth(direction: -1 | 1): void {
    this.month.set(addMonths(this.month(), direction));
    this.loadPanel();
  }

  protected setView(mode: FinanceViewMode): void {
    this.view.set(mode);
    storeViewPreference(mode);
  }

  protected setFilter(filter: ChargeFilter): void {
    this.filter.set(filter);
    this.reloadList();
  }

  /** Faixa do "A receber": filtra a lista abaixo (clicar de novo remove o filtro). */
  protected toggleAging(key: AgingKey): void {
    this.showInList(this.filter() === key ? 'all' : key);
  }

  protected showInList(filter: ChargeFilter): void {
    this.setView('list');
    this.setFilter(filter);
    this.chargesSection()?.nativeElement.scrollIntoView({ behavior: 'smooth', block: 'start' });
  }

  protected setProfessional(userId: string | null): void {
    this.professionalId.set(userId);
    this.reloadList();
  }

  protected onSearch(term: string): void {
    this.searchInput.next(term.trim());
  }

  protected onPage(event: PageEvent): void {
    this.pageIndex.set(event.pageIndex);
    this.pageSize.set(event.pageSize);
    this.loadCharges();
  }

  protected openNewCharge(): void {
    this.dialog
      .open<NewChargeDialogComponent, void, Charge>(NewChargeDialogComponent)
      .afterClosed()
      .subscribe((charge) => {
        if (charge) {
          this.snackBar.open('Cobrança gerada.', 'Fechar', { duration: 4000 });
          void this.router.navigate(['/financeiro/cobrancas', charge.id]);
        }
      });
  }

  protected overdueText(charge: Charge): string {
    const partial = charge.paidAmount > 0 ? ' · parcial' : '';
    return `Venceu ${dayMonth(charge.dueDate)} · ${daysAgo(daysBetween(charge.dueDate, this.today))}${partial}`;
  }

  protected statusLabel(charge: Charge): string {
    return CHARGE_STATUS_LABELS[charge.status];
  }

  /** Dia da sessão no fuso de São Paulo. */
  protected sessionDay(charge: Charge): string {
    return dateKeyOf(charge.appointmentStartsAtUtc);
  }

  /** Gera o lembrete de WhatsApp (modo Demo: abre o link wa.me pelo aviso). */
  protected remind(charge: Charge): void {
    this.remindingId.set(charge.id);
    this.finance.sendWhatsAppReminder(charge.id).subscribe({
      next: (message) => {
        this.remindingId.set(null);
        if (message.status === 'Failed') {
          this.snackBar.open(message.error ?? 'Não foi possível enviar o lembrete.', 'Fechar', { duration: 6000 });
          return;
        }
        const link = message.waMeLink;
        if (link) {
          this.snackBar
            .open(`Lembrete para ${charge.patientName} gerado (modo demonstração).`, 'Abrir no WhatsApp', { duration: 8000 })
            .onAction()
            .subscribe(() => window.open(link, '_blank', 'noopener'));
          return;
        }
        this.snackBar.open(`Lembrete enviado ao WhatsApp de ${charge.patientName}.`, 'Fechar', { duration: 4000 });
      },
      error: (error: unknown) => {
        this.remindingId.set(null);
        if (isDuplicateReminder(error)) {
          this.snackBar
            .open(`${charge.patientName} já tem um lembrete igual gerado nas últimas 24 horas.`, 'Ver cobrança', { duration: 8000 })
            .onAction()
            .subscribe(() => void this.router.navigate(['/financeiro/cobrancas', charge.id]));
          return;
        }
        this.snackBar.open(toApiError(error).userMessage, 'Fechar', { duration: 6000 });
      },
    });
  }

  private reloadList(): void {
    this.pageIndex.set(0);
    this.loadCharges();
  }

  /** Cards do mês selecionado e histórico de 6 meses que termina nele. */
  private loadPanel(): void {
    const from = this.month();
    const to = addDays(addMonths(from, 1), -1);
    this.panelSubscription?.unsubscribe();
    this.panelSubscription = forkJoin({ summary: this.finance.summary(from, to), monthly: this.finance.monthlyTotals(from, 6) }).subscribe({
      next: ({ summary, monthly }) => {
        this.summary.set(summary);
        this.monthly.set(monthly);
      },
      error: (error: unknown) => this.errorMessage.set(toApiError(error).userMessage),
    });
  }

  private loadOverdue(): void {
    this.finance
      .listCharges({ status: 'Overdue', sort: 'DueDateAsc', page: 1, pageSize: OVERDUE_LIST_SIZE })
      .subscribe({ next: (result) => this.overdue.set(result.items) });
  }

  private filterQuery(): Partial<ChargeListQuery> {
    const today = this.today;
    switch (this.filter()) {
      case 'open':
        return { open: true };
      case 'overdue':
        return { status: 'Overdue', sort: 'DueDateAsc' };
      case 'paid':
        return { status: 'Paid' };
      case 'notDue':
        return { open: true, dueFrom: today, sort: 'DueDateAsc' };
      case 'late1To7':
        return { open: true, dueFrom: addDays(today, -7), dueTo: addDays(today, -1), sort: 'DueDateAsc' };
      case 'late8To30':
        return { open: true, dueFrom: addDays(today, -30), dueTo: addDays(today, -8), sort: 'DueDateAsc' };
      case 'late31Plus':
        return { open: true, dueTo: addDays(today, -31), sort: 'DueDateAsc' };
      default:
        return {};
    }
  }

  private loadCharges(): void {
    this.loading.set(true);
    this.chargesSubscription?.unsubscribe();
    this.chargesSubscription = this.finance
      .listCharges({
        ...this.filterQuery(),
        professionalUserId: this.professionalId(),
        search: this.search(),
        page: this.pageIndex() + 1,
        pageSize: this.pageSize(),
      })
      .subscribe({
        next: (result) => {
          this.charges.set(result.items);
          this.totalCount.set(result.totalCount);
          this.loading.set(false);
        },
        error: (error: unknown) => {
          this.loading.set(false);
          this.errorMessage.set(toApiError(error).userMessage);
        },
      });
  }
}
