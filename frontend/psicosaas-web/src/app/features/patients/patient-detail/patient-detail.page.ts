import { ChangeDetectionStrategy, Component, OnInit, computed, inject, input, signal } from '@angular/core';
import { FormControl, ReactiveFormsModule } from '@angular/forms';
import { MatButtonModule } from '@angular/material/button';
import { MatCardModule } from '@angular/material/card';
import { MatDialog } from '@angular/material/dialog';
import { MatFormFieldModule } from '@angular/material/form-field';
import { MatIconModule } from '@angular/material/icon';
import { MatListModule } from '@angular/material/list';
import { MatProgressBarModule } from '@angular/material/progress-bar';
import { MatSelectModule } from '@angular/material/select';
import { MatSnackBar } from '@angular/material/snack-bar';
import { CurrencyPipe } from '@angular/common';
import { RouterLink } from '@angular/router';
import { Observable } from 'rxjs';

import { AuthService } from '../../../core/auth/auth.service';
import { toApiError } from '../../../core/http/api-error';
import { dateKeyOf, formatDateKey, timeOf } from '../../../core/time/sao-paulo-time';
import { APPOINTMENT_STATUS_LABELS, Appointment } from '../../agenda/agenda.models';
import { AppointmentFormDialogComponent, AppointmentFormDialogData } from '../../agenda/appointment-form-dialog.component';
import { AppointmentsService } from '../../agenda/appointments.service';
import { CLINICAL_STATUS_LABELS, ClinicalRecordSummary } from '../../clinical/clinical.models';
import { ClinicalService } from '../../clinical/clinical.service';
import { CHARGE_STATUS_LABELS, Charge } from '../../finance/finance.models';
import { FinanceService } from '../../finance/finance.service';
import { ageFromDateOnly } from '../../../shared/brazilian-formats';
import { CpfPipe, DateOnlyPipe, PhonePipe } from '../../../shared/format.pipes';
import { PATIENT_STATUS_LABELS } from '../../../shared/labels';
import { PatientDetail, Professional } from '../patients.models';
import { PatientsService } from '../patients.service';

@Component({
  selector: 'app-patient-detail-page',
  imports: [
    ReactiveFormsModule,
    RouterLink,
    MatCardModule,
    MatButtonModule,
    MatIconModule,
    MatListModule,
    MatFormFieldModule,
    MatSelectModule,
    MatProgressBarModule,
    PhonePipe,
    CpfPipe,
    DateOnlyPipe,
    CurrencyPipe,
  ],
  templateUrl: './patient-detail.page.html',
  styleUrl: './patient-detail.page.scss',
  changeDetection: ChangeDetectionStrategy.OnPush,
})
export class PatientDetailPage implements OnInit {
  private readonly patients = inject(PatientsService);
  private readonly snackBar = inject(MatSnackBar);
  private readonly appointmentsService = inject(AppointmentsService);
  private readonly auth = inject(AuthService);
  private readonly dialog = inject(MatDialog);
  private readonly clinical = inject(ClinicalService);
  private readonly finance = inject(FinanceService);

  /** Parâmetro de rota (withComponentInputBinding). */
  readonly id = input.required<string>();

  protected readonly statusLabels = PATIENT_STATUS_LABELS;
  protected readonly patient = signal<PatientDetail | null>(null);
  protected readonly allProfessionals = signal<Professional[]>([]);
  protected readonly loading = signal(true);
  protected readonly updatingAssignments = signal(false);
  protected readonly errorMessage = signal<string | null>(null);
  protected readonly professionalControl = new FormControl<string | null>(null);
  protected readonly appointmentStatusLabels = APPOINTMENT_STATUS_LABELS;
  protected readonly appointments = signal<Appointment[]>([]);
  protected readonly appointmentsTotal = signal(0);
  protected readonly clinicalStatusLabels = CLINICAL_STATUS_LABELS;
  /** Prontuário: carregado apenas para psicólogo vinculado (a API valida novamente). */
  protected readonly clinicalRecords = signal<ClinicalRecordSummary[]>([]);
  /** Resumo financeiro: somente papéis do financeiro (a API valida novamente). */
  protected readonly canSeeFinance = computed(() => this.auth.hasAnyRole('Owner', 'ClinicAdmin', 'Financial'));
  protected readonly chargeStatusLabels = CHARGE_STATUS_LABELS;
  protected readonly charges = signal<Charge[]>([]);
  protected readonly chargesTotal = signal(0);

