import { CurrencyPipe } from '@angular/common';
import { ChangeDetectionStrategy, Component, OnInit, computed, inject, signal } from '@angular/core';
import { MatButtonModule } from '@angular/material/button';
import { MatCardModule } from '@angular/material/card';
import { MatProgressBarModule } from '@angular/material/progress-bar';
import { RouterLink } from '@angular/router';

import { AuthService } from '../../core/auth/auth.service';
import { toApiError } from '../../core/http/api-error';
import { formatDateKey, timeOf } from '../../core/time/sao-paulo-time';
import { ORGANIZATION_TYPE_LABELS, formatRoles } from '../../shared/labels';
import { APPOINTMENT_STATUS_LABELS, Appointment, MODALITY_LABELS } from '../agenda/agenda.models';
import { DashboardService, DashboardSummary } from './dashboard.service';

/**
 * Página inicial por papel: agenda do dia para todos (psicólogo vê só a própria), contagens de
 * pacientes e rascunhos clínicos (sem conteúdo) e, para papéis financeiros, o resumo do mês.
 */
@Component({
  selector: 'app-dashboard-page',
  imports: [RouterLink, CurrencyPipe, MatCardModule, MatButtonModule, MatProgressBarModule],
  template: `
    <header class="page-header">
      <div>
        <h1 class="page-header__title">Olá, {{ firstName() }}</h1>
        <p class="page-header__subtitle">
          {{ session()?.activeOrganization?.name }} · {{ organizationType() }} · {{ roles() }}
        </p>
      </div>
    </header>

    @if (loading()) {
      <mat-progress-bar mode="indeterminate" aria-label="Carregando painel" />
    }
    @if (errorMessage(); as message) {
      <p class="page-error" role="alert">{{ message }}</p>
    }

    @if (summary(); as s) {
      <p class="today" data-testid="dashboard-today">{{ todayLabel() }}</p>

      <section class="kpis" aria-label="Indicadores">
        <mat-card appearance="outlined" class="kpi">
          <span class="kpi__label">Consultas hoje</span>
          <strong class="kpi__value" data-testid="kpi-today">{{ activeToday() }}</strong>
          <a class="kpi__link" routerLink="/agenda">Abrir agenda</a>
        </mat-card>
        <mat-card appearance="outlined" class="kpi">
          <span class="kpi__label">Próximos 7 dias</span>
          <strong class="kpi__value" data-testid="kpi-upcoming">{{ s.upcomingAppointments }}</strong>
          <span class="kpi__hint">consultas agendadas ou confirmadas</span>
        </mat-card>
        @if (s.activePatients !== null) {
          <mat-card appearance="outlined" class="kpi">
            <span class="kpi__label">{{ isPsychologistOnly() ? 'Meus pacientes ativos' : 'Pacientes ativos' }}</span>
            <strong class="kpi__value" data-testid="kpi-patients">{{ s.activePatients }}</strong>
            <a class="kpi__link" routerLink="/pacientes">Ver pacientes</a>
          </mat-card>
        }
        @if (s.pendingClinicalDrafts !== null) {
          <mat-card appearance="outlined" class="kpi" [class.kpi--attention]="s.pendingClinicalDrafts > 0">
            <span class="kpi__label">Prontuários em rascunho</span>
            <strong class="kpi__value" data-testid="kpi-drafts">{{ s.pendingClinicalDrafts }}</strong>
            <span class="kpi__hint">finalize os registros dos atendimentos</span>
          </mat-card>
        }
      </section>

      @if (s.finance; as finance) {
        <section class="finance" aria-labelledby="finance-title" data-testid="dashboard-finance">
          <h2 id="finance-title" class="section-title">Financeiro do mês</h2>
          <div class="kpis">
            <mat-card appearance="outlined" class="kpi">
              <span class="kpi__label">Recebido</span>
              <strong class="kpi__value">{{ finance.receivedInPeriod | currency }}</strong>
            </mat-card>
            <mat-card appearance="outlined" class="kpi">
              <span class="kpi__label">Em aberto</span>
              <strong class="kpi__value">{{ finance.openBalance | currency }}</strong>
              <span class="kpi__hint">{{ finance.openCharges }} cobrança(s)</span>
            </mat-card>
            <mat-card appearance="outlined" class="kpi" [class.kpi--attention]="finance.overdueCharges > 0">
              <span class="kpi__label">Em atraso</span>
              <strong class="kpi__value">{{ finance.overdueBalance | currency }}</strong>
              <span class="kpi__hint">{{ finance.overdueCharges }} cobrança(s)</span>
            </mat-card>
          </div>
          <a mat-stroked-button routerLink="/financeiro">Abrir financeiro</a>
        </section>
      }

      <section aria-labelledby="today-title">
        <h2 id="today-title" class="section-title">Agenda de hoje</h2>
        @if (s.todayAppointments.length === 0) {
          <p class="muted">Nenhuma consulta para hoje.</p>
        } @else {
          <ul class="appointments" data-testid="today-appointments">
            @for (appointment of s.todayAppointments; track appointment.id) {
              <li class="appointment" [class.appointment--cancelled]="appointment.status === 'Cancelled'">
                <span class="appointment__time">{{ time(appointment) }}</span>
                <div class="appointment__body">
                  <strong>{{ appointment.patientName }}</strong>
                  <span class="muted">
                    {{ appointment.professionalName }} · {{ modalityLabels[appointment.modality] }}
                    @if (appointment.unitName) {
                      · {{ appointment.unitName }}
                    }
                  </span>
                </div>
                <span class="appointment__status">{{ statusLabels[appointment.status] }}</span>
                @if (appointment.permissions.canAccessClinical && appointment.status !== 'Cancelled') {
                  <a mat-button [routerLink]="['/atendimentos', appointment.id]" [attr.aria-label]="'Abrir atendimento de ' + appointment.patientName">
                    Abrir atendimento
                  </a>
                }
              </li>
            }
          </ul>
        }
      </section>
    }
  `,
  styles: `
    .today {
      margin: 0 0 16px;
      color: var(--mat-sys-on-surface-variant);
    }
    .today::first-letter {
      text-transform: uppercase;
    }
    .kpis {
      display: grid;
      grid-template-columns: repeat(auto-fill, minmax(200px, 1fr));
      gap: 12px;
      margin-bottom: 16px;
    }
    .kpi {
      display: flex;
      flex-direction: column;
      gap: 4px;
      padding: 16px;
    }
    .kpi--attention {
      border-color: var(--mat-sys-tertiary);
    }
    .kpi__label {
      font: var(--mat-sys-label-large);
      color: var(--mat-sys-on-surface-variant);
    }
    .kpi__value {
      font: var(--mat-sys-headline-medium);
    }
    .kpi__hint {
      font: var(--mat-sys-body-small);
      color: var(--mat-sys-on-surface-variant);
    }
    .kpi__link {
      font: var(--mat-sys-label-large);
      color: var(--mat-sys-primary);
    }
    .finance {
      margin-bottom: 24px;
    }
    .section-title {
      margin: 8px 0 12px;
      font: var(--mat-sys-title-large);
    }
    .appointments {
      list-style: none;
      margin: 0;
      padding: 0;
    }
    .appointment {
      display: flex;
      flex-wrap: wrap;
      align-items: center;
      gap: 12px;
      padding: 12px 0;
      border-bottom: 1px solid var(--mat-sys-outline-variant);
    }
    .appointment--cancelled .appointment__body strong {
      text-decoration: line-through;
    }
    .appointment__time {
      min-width: 3.5rem;
      font: var(--mat-sys-title-medium);
    }
    .appointment__body {
      display: flex;
      flex-direction: column;
      flex: 1 1 220px;
    }
    .appointment__status {
      font: var(--mat-sys-label-medium);
      padding: 2px 10px;
      border-radius: var(--app-radius);
      background: var(--mat-sys-surface-container-high);
    }
    .muted {
      color: var(--mat-sys-on-surface-variant);
    }
  `,
  changeDetection: ChangeDetectionStrategy.OnPush,
})
export class DashboardPage implements OnInit {
  private readonly auth = inject(AuthService);
  private readonly dashboard = inject(DashboardService);

