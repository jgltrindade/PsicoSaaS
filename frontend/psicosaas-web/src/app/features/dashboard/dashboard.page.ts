import { CurrencyPipe } from '@angular/common';
import { ChangeDetectionStrategy, Component, DestroyRef, OnInit, computed, effect, inject, signal, untracked } from '@angular/core';
import { MatButtonModule } from '@angular/material/button';
import { MatDialog } from '@angular/material/dialog';
import { MatIconModule } from '@angular/material/icon';
import { MatProgressBarModule } from '@angular/material/progress-bar';
import { Router, RouterLink } from '@angular/router';
import { Subscription } from 'rxjs';

import { AuthService } from '../../core/auth/auth.service';
import { toApiError } from '../../core/http/api-error';
import { addDays, dateKeyOf, formatDateKey, timeOf } from '../../core/time/sao-paulo-time';
import { ageFromDateOnly, formatPhone } from '../../shared/brazilian-formats';
import { APPOINTMENT_STATUS_LABELS, Appointment, AppointmentStatus, MODALITY_LABELS } from '../agenda/agenda.models';
import { AppointmentFormDialogComponent, AppointmentFormDialogData } from '../agenda/appointment-form-dialog.component';
import {
  DashboardAppointment,
  DashboardAttentionItem,
  DashboardDay,
  DashboardService,
  DashboardSummary,
} from './dashboard.service';

const WEEK_LENGTH = 7;
const CLOCK_REFRESH_MS = 60_000;

/**
 * Página inicial: atendimentos do dia escolhido (faixa de 7 dias), em cards de paciente com o próximo
 * atendimento em destaque; pacientes e pendências ao lado; financeiro discreto no fim (só papéis financeiros).
 * Dados clínicos se limitam à situação e às contagens do prontuário, e só para quem tem acesso clínico.
 */
@Component({
  selector: 'app-dashboard-page',
  imports: [RouterLink, CurrencyPipe, MatButtonModule, MatIconModule, MatProgressBarModule],
  templateUrl: './dashboard.page.html',
  styleUrl: './dashboard.page.scss',
  changeDetection: ChangeDetectionStrategy.OnPush,
})
export class DashboardPage implements OnInit {
  private readonly auth = inject(AuthService);
  private readonly dashboard = inject(DashboardService);
  private readonly dialog = inject(MatDialog);
  private readonly router = inject(Router);
  private readonly destroyRef = inject(DestroyRef);

  protected readonly statusLabels = APPOINTMENT_STATUS_LABELS;
  protected readonly modalityLabels = MODALITY_LABELS;
  protected readonly formatPhone = formatPhone;

  protected readonly summary = signal<DashboardSummary | null>(null);
  protected readonly day = signal<DashboardDay | null>(null);
  protected readonly loading = signal(true);
  protected readonly loadingDay = signal(false);
  protected readonly errorMessage = signal<string | null>(null);
  protected readonly dayError = signal<string | null>(null);
  /** Relógio para "em 40 min"; atualizado a cada minuto. */
  protected readonly now = signal(new Date());

  protected readonly firstName = computed(() => this.auth.session()?.user.fullName.split(' ')[0] ?? '');
  protected readonly isPsychologistOnly = computed(
    () => this.auth.hasAnyRole('Psychologist') && !this.auth.hasAnyRole('Owner', 'ClinicAdmin', 'Receptionist', 'Financial'),
  );
  /** Nome do profissional só ajuda numa clínica com vários psicólogos; no consultório individual é sempre o mesmo. */
  protected readonly showProfessional = computed(
    () => !this.isPsychologistOnly() && this.auth.session()?.activeOrganization?.type === 'Clinic',
  );
  protected readonly canSchedule = computed(() => this.auth.hasAnyRole('Owner', 'ClinicAdmin', 'Receptionist', 'Psychologist'));
  protected readonly seesPatients = computed(() => this.summary()?.activePatients != null);

  protected readonly todayKey = computed(() => this.summary()?.today ?? dateKeyOf(this.now()));
  protected readonly todayLabel = computed(() => {
    const label = formatDateKey(this.todayKey(), { weekday: 'long', day: 'numeric', month: 'long' });
    return label.charAt(0).toLocaleUpperCase('pt-BR') + label.slice(1);
  });