  protected readonly canSchedule = computed(() => {
    const patient = this.patient();
    return (
      !!patient &&
      patient.status === 'Active' &&
      patient.professionals.length > 0 &&
      this.auth.hasAnyRole('Owner', 'ClinicAdmin', 'Receptionist', 'Psychologist')
    );
  });

  protected readonly age = computed(() => ageFromDateOnly(this.patient()?.birthDate));
  protected readonly availableProfessionals = computed(() => {
    const assigned = new Set(this.patient()?.professionals.map((p) => p.userId));
    return this.allProfessionals().filter((p) => !assigned.has(p.userId));
  });

  ngOnInit(): void {
    this.patients.get(this.id()).subscribe({
      next: (patient) => {
        this.patient.set(patient);
        this.loading.set(false);
        this.loadAppointments();
        if (this.canSeeFinance()) {
          this.finance.listCharges({ patientId: patient.id, page: 1, pageSize: 5 }).subscribe({
            next: (result) => {
              this.charges.set(result.items);
              this.chargesTotal.set(result.totalCount);
            },
          });
        }
        if (patient.permissions.canAccessClinical) {
          this.clinical.listForPatient(patient.id).subscribe({ next: (records) => this.clinicalRecords.set(records) });
        }
        if (patient.permissions.canManageAssignments) {
          this.patients.professionals().subscribe({ next: (list) => this.allProfessionals.set(list) });
        }
      },
      error: (error: unknown) => {
        this.loading.set(false);
        this.errorMessage.set(toApiError(error).userMessage);
      },
    });
  }

  protected assign(): void {
    const professionalId = this.professionalControl.value;
    if (professionalId) {
      this.updateAssignments(this.patients.assign(this.id(), professionalId), 'Psicólogo vinculado.');
    }
  }

  protected unassign(professional: Professional): void {
    this.updateAssignments(this.patients.unassign(this.id(), professional.userId), `Vínculo com ${professional.fullName} encerrado.`);
  }

  protected formatAppointment(appointment: Appointment): string {
    const date = formatDateKey(dateKeyOf(appointment.startsAtUtc), { day: '2-digit', month: '2-digit', year: 'numeric' });
    return `${date} às ${timeOf(appointment.startsAtUtc)}`;
  }

  protected formatRecordDate(record: ClinicalRecordSummary): string {
    const instant = record.appointmentStartsAtUtc ?? record.createdAtUtc;
    return formatDateKey(dateKeyOf(instant), { day: '2-digit', month: '2-digit', year: 'numeric' });
  }

  protected scheduleAppointment(): void {
    const patient = this.patient();
    if (!patient) {
      return;
    }

    const data: AppointmentFormDialogData = {
      patient: { id: patient.id, fullName: patient.fullName, professionals: patient.professionals },
    };
    this.dialog
      .open<AppointmentFormDialogComponent, AppointmentFormDialogData, Appointment>(AppointmentFormDialogComponent, { data })
      .afterClosed()
      .subscribe((saved) => {
        if (saved) {
          this.snackBar.open('Consulta agendada.', 'Fechar', { duration: 4000 });
          this.loadAppointments();
        }
      });
  }

  private loadAppointments(): void {
    this.appointmentsService.listForPatient(this.id(), 5).subscribe({
      next: (result) => {
        this.appointments.set(result.items);
        this.appointmentsTotal.set(result.totalCount);
      },
    });
  }

  private updateAssignments(request: Observable<PatientDetail>, successMessage: string): void {
    this.updatingAssignments.set(true);
    request.subscribe({
      next: (patient) => {
        this.patient.set(patient);
        this.professionalControl.reset(null);
        this.updatingAssignments.set(false);
        this.snackBar.open(successMessage, 'Fechar', { duration: 4000 });
      },
      error: (error: unknown) => {
        this.updatingAssignments.set(false);
        this.snackBar.open(toApiError(error).userMessage, 'Fechar', { duration: 6000 });
      },
    });
  }
}
