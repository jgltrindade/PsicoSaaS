import { CurrencyPipe } from '@angular/common';
import { ChangeDetectionStrategy, Component, OnInit, inject, signal } from '@angular/core';
import { FormsModule } from '@angular/forms';
import { MatButtonModule } from '@angular/material/button';
import { MatCardModule } from '@angular/material/card';
import { MatDialog } from '@angular/material/dialog';
import { MatFormFieldModule } from '@angular/material/form-field';
import { MatIconModule } from '@angular/material/icon';
import { MatPaginatorIntl, MatPaginatorModule, PageEvent } from '@angular/material/paginator';
import { MatProgressBarModule } from '@angular/material/progress-bar';
import { MatSelectModule } from '@angular/material/select';
import { MatSnackBar } from '@angular/material/snack-bar';
import { MatTableModule } from '@angular/material/table';
import { Router, RouterLink } from '@angular/router';

import { toApiError } from '../../core/http/api-error';
import { addMonths, formatDateKey, startOfMonth, todayKey, addDays } from '../../core/time/sao-paulo-time';
import { DateOnlyPipe } from '../../shared/format.pipes';
import { PtBrPaginatorIntl } from '../../shared/paginator-intl';
import { CHARGE_STATUS_LABELS, Charge, ChargeStatus, FinanceSummary, PAYMENT_METHOD_LABELS } from './finance.models';
import { FinanceService } from './finance.service';
import { NewChargeDialogComponent } from './new-charge-dialog.component';

@Component({
  selector: 'app-finance-page',
  imports: [
    FormsModule,
    RouterLink,
    CurrencyPipe,
    DateOnlyPipe,
    MatCardModule,
    MatButtonModule,
    MatIconModule,
    MatFormFieldModule,
    MatSelectModule,
    MatTableModule,
    MatPaginatorModule,
    MatProgressBarModule,
  ],
  providers: [{ provide: MatPaginatorIntl, useClass: PtBrPaginatorIntl }],
  templateUrl: './finance.page.html',
  styleUrl: './finance.page.scss',
  changeDetection: ChangeDetectionStrategy.OnPush,
})
export class FinancePage implements OnInit {
  private readonly finance = inject(FinanceService);
  private readonly dialog = inject(MatDialog);
  private readonly snackBar = inject(MatSnackBar);
  private readonly router = inject(Router);

  protected readonly statusLabels = CHARGE_STATUS_LABELS;
  protected readonly methodLabels = PAYMENT_METHOD_LABELS;
  protected readonly statusOptions = Object.entries(CHARGE_STATUS_LABELS) as [ChargeStatus, string][];
  protected readonly columns = ['dueDate', 'patient', 'description', 'amount', 'balance', 'status'];

  /** Mês do resumo (primeiro dia, yyyy-MM-dd). */
  protected readonly month = signal(startOfMonth(todayKey()));
  protected readonly monthLabel = signal('');
  protected readonly summary = signal<FinanceSummary | null>(null);

  protected readonly statusFilter = signal<ChargeStatus | null>(null);
  protected readonly charges = signal<Charge[]>([]);
  protected readonly totalCount = signal(0);
  protected readonly pageIndex = signal(0);
  protected readonly pageSize = signal(20);
  protected readonly loading = signal(false);
  protected readonly errorMessage = signal<string | null>(null);

  ngOnInit(): void {
    this.loadSummary();
    this.loadCharges();
  }

  protected moveMonth(direction: -1 | 1): void {
    this.month.set(addMonths(this.month(), direction));
    this.loadSummary();
  }

  protected setStatus(status: ChargeStatus | null): void {
    this.statusFilter.set(status);
    this.pageIndex.set(0);
    this.loadCharges();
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

  protected statusLabel(charge: Charge): string {
    return CHARGE_STATUS_LABELS[charge.status];
  }

  private loadSummary(): void {
    const from = this.month();
    const to = addDays(addMonths(from, 1), -1);
    this.monthLabel.set(formatDateKey(from, { month: 'long', year: 'numeric' }));
    this.finance.summary(from, to).subscribe({
      next: (summary) => this.summary.set(summary),
      error: (error: unknown) => this.errorMessage.set(toApiError(error).userMessage),
    });
  }

  private loadCharges(): void {
    this.loading.set(true);
    this.finance
      .listCharges({ status: this.statusFilter(), page: this.pageIndex() + 1, pageSize: this.pageSize() })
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