  protected readonly selectedLabel = computed(() => {
    const date = this.day()?.date;
    if (!date) {
      return '';
    }
    const label = formatDateKey(date, { weekday: 'long', day: 'numeric' }).replace('-feira', '');
    return date === this.todayKey() ? `hoje, ${label}` : label;
  });

  protected readonly weekDays = computed(() =>
    (this.day()?.week ?? []).map((d) => ({
      date: d.date,
      weekday: shortWeekday(d.date),
      dayNumber: Number(d.date.slice(8, 10)),
      count: d.activeAppointments,
      selected: d.date === this.day()?.date,
      isToday: d.date === this.todayKey(),
    })),
  );

  protected readonly todaySelected = computed(() => this.day()?.date === this.todayKey());

  /** "8 – 14 dez" ou, na virada do mês, "29 dez – 4 jan". */
  protected readonly weekRange = computed(() => {
    const week = this.day()?.week ?? [];
    if (!week.length) {
      return '';
    }
    const first = week[0].date;
    const last = week[week.length - 1].date;
    const day = (date: string) => Number(date.slice(8, 10));
    const month = (date: string) => formatDateKey(date, { month: 'short' }).replace('.', '');
    return first.slice(0, 7) === last.slice(0, 7)
      ? `${day(first)} – ${day(last)} ${month(last)}`
      : `${day(first)} ${month(first)} – ${day(last)} ${month(last)}`;
  });

  protected readonly dayStats = computed(() => {
    const appointments = (this.day()?.appointments ?? []).map((a) => a.appointment);
    const active = appointments.filter((a) => a.status !== 'Cancelled');
    return {
      total: active.length,
      completed: active.filter((a) => a.status === 'Completed').length,
      upcoming: active.filter((a) => a.status === 'Scheduled' || a.status === 'Confirmed').length,
    };
  });

  protected readonly next = computed(() => this.day()?.next ?? null);
  protected readonly nextLabel = computed(() => {
    const day = this.day();
    const next = day?.appointments.find((a) => a.appointment.id === day.next?.appointmentId);
    if (!day || !next) {
      return '';
    }
    if (day.date !== this.todayKey()) {
      return 'Próxima do dia';
    }
    const minutes = Math.round((new Date(next.appointment.startsAtUtc).getTime() - this.now().getTime()) / 60_000);
    if (minutes <= 0) {
      return 'Em andamento';
    }
    return minutes < 60 ? `Próxima · em ${minutes} min` : `Próxima · às ${timeOf(next.appointment.startsAtUtc)}`;
  });

  /** Requisições em curso: uma nova carga cancela a anterior (troca rápida de dia ou de organização). */
  private summaryRequest?: Subscription;
  private dayRequest?: Subscription;

  private readonly organizationId = computed(() => this.auth.session()?.activeOrganization?.id);

  constructor() {
    // Trocar de organização no menu navega para "/", e a rota reaproveita esta página: sem recarregar, ficariam
    // na tela dados (inclusive financeiros) da organização anterior. Por isso a carga acompanha a organização ativa.
    effect(() => {
      this.organizationId();
      untracked(() => this.reload());
    });
  }

  ngOnInit(): void {
    const timer = setInterval(() => this.now.set(new Date()), CLOCK_REFRESH_MS);
    this.destroyRef.onDestroy(() => {
      clearInterval(timer);
      this.summaryRequest?.unsubscribe();
      this.dayRequest?.unsubscribe();
    });
  }

  protected selectDay(date: string): void {
    if (date !== this.day()?.date) {
      this.loadDay(date, this.day()?.weekStart);
    }
  }

  /** Avança ou volta 7 dias; seleciona hoje se estiver na nova faixa, senão o primeiro dia. */
  protected shiftWeek(direction: 1 | -1): void {
    const current = this.day();
    if (!current) {
      return;
    }
    const weekStart = addDays(current.weekStart, direction * WEEK_LENGTH);
    const today = this.todayKey();
    const containsToday = today >= weekStart && today <= addDays(weekStart, WEEK_LENGTH - 1);
    this.loadDay(containsToday ? today : weekStart, weekStart);
  }

  /** Volta para hoje: mantém a faixa atual se ela já contém hoje; senão, a faixa começa hoje (como ao abrir a página). */
  protected goToday(): void {
    const current = this.day();
    const today = this.todayKey();
    const inCurrentWeek = !!current?.week.some((d) => d.date === today);
    this.loadDay(today, inCurrentWeek ? current!.weekStart : today);
  }

