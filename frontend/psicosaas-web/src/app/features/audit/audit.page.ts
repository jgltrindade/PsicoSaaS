import { ChangeDetectionStrategy, Component, OnInit, inject, signal } from '@angular/core';
import { NonNullableFormBuilder, ReactiveFormsModule } from '@angular/forms';
import { MatButtonModule } from '@angular/material/button';
import { MatFormFieldModule } from '@angular/material/form-field';
import { MatInputModule } from '@angular/material/input';
import { MatPaginatorIntl, MatPaginatorModule, PageEvent } from '@angular/material/paginator';
import { MatProgressBarModule } from '@angular/material/progress-bar';
import { MatSelectModule } from '@angular/material/select';
import { MatTableModule } from '@angular/material/table';

import { toApiError } from '../../core/http/api-error';
import { addDays, formatDateTime, todayKey } from '../../core/time/sao-paulo-time';
import { PtBrPaginatorIntl } from '../../shared/paginator-intl';
import { AuditCategory, AuditEvent, AuditFilters, AuditService, SECURITY_EVENT_LABELS } from './audit.service';

/**
 * Trilha de auditoria (Owner/ClinicAdmin): eventos de segurança e operações das organizações que a pessoa
 * administra, com filtros por período, organização, usuário, categoria e tipo. A API aplica as permissões.
 */
@Component({
  selector: 'app-audit-page',
  providers: [{ provide: MatPaginatorIntl, useClass: PtBrPaginatorIntl }],
  imports: [
    ReactiveFormsModule,
    MatFormFieldModule,
    MatInputModule,
    MatSelectModule,
    MatButtonModule,
    MatTableModule,
    MatPaginatorModule,
    MatProgressBarModule,
  ],
  template: `
    <header class="page-header">
      <div>
        <h1 class="page-header__title">Auditoria</h1>
        <p class="page-header__subtitle">
          Acessos, falhas de autenticação, sessões e operações administrativas. Nenhum registro contém senhas, tokens ou
          conteúdo clínico.
        </p>
      </div>
    </header>

    <form [formGroup]="form" (ngSubmit)="search()" class="filters" aria-label="Filtros da auditoria">
      <mat-form-field appearance="outline">
        <mat-label>De</mat-label>
        <input matInput type="date" formControlName="from" />
      </mat-form-field>
      <mat-form-field appearance="outline">
        <mat-label>Até</mat-label>
        <input matInput type="date" formControlName="to" />
      </mat-form-field>
      <mat-form-field appearance="outline">
        <mat-label>Organização</mat-label>
        <mat-select formControlName="organizationId" data-testid="filter-organization">
          <mat-option value="">Todas as que administro</mat-option>
          @for (organization of filters()?.organizations ?? []; track organization.id) {
            <mat-option [value]="organization.id">{{ organization.name }}</mat-option>
          }
        </mat-select>
      </mat-form-field>
      <mat-form-field appearance="outline">
        <mat-label>Usuário</mat-label>
        <mat-select formControlName="userId" data-testid="filter-user">
          <mat-option value="">Todos</mat-option>
          @for (user of filters()?.users ?? []; track user.id) {
            <mat-option [value]="user.id">{{ user.name }}</mat-option>
          }
        </mat-select>
      </mat-form-field>
      <mat-form-field appearance="outline">
        <mat-label>Categoria</mat-label>
        <mat-select formControlName="category">
          <mat-option value="">Todas</mat-option>
          <mat-option value="security">Segurança</mat-option>
          <mat-option value="operation">Operações</mat-option>
        </mat-select>
      </mat-form-field>
      <mat-form-field appearance="outline">
        <mat-label>Tipo de evento</mat-label>
        <mat-select formControlName="eventType" data-testid="filter-type">
          <mat-option value="">Todos</mat-option>
          @for (type of filters()?.securityEventTypes ?? []; track type) {
            <mat-option [value]="type">{{ label(type) }}</mat-option>
          }
          @for (type of filters()?.operationEventTypes ?? []; track type) {
            <mat-option [value]="type">{{ type }}</mat-option>
          }
        </mat-select>
      </mat-form-field>
      <div class="filters__actions">
        <button mat-flat-button type="submit">Filtrar</button>
      </div>
    </form>

    @if (errorMessage(); as message) {
      <p class="page-error" role="alert">{{ message }}</p>
    }

    <div class="table-container">
      @if (loading()) {
        <mat-progress-bar mode="indeterminate" aria-label="Carregando eventos" />
      }
      <table mat-table [dataSource]="events()" aria-label="Eventos de auditoria" data-testid="audit-table">
        <ng-container matColumnDef="when">
          <th mat-header-cell *matHeaderCellDef>Quando</th>
          <td mat-cell *matCellDef="let e">{{ dateTime(e.occurredAtUtc) }}</td>
        </ng-container>
        <ng-container matColumnDef="event">
          <th mat-header-cell *matHeaderCellDef>Evento</th>
          <td mat-cell *matCellDef="let e">
            <span [class]="'category category--' + e.category">{{ e.category === 'security' ? 'Segurança' : 'Operação' }}</span>
            {{ label(e.eventType) }}
          </td>
        </ng-container>
        <ng-container matColumnDef="user">
          <th mat-header-cell *matHeaderCellDef>Usuário</th>
          <td mat-cell *matCellDef="let e">{{ e.userName ?? e.email ?? '—' }}</td>
        </ng-container>
        <ng-container matColumnDef="organization">
          <th mat-header-cell *matHeaderCellDef>Organização</th>
          <td mat-cell *matCellDef="let e">{{ e.organizationName ?? '—' }}</td>
        </ng-container>
        <ng-container matColumnDef="details">
          <th mat-header-cell *matHeaderCellDef>Detalhes</th>
          <td mat-cell *matCellDef="let e" class="details">
            @if (e.entityName) {
              <span class="muted">{{ e.entityName }} {{ e.entityId }}</span>
            }
            {{ e.details }}
            @if (e.ipAddress) {
              <span class="muted">· IP {{ e.ipAddress }}</span>
            }
          </td>
        </ng-container>
        <tr mat-header-row *matHeaderRowDef="columns"></tr>
        <tr mat-row *matRowDef="let row; columns: columns"></tr>
        <tr class="mat-mdc-row" *matNoDataRow>
          <td class="mat-mdc-cell empty" [attr.colspan]="columns.length">Nenhum evento no período e filtros escolhidos.</td>
        </tr>
      </table>
      <mat-paginator
        [length]="total()"
        [pageIndex]="page() - 1"
        [pageSize]="pageSize"
        [hidePageSize]="true"
        (page)="changePage($event)"
        aria-label="Páginas da auditoria"
      />
    </div>
  `,
  styles: `
    .filters {
      display: flex;
      flex-wrap: wrap;
      gap: 8px 12px;
      align-items: baseline;
    }
    .filters mat-form-field {
      width: 190px;
    }
    .filters__actions {
      display: flex;
      align-items: center;
    }
    .table-container {
      overflow-x: auto;
      border: 1px solid var(--mat-sys-outline-variant);
      border-radius: var(--app-radius);
    }
    table {
      width: 100%;
    }
    .details {
      max-width: 420px;
      word-break: break-word;
    }
    .muted {
      color: var(--mat-sys-on-surface-variant);
    }
    .empty {
      padding: 16px;
      color: var(--mat-sys-on-surface-variant);
    }
    .category {
      display: inline-block;
      margin-right: 6px;
      padding: 1px 8px;
      border-radius: var(--app-radius-sm);
      font: var(--mat-sys-label-small);
      background: var(--mat-sys-surface-container-high);
    }
    .category--security {
      background: var(--mat-sys-tertiary-container);
      color: var(--mat-sys-on-tertiary-container);
    }
  `,
  changeDetection: ChangeDetectionStrategy.OnPush,
})
export class AuditPage implements OnInit {
  private readonly audit = inject(AuditService);

