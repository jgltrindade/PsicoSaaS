import { ChangeDetectionStrategy, Component, OnInit, computed, inject, input, signal } from '@angular/core';
import { FormControl, ReactiveFormsModule } from '@angular/forms';
import { MatButtonModule } from '@angular/material/button';
import { MatCardModule } from '@angular/material/card';
import { MatFormFieldModule } from '@angular/material/form-field';
import { MatIconModule } from '@angular/material/icon';
import { MatListModule } from '@angular/material/list';
import { MatProgressBarModule } from '@angular/material/progress-bar';
import { MatSelectModule } from '@angular/material/select';
import { MatSnackBar } from '@angular/material/snack-bar';
import { RouterLink } from '@angular/router';
import { Observable } from 'rxjs';

import { toApiError } from '../../../core/http/api-error';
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
  ],
  templateUrl: './patient-detail.page.html',
  styleUrl: './patient-detail.page.scss',
  changeDetection: ChangeDetectionStrategy.OnPush,
})
export class PatientDetailPage implements OnInit {
  private readonly patients = inject(PatientsService);
  private readonly snackBar = inject(MatSnackBar);

  /** Parâmetro de rota (withComponentInputBinding). */
  readonly id = input.required<string>();

  protected readonly statusLabels = PATIENT_STATUS_LABELS;
  protected readonly patient = signal<PatientDetail | null>(null);
  protected readonly allProfessionals = signal<Professional[]>([]);
  protected readonly loading = signal(true);
  protected readonly updatingAssignments = signal(false);
  protected readonly errorMessage = signal<string | null>(null);
  protected readonly professionalControl = new FormControl<string | null>(null);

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
