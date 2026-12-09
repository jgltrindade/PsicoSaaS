import { BreakpointObserver, Breakpoints } from '@angular/cdk/layout';
import { CurrencyPipe } from '@angular/common';
import { ChangeDetectionStrategy, Component, DestroyRef, Injector, OnInit, computed, inject, signal } from '@angular/core';
import { takeUntilDestroyed, toObservable } from '@angular/core/rxjs-interop';
import { MatButtonModule } from '@angular/material/button';
import { MatDialog } from '@angular/material/dialog';
import { MatIconModule } from '@angular/material/icon';
import { MatProgressBarModule } from '@angular/material/progress-bar';
import { MatSnackBar } from '@angular/material/snack-bar';
import { RouterLink } from '@angular/router';
import { catchError, of, switchMap, tap } from 'rxjs';

import { AuthService } from '../../core/auth/auth.service';
import { toApiError } from '../../core/http/api-error';
import {
  addDays,
  addMonths,
  dateKeyOf,
  formatDateKey,
  monthGridDays,
  startOfWeek,
  timeOf,
  todayKey,
  zonedToUtc,
} from '../../core/time/sao-paulo-time';
import { Professional } from '../patients/patients.models';
import { PatientsService } from '../patients/patients.service';
import { APPOINTMENT_STATUS_LABELS, Appointment, CalendarView, MODALITY_LABELS } from './agenda.models';
import { AppointmentDetailsDialogComponent, AppointmentDetailsResult } from './appointment-details-dialog.component';
import { AppointmentFormDialogComponent, AppointmentFormDialogData } from './appointment-form-dialog.component';
import { AppointmentsService } from './appointments.service';
import { MonthGridComponent } from './month-grid.component';
import { SlotSelection, TimeGridComponent } from './time-grid.component';

const PROFESSIONAL_TONES = ['sage', 'sand', 'slate', 'ember', 'plum', 'olive'] as const;

/** Abaixo desta largura o painel lateral desce para baixo da grade (ver agenda.page.scss). */
const STACKED_LAYOUT = '(max-width: 1099.98px)';

/** Número da semana ISO 8601 (segunda a domingo) de uma data AAAA-MM-DD. */
function isoWeek(dateKey: string): number {
  const [y, m, d] = dateKey.split('-').map(Number);
  const date = new Date(Date.UTC(y, m - 1, d));
  date.setUTCDate(date.getUTCDate() + 4 - (date.getUTCDay() || 7));
  const yearStart = Date.UTC(date.getUTCFullYear(), 0, 1);
  return Math.ceil(((date.getTime() - yearStart) / 86_400_000 + 1) / 7);
}

function formatHours(minutes: number): string {
  const h = Math.floor(minutes / 60);
  const m = minutes % 60;
  return m ? `${h}h${String(m).padStart(2, '0')}` : `${h}h`;
}

@Component({
  selector: 'app-agenda-page',
  imports: [
    CurrencyPipe,
    RouterLink,
    MatButtonModule,
    MatIconModule,
    MatProgressBarModule,
    TimeGridComponent,
    MonthGridComponent,
  ],
  templateUrl: './agenda.page.html',
  styleUrl: './agenda.page.scss',
  changeDetection: ChangeDetectionStrategy.OnPush,
})
export class AgendaPage implements OnInit {
  private readonly appointmentsService = inject(AppointmentsService);
  private readonly patientsService = inject(PatientsService);
  private readonly auth = inject(AuthService);
  private readonly dialog = inject(MatDialog);
  private readonly snackBar = inject(MatSnackBar);
  private readonly destroyRef = inject(DestroyRef);
  private readonly injector = inject(Injector);

  private readonly breakpoints = inject(BreakpointObserver);

  protected readonly statusLabels = APPOINTMENT_STATUS_LABELS;
  protected readonly modalityLabels = MODALITY_LABELS;
  protected readonly views: readonly { id: CalendarView; label: string }[] = [
    { id: 'day', label: 'Dia' },
    { id: 'week', label: 'Semana' },
    { id: 'month', label: 'Mês' },
  ];

  protected readonly view = signal<CalendarView>(this.breakpoints.isMatched(Breakpoints.Handset) ? 'day' : 'week');
  /** Consulta escolhida na grade; sem escolha, o painel mostra a próxima em aberto. */
  private readonly selectedId = signal<string | null>(null);
  protected readonly anchor = signal(todayKey());
  protected readonly professionalFilter = signal<string | null>(null);
  protected readonly professionals = signal<Professional[]>([]);
  protected readonly appointments = signal<Appointment[]>([]);
  protected readonly loading = signal(false);
  protected readonly errorMessage = signal<string | null>(null);
  private readonly reloadToken = signal(0);