  protected readonly columns = ['when', 'event', 'user', 'organization', 'details'];
  protected readonly pageSize = 25;
  protected readonly filters = signal<AuditFilters | null>(null);
  protected readonly events = signal<AuditEvent[]>([]);
  protected readonly total = signal(0);
  protected readonly page = signal(1);
  protected readonly loading = signal(false);
  protected readonly errorMessage = signal<string | null>(null);

  protected readonly form = inject(NonNullableFormBuilder).group({
    from: [addDays(todayKey(), -30)],
    to: [todayKey()],
    organizationId: [''],
    userId: [''],
    category: [''],
    eventType: [''],
  });

  ngOnInit(): void {
    this.audit.filters().subscribe({
      next: (filters) => this.filters.set(filters),
      error: (error: unknown) => this.errorMessage.set(toApiError(error).userMessage),
    });
    this.load();
  }

  protected label(type: string): string {
    return SECURITY_EVENT_LABELS[type] ?? type;
  }

  protected dateTime(value: string): string {
    return formatDateTime(value);
  }

  protected search(): void {
    this.page.set(1);
    this.load();
  }

  protected changePage(event: PageEvent): void {
    this.page.set(event.pageIndex + 1);
    this.load();
  }

  private load(): void {
    const value = this.form.getRawValue();
    this.loading.set(true);
    this.errorMessage.set(null);
    this.audit
      .events({
        ...value,
        category: (value.category || null) as AuditCategory | null,
        page: this.page(),
        pageSize: this.pageSize,
      })
      .subscribe({
        next: (result) => {
          this.events.set(result.items);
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
