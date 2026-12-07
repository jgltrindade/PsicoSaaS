import { ChangeDetectionStrategy, Component, Injector, OnInit, computed, inject, input, signal } from '@angular/core';
import { FormControl, ReactiveFormsModule } from '@angular/forms';
import { MatButtonModule } from '@angular/material/button';
import { MatDialog } from '@angular/material/dialog';
import { MatFormFieldModule } from '@angular/material/form-field';
import { MatIconModule } from '@angular/material/icon';
import { MatProgressBarModule } from '@angular/material/progress-bar';
import { MatSelectModule } from '@angular/material/select';
import { MatSnackBar } from '@angular/material/snack-bar';
import { MatTabsModule } from '@angular/material/tabs';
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
import { MindMapCanvasComponent } from '../../mind-map/mind-map-canvas.component';
import { MindMapExpandedData, MindMapExpandedDialogComponent } from '../../mind-map/mind-map-expanded.dialog';
import { MindMapStore } from '../../mind-map/mind-map.store';
import { PatientDetail, Professional } from '../patients.models';
import { PatientsService } from '../patients.service';

/** Tamanho do trecho do último registro exibido na faixa do prontuário. */
const EXCERPT_LENGTH = 320;

/**
 * Página do paciente: cartão único com dados e contato, faixa do prontuário em destaque (só psicólogo
 * vinculado) e abas para mapa mental, consultas, financeiro e observações. O mapa pode ser ampliado
 * para a tela toda, com o prontuário ao lado.
 */
@Component({
  selector: 'app-patient-detail-page',
  imports: [
    ReactiveFormsModule,
    RouterLink,
    MatButtonModule,
    MatIconModule,
    MatFormFieldModule,
    MatSelectModule,
    MatProgressBarModule,
    MatTabsModule,
    MindMapCanvasComponent,
    PhonePipe,
    CpfPipe,
    DateOnlyPipe,
    CurrencyPipe,
  ],
  providers: [MindMapStore],
  templateUrl: './patient-detail.page.html',
  styleUrl: './patient-detail.page.scss',
  changeDetection: ChangeDetectionStrategy.OnPush,
})
export class PatientDetailPage implements OnInit {
  private readonly injector = inject(Injector);
  private readonly mindMap = inject(MindMapStore);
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
  protected readonly initials = computed(() => {
    const parts = (this.patient()?.fullName ?? '').trim().split(/\s+/).filter(Boolean);
    return ((parts[0]?.[0] ?? '') + (parts.length > 1 ? parts[parts.length - 1][0] : '')).toLocaleUpperCase('pt-BR');
  });

  /** Faixa do prontuário: registro mais recente (com trecho), os anteriores e contagens. */
  protected readonly latestRecord = computed(() => this.clinicalRecords()[0] ?? null);
  protected readonly latestExcerpt = signal<string | null>(null);
  protected readonly olderRecords = computed(() => this.clinicalRecords().slice(1, 4));
  protected readonly draftCount = computed(() => this.clinicalRecords().filter((r) => r.status === 'Draft').length);
  protected readonly audioCount = computed(() => this.mindMap.material()?.audios.length ?? 0);

  /** Consulta mais recente do próprio psicólogo, já iniciada e ainda sem registro. */
  protected readonly pendingAppointment = computed(() => {
    const recorded = new Set(this.clinicalRecords().map((r) => r.appointmentId));
    const now = Date.now();
    return (
      this.appointments().find(
        (a) =>
          a.permissions.canAccessClinical &&
          (a.status === 'Scheduled' || a.status === 'Confirmed' || a.status === 'Completed') &&
          Date.parse(a.startsAtUtc) <= now &&
          !recorded.has(a.id),
      ) ?? null
    );
  });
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
          this.mindMap.load(patient.id);
          this.clinical.listForPatient(patient.id).subscribe({
            next: (records) => {
              this.clinicalRecords.set(records);
              this.loadLatestExcerpt();
            },
          });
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

  protected formatShortDate(instant: string): string {
    return formatDateKey(dateKeyOf(instant), { day: '2-digit', month: '2-digit' });
  }

  /** Mapa mental em tela cheia (proposta 3), compartilhando o mesmo estado da página. */
  protected openExpandedMap(): void {
    const patient = this.patient();
    if (!patient) {
      return;
    }

    this.dialog.open<MindMapExpandedDialogComponent, MindMapExpandedData>(MindMapExpandedDialogComponent, {
      data: { patient },
      injector: this.injector,
      width: '100vw',
      height: '100vh',
      maxWidth: '100vw',
      maxHeight: '100vh',
      panelClass: 'mm-fullscreen-panel',
      ariaLabel: `Mapa mental de ${patient.fullName}`,
    })
      // Fechado pelo botão ou pelo Esc: salva na hora o que estiver pendente.
      .afterClosed()
      .subscribe(() => this.mindMap.flush());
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

  /** Trecho do registro mais recente (a leitura do conteúdo é auditada pela API). */
  private loadLatestExcerpt(): void {
    const latest = this.latestRecord();
    if (!latest) {
      this.latestExcerpt.set(null);
      return;
    }

    this.clinical.get(latest.id).subscribe({
      next: (record) => {
        const text = record.content.replace(/\s+/g, ' ').trim();
        this.latestExcerpt.set(text.length > EXCERPT_LENGTH ? `${text.slice(0, EXCERPT_LENGTH).trimEnd()}…` : text);
      },
      error: () => this.latestExcerpt.set(null),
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