  protected readonly canSchedule = computed(() => this.auth.hasAnyRole('Owner', 'ClinicAdmin', 'Receptionist', 'Psychologist'));
  /** Quem vê a agenda de toda a organização pode filtrar por profissional. */
  protected readonly canFilterByProfessional = computed(() =>
    this.auth.hasAnyRole('Owner', 'ClinicAdmin', 'Receptionist', 'Financial'),
  );

  protected readonly days = computed(() => {
    const anchor = this.anchor();
    switch (this.view()) {
      case 'day':
        return [anchor];
      case 'week': {
        const start = startOfWeek(anchor);
        return Array.from({ length: 7 }, (_, i) => addDays(start, i));
      }
      case 'month':
        return monthGridDays(anchor);
    }
  });

  /** Título em partes: o trecho em itálico é o mês, como no restante do redesign. */
  protected readonly heading = computed(() => {
    const anchor = this.anchor();
    const month = (key: string) => formatDateKey(key, { month: 'long' });
    const day = (key: string) => formatDateKey(key, { day: 'numeric' });
    const year = anchor.slice(0, 4);
    const tail = year === todayKey().slice(0, 4) ? '' : ` de ${year}`;
    switch (this.view()) {
      case 'day':
        return { lead: `${day(anchor)} de `, accent: month(anchor), tail };
      case 'week': {
        const days = this.days();
        const [first, last] = [days[0], days[6]];
        const lead = month(first) === month(last) ? `${day(first)} – ${day(last)} de ` : `${day(first)} de ${month(first)} – ${day(last)} de `;
        return { lead, accent: month(last), tail };
      }
      case 'month': {
        const name = month(anchor);
        return { lead: '', accent: name.charAt(0).toLocaleUpperCase('pt-BR') + name.slice(1), tail: ` de ${year}` };
      }
    }
  });

  /** Consultas que ocupam horário (canceladas não contam), só do mês exibido na visão mensal. */
  private readonly activeAppointments = computed(() => {
    const month = this.view() === 'month' ? this.anchor().slice(0, 7) : null;
    return this.appointments().filter(
      (a) => a.status !== 'Cancelled' && (!month || dateKeyOf(a.startsAtUtc).startsWith(month)),
    );
  });

  protected readonly eyebrow = computed(() => {
    const count = this.activeAppointments().length;
    const total = `${count} ${count === 1 ? 'consulta' : 'consultas'}`;
    switch (this.view()) {
      case 'day':
        return `${formatDateKey(this.anchor(), { weekday: 'long' })} · ${total}`;
      case 'week':
        return `Semana ${isoWeek(this.days()[0])} · ${total}`;
      case 'month':
        return total;
    }
  });

  /** Um tom de cor por psicólogo, estável enquanto a lista de profissionais não muda. */
  protected readonly tones = computed<Record<string, string>>(() => {
    const ids = this.professionals().length
      ? this.professionals().map((p) => p.userId)
      : [...new Set([...this.appointments()].sort((a, b) => a.professionalName.localeCompare(b.professionalName)).map((a) => a.professionalUserId))];
    return Object.fromEntries(ids.map((id, i) => [id, PROFESSIONAL_TONES[i % PROFESSIONAL_TONES.length]]));
  });

  protected readonly selected = computed(() => {
    const list = this.appointments();
    const chosen = list.find((a) => a.id === this.selectedId());
    if (chosen) {
      return chosen;
    }
    const now = Date.now();
    return (
      list
        .filter((a) => (a.status === 'Scheduled' || a.status === 'Confirmed') && new Date(a.endsAtUtc).getTime() >= now)
        .sort((a, b) => a.startsAtUtc.localeCompare(b.startsAtUtc))[0] ?? null
    );
  });

  /** Horas marcadas por psicólogo no período; a barra é relativa a quem tem mais horas. */
  protected readonly occupation = computed(() => {
    const rows = new Map<string, { id: string; name: string; count: number; minutes: number }>();
    for (const a of this.activeAppointments()) {
      const row = rows.get(a.professionalUserId) ?? { id: a.professionalUserId, name: a.professionalName, count: 0, minutes: 0 };
      row.count += 1;
      row.minutes += a.durationMinutes;
      rows.set(a.professionalUserId, row);
    }
    const list = [...rows.values()].sort((a, b) => b.minutes - a.minutes);
    const max = list[0]?.minutes ?? 0;
    return list.map((row) => ({
      ...row,
      hours: formatHours(row.minutes),
      percent: max ? Math.max(4, Math.round((row.minutes / max) * 100)) : 0,
    }));
  });

  protected readonly periodWord = computed(() => ({ day: 'do dia', week: 'da semana', month: 'do mês' })[this.view()]);