  protected readonly statusLabels = APPOINTMENT_STATUS_LABELS;
  protected readonly modalityLabels = MODALITY_LABELS;
  protected readonly session = this.auth.session;
  protected readonly summary = signal<DashboardSummary | null>(null);
  protected readonly loading = signal(true);
  protected readonly errorMessage = signal<string | null>(null);

  protected readonly firstName = computed(() => this.session()?.user.fullName.split(' ')[0] ?? '');
  protected readonly roles = computed(() => formatRoles(this.session()?.activeOrganization.roles ?? []));
  protected readonly organizationType = computed(() => {
    const type = this.session()?.activeOrganization.type;
    return type ? ORGANIZATION_TYPE_LABELS[type] : '';
  });
  protected readonly isPsychologistOnly = computed(
    () => this.auth.hasAnyRole('Psychologist') && !this.auth.hasAnyRole('Owner', 'ClinicAdmin', 'Receptionist'),
  );
  protected readonly todayLabel = computed(() => {
    const today = this.summary()?.today;
    return today ? formatDateKey(today, { weekday: 'long', day: 'numeric', month: 'long', year: 'numeric' }) : '';
  });
  /** Canceladas aparecem na lista (contexto), mas não contam como consultas do dia. */
  protected readonly activeToday = computed(
    () => this.summary()?.todayAppointments.filter((a) => a.status !== 'Cancelled').length ?? 0,
  );

  ngOnInit(): void {
    this.dashboard.summary().subscribe({
      next: (summary) => {
        this.summary.set(summary);
        this.loading.set(false);
      },
      error: (error: unknown) => {
        this.loading.set(false);
        this.errorMessage.set(toApiError(error).userMessage);
      },
    });
  }

  protected time(appointment: Appointment): string {
    return timeOf(appointment.startsAtUtc);
  }
}
