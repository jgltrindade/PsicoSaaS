import { ChangeDetectionStrategy, Component, OnInit, inject, signal } from '@angular/core';
import { MatButtonModule } from '@angular/material/button';
import { MatIconModule } from '@angular/material/icon';
import { MatPaginatorIntl, MatPaginatorModule, PageEvent } from '@angular/material/paginator';
import { MatProgressBarModule } from '@angular/material/progress-bar';
import { MatTableModule } from '@angular/material/table';
import { RouterLink } from '@angular/router';

import { toApiError } from '../../core/http/api-error';
import { dateKeyOf, formatDateKey, timeOf } from '../../core/time/sao-paulo-time';
import { PtBrPaginatorIntl } from '../../shared/paginator-intl';
import { FinanceService } from './finance.service';
import { WHATSAPP_PROVIDER_LABELS, WHATSAPP_STATUS_LABELS, WhatsAppMessage } from './whatsapp.models';

/** Histórico de lembretes por WhatsApp: destinatário, data, tipo, modo, situação e identificador do provedor. */
@Component({
  selector: 'app-whatsapp-history-page',
  imports: [RouterLink, MatTableModule, MatPaginatorModule, MatProgressBarModule, MatButtonModule, MatIconModule],
  providers: [{ provide: MatPaginatorIntl, useClass: PtBrPaginatorIntl }],
  template: `
    <header class="page-header">
      <div>
        <a mat-button routerLink="/financeiro" class="back-link"><mat-icon>arrow_back</mat-icon> Financeiro</a>
        <h1 class="page-header__title">Mensagens de WhatsApp</h1>
        <p class="page-header__subtitle">Somente lembretes administrativos/financeiros. Nenhum conteúdo clínico é enviado.</p>
      </div>
    </header>

    @if (errorMessage(); as message) {
      <p class="page-error" role="alert">{{ message }}</p>
    }

    <div class="table-container">
      @if (loading()) {
        <mat-progress-bar mode="indeterminate" aria-label="Carregando mensagens" />
      }
      <table mat-table [dataSource]="messages()" aria-label="Mensagens de WhatsApp">
        <ng-container matColumnDef="createdAt">
          <th mat-header-cell *matHeaderCellDef>Data</th>
          <td mat-cell *matCellDef="let m">{{ formatInstant(m.createdAtUtc) }}</td>
        </ng-container>
        <ng-container matColumnDef="patient">
          <th mat-header-cell *matHeaderCellDef>Paciente</th>
          <td mat-cell *matCellDef="let m">
            @if (m.chargeId) {
              <a [routerLink]="['/financeiro/cobrancas', m.chargeId]" class="table-link">{{ m.patientName }}</a>
            } @else {
              {{ m.patientName }}
            }
          </td>
        </ng-container>
        <ng-container matColumnDef="phone">
          <th mat-header-cell *matHeaderCellDef>Destinatário</th>
          <td mat-cell *matCellDef="let m">+{{ m.toPhone }}</td>
        </ng-container>
        <ng-container matColumnDef="provider">
          <th mat-header-cell *matHeaderCellDef>Modo</th>
          <td mat-cell *matCellDef="let m">{{ providerLabel(m) }}</td>
        </ng-container>
        <ng-container matColumnDef="status">
          <th mat-header-cell *matHeaderCellDef>Situação</th>
          <td mat-cell *matCellDef="let m">{{ statusLabel(m) }}{{ m.providerMessageId ? ' · ' + m.providerMessageId : '' }}</td>
        </ng-container>
        <ng-container matColumnDef="author">
          <th mat-header-cell *matHeaderCellDef>Gerada por</th>
          <td mat-cell *matCellDef="let m">{{ m.createdByName }}</td>
        </ng-container>
        <tr mat-header-row *matHeaderRowDef="columns"></tr>
        <tr mat-row *matRowDef="let row; columns: columns"></tr>
        <tr class="mat-mdc-row" *matNoDataRow>
          <td class="mat-mdc-cell table-empty" [attr.colspan]="columns.length">
            @if (!loading()) {
              Nenhuma mensagem registrada.
            }
          </td>
        </tr>
      </table>
      <mat-paginator [length]="total()" [pageIndex]="pageIndex()" [pageSize]="20" [pageSizeOptions]="[20]" (page)="onPage($event)" aria-label="Paginação de mensagens" />
    </div>
  `,
  styles: `
    .back-link {
      margin-left: -12px;
    }
    .table-container {
      overflow-x: auto;
      border: 1px solid var(--mat-sys-outline-variant);
      border-radius: var(--app-radius);
    }
    table {
      width: 100%;
    }
    .table-link {
      color: var(--mat-sys-primary);
      font-weight: 500;
      text-decoration: none;
    }
    .table-empty {
      padding: 24px 16px;
      text-align: center;
      color: var(--mat-sys-on-surface-variant);
    }
  `,
  changeDetection: ChangeDetectionStrategy.OnPush,
})
export class WhatsAppHistoryPage implements OnInit {
  private readonly finance = inject(FinanceService);

  protected readonly columns = ['createdAt', 'patient', 'phone', 'provider', 'status', 'author'];
  protected readonly messages = signal<WhatsAppMessage[]>([]);
  protected readonly total = signal(0);
  protected readonly pageIndex = signal(0);
  protected readonly loading = signal(true);
  protected readonly errorMessage = signal<string | null>(null);

  ngOnInit(): void {
    this.load();
  }

  protected onPage(event: PageEvent): void {
    this.pageIndex.set(event.pageIndex);
    this.load();
  }

  protected formatInstant(value: string): string {
    return `${formatDateKey(dateKeyOf(value), { day: '2-digit', month: '2-digit', year: 'numeric' })} ${timeOf(value)}`;
  }

  protected statusLabel(message: WhatsAppMessage): string {
    return WHATSAPP_STATUS_LABELS[message.status];
  }

  protected providerLabel(message: WhatsAppMessage): string {
    return WHATSAPP_PROVIDER_LABELS[message.provider];
  }

  private load(): void {
    this.loading.set(true);
    this.finance.whatsAppMessages({ page: this.pageIndex() + 1, pageSize: 20, includeDiscarded: true }).subscribe({
      next: (result) => {
        this.messages.set(result.items);
        this.total.set(result.totalCount);
        this.loading.set(false);
      },
      error: (error: unknown) => {
        this.loading.set(false);
        this.errorMessage.set(toApiError(error).userMessage);
      },
    });
  }
}