  private readonly query = computed(() => {
    const days = this.days();
    return {
      from: zonedToUtc(days[0], '00:00'),
      to: zonedToUtc(addDays(days[days.length - 1], 1), '00:00'),
      professionalUserId: this.professionalFilter(),
      reload: this.reloadToken(),
    };
  });

  ngOnInit(): void {
    if (this.canFilterByProfessional()) {
      this.patientsService.professionals().subscribe({ next: (list) => this.professionals.set(list) });
    }

    // ngOnInit não é contexto de injeção: o injector precisa ser informado explicitamente.
    toObservable(this.query, { injector: this.injector })
      .pipe(
        tap(() => {
          this.loading.set(true);
          this.errorMessage.set(null);
        }),
        switchMap((query) =>
          this.appointmentsService.list(query).pipe(
            catchError((error: unknown) => {
              this.errorMessage.set(toApiError(error).userMessage);
              return of([] as Appointment[]);
            }),
          ),
        ),
        takeUntilDestroyed(this.destroyRef),
      )
      .subscribe((appointments) => {
        this.appointments.set(appointments);
        this.loading.set(false);
      });
  }

  protected filterBy(userId: string | null): void {
    // Clicar no único psicólogo filtrado volta a mostrar todos.
    this.professionalFilter.set(userId && this.professionalFilter() === userId ? null : userId);
  }

  protected isShown(userId: string): boolean {
    const filter = this.professionalFilter();
    return !filter || filter === userId;
  }

  /** Na tela larga a consulta abre no painel ao lado; na estreita, direto nos detalhes. */
  protected select(appointment: Appointment): void {
    if (this.breakpoints.isMatched(STACKED_LAYOUT)) {
      this.openDetails(appointment);
    } else {
      this.selectedId.set(appointment.id);
    }
  }

  protected isOpen(appointment: Appointment): boolean {
    return appointment.status === 'Scheduled' || appointment.status === 'Confirmed';
  }

  protected reschedule(appointment: Appointment): void {
    this.openForm({ appointment });
  }

  protected selectedLabel(appointment: Appointment): string {
    const key = dateKeyOf(appointment.startsAtUtc);
    const weekday = formatDateKey(key, { weekday: 'short' }).replace('.', '');
    const day = `${weekday.charAt(0).toLocaleUpperCase('pt-BR')}${weekday.slice(1)} ${formatDateKey(key, { day: 'numeric' })}`;
    return `${this.selectedId() === appointment.id ? 'Selecionada' : 'Próxima'} · ${day}`;
  }

  protected timeRange(appointment: Appointment): string {
    return `${timeOf(appointment.startsAtUtc)} – ${timeOf(appointment.endsAtUtc)}`;
  }

  protected setView(view: CalendarView): void {
    this.view.set(view);
  }

  protected move(direction: -1 | 1): void {
    const anchor = this.anchor();
    switch (this.view()) {
      case 'day':
        this.anchor.set(addDays(anchor, direction));
        break;
      case 'week':
        this.anchor.set(addDays(anchor, 7 * direction));
        break;
      case 'month':
        this.anchor.set(addMonths(anchor, direction));
        break;
    }
  }

  protected goToToday(): void {
    this.anchor.set(todayKey());
  }

  protected openDay(dateKey: string): void {
    this.anchor.set(dateKey);
    this.view.set('day');
  }

  protected newAppointment(slot?: SlotSelection): void {
    this.openForm({ date: slot?.date ?? this.anchor(), time: slot?.time });
  }

  protected openDetails(appointment: Appointment): void {
    this.dialog
      .open<AppointmentDetailsDialogComponent, Appointment, AppointmentDetailsResult>(AppointmentDetailsDialogComponent, {
        data: appointment,
      })
      .afterClosed()
      .subscribe((result) => {
        if (result?.action === 'edit') {
          this.openForm({ appointment: result.appointment });
        } else if (result?.action === 'changed') {
          this.snackBar.open(`Consulta ${APPOINTMENT_STATUS_LABELS[result.appointment.status].toLowerCase()}.`, 'Fechar', {
            duration: 4000,
          });
          this.reload();
        }
      });
  }

  private openForm(data: AppointmentFormDialogData): void {
    this.dialog
      .open<AppointmentFormDialogComponent, AppointmentFormDialogData, Appointment>(AppointmentFormDialogComponent, { data })
      .afterClosed()
      .subscribe((saved) => {
        if (saved) {
          this.snackBar.open(data.appointment ? 'Consulta atualizada.' : 'Consulta agendada.', 'Fechar', { duration: 4000 });
          this.reload();
        }
      });
  }

  private reload(): void {
    this.reloadToken.update((value) => value + 1);
  }
}