  protected newAppointment(): void {
    const data: AppointmentFormDialogData = { date: this.day()?.date ?? this.todayKey() };
    this.dialog
      .open<AppointmentFormDialogComponent, AppointmentFormDialogData, Appointment>(AppointmentFormDialogComponent, { data })
      .afterClosed()
      .subscribe((saved) => {
        if (saved) {
          this.loadSummary();
          this.loadDay(this.day()?.date, this.day()?.weekStart);
        }
      });
  }

  protected searchPatients(event: Event, term: string): void {
    event.preventDefault();
    const search = term.trim();
    void this.router.navigate(['/pacientes'], search ? { queryParams: { busca: search } } : {});
  }

  protected time(appointment: Appointment): string {
    return timeOf(appointment.startsAtUtc);
  }

  protected initials(name: string): string {
    const parts = name.trim().split(/\s+/).filter(Boolean);
    return ((parts[0]?.[0] ?? '') + (parts.length > 1 ? parts[parts.length - 1][0] : '')).toLocaleUpperCase('pt-BR');
  }

  protected age(birthDate: string | null): number | null {
    return ageFromDateOnly(birthDate);
  }

  protected isNext(item: DashboardAppointment): boolean {
    return item.appointment.id === this.day()?.next?.appointmentId;
  }

  protected isActive(status: AppointmentStatus): boolean {
    return status === 'Scheduled' || status === 'Confirmed';
  }

  /** Linha de detalhes do card: modalidade, unidade, profissional, prontuário e retorno. */
  protected details(item: DashboardAppointment): string {
    const a = item.appointment;
    const parts: string[] = [this.modalityLabels[a.modality]];
    if (a.unitName) {
      parts.push(a.unitName);
    }
    if (this.showProfessional()) {
      parts.push(a.professionalName);
    }
    if (item.recordStatus) {
      parts.push(item.recordStatus === 'Draft' ? 'registro em rascunho' : 'registro finalizado');
    }
    if (this.isActive(a.status) && item.isFirstSession) {
      parts.push('1ª consulta');
    }
    if (a.status === 'NoShow' && !item.patientHasUpcoming) {
      parts.push('sem próxima consulta');
    }
    return parts.join(' · ');
  }

  protected shortDate(utc: string | null): string {
    return utc ? formatDateKey(dateKeyOf(utc), { day: '2-digit', month: '2-digit' }) : '';
  }

  protected monthYear(utc: string): string {
    return formatDateKey(dateKeyOf(utc), { month: '2-digit', year: 'numeric' });
  }

  protected attentionLabel(item: DashboardAttentionItem): string {
    switch (item.reason) {
      case 'draft':
        return 'registro em rascunho';
      case 'no-show':
        return `faltou em ${this.shortDate(item.referenceUtc)} · sem retorno`;
      default:
        return item.referenceUtc ? `sem consulta desde ${this.shortDate(item.referenceUtc)}` : 'sem consulta há 30 dias';
    }
  }

  protected attentionLink(item: DashboardAttentionItem): string[] {
    return item.reason === 'draft' && item.appointmentId ? ['/atendimentos', item.appointmentId] : ['/pacientes', item.patientId];
  }

  private reload(): void {
    this.summary.set(null);
    this.day.set(null);
    this.loading.set(true);
    this.errorMessage.set(null);
    this.loadSummary();
    this.loadDay();
  }

  private loadSummary(): void {
    this.summaryRequest?.unsubscribe();
    this.summaryRequest = this.dashboard.summary().subscribe({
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

  private loadDay(date?: string, weekStart?: string): void {
    this.loadingDay.set(true);
    this.dayError.set(null);
    this.dayRequest?.unsubscribe();
    this.dayRequest = this.dashboard.day(date, weekStart).subscribe({
      next: (day) => {
        this.day.set(day);
        this.loadingDay.set(false);
      },
      error: (error: unknown) => {
        this.loadingDay.set(false);
        this.dayError.set(toApiError(error).userMessage);
      },
    });
  }
}

/** "seg", "ter"... com inicial maiúscula. */
function shortWeekday(date: string): string {
  const label = formatDateKey(date, { weekday: 'short' }).replace('.', '');
  return label.charAt(0).toLocaleUpperCase('pt-BR') + label.slice(1);
}
