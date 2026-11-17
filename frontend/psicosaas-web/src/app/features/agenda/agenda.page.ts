import { BreakpointObserver, Breakpoints } from '@angular/cdk/layout';
import { ChangeDetectionStrategy, Component, DestroyRef, Injector, OnInit, computed, inject, signal } from '@angular/core';
import { takeUntilDestroyed, toObservable } from '@angular/core/rxjs-interop';
import { FormsModule } from '@angular/forms';
import { MatButtonModule } from '@angular/material/button';
import { MatButtonToggleModule } from '@angular/material/button-toggle';
import { MatDialog } from '@angular/material/dialog';
import { MatFormFieldModule } from '@angular/material/form-field';
import { MatIconModule } from '@angular/material/icon';
import { MatProgressBarModule } from '@angular/material/progress-bar';
import { MatSelectModule } from '@angular/material/select';
import { MatSnackBar } from '@angular/material/snack-bar';
import { catchError, of, switchMap, tap } from 'rxjs';

import { AuthService } from '../../core/auth/auth.service';
import { toApiError } from '../../core/http/api-error';
import {
  addDays,
  addMonths,
  formatDateKey,
  monthGridDays,
  startOfWeek,
  todayKey,
  zonedToUtc,
} from '../../core/time/sao-paulo-time';
import { Professional } from '../patients/patients.models';
import { PatientsService } from '../patients/patients.service';
import { APPOINTMENT_STATUS_LABELS, Appointment, AppointmentStatus, CalendarView } from './agenda.models';
import { AppointmentDetailsDialogComponent, AppointmentDetailsResult } from './appointment-details-dialog.component';
import { AppointmentFormDialogComponent, AppointmentFormDialogData } from './appointment-form-dialog.component';
import { AppointmentsService } from './appointments.service';
import { MonthGridComponent } from './month-grid.component';
import { SlotSelection, TimeGridComponent } from './time-grid.component';

@Component({
  selector: 'app-agenda-page',
  imports: [
    FormsModule,
    MatButtonModule,
    MatButtonToggleModule,
    MatIconModule,
    MatFormFieldModule,
    MatSelectModule,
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

  protected readonly statusLegend = Object.entries(APPOINTMENT_STATUS_LABELS) as [AppointmentStatus, string][];

  protected readonly view = signal<CalendarView>(
    inject(BreakpointObserver).isMatched(Breakpoints.Handset) ? 'day' : 'week',
  );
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

  protected readonly title = computed(() => {
    const anchor = this.anchor();
    switch (this.view()) {
      case 'day':
        return formatDateKey(anchor, { weekday: 'long', day: '2-digit', month: 'long', year: 'numeric' });
      case 'week': {
        const days = this.days();
        const first = formatDateKey(days[0], { day: '2-digit', month: 'short' });
        const last = formatDateKey(days[6], { day: '2-digit', month: 'short', year: 'numeric' });
        return `${first} – ${last}`;
      }
      case 'month':
        return formatDateKey(anchor, { month: 'long', year: 'numeric' });
    }
  });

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
