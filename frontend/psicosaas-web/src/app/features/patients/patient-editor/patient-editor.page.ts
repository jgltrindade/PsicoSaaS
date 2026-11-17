import { ChangeDetectionStrategy, Component, OnInit, inject, input, signal, viewChild } from '@angular/core';
import { MatProgressBarModule } from '@angular/material/progress-bar';
import { MatSnackBar } from '@angular/material/snack-bar';
import { Router } from '@angular/router';

import { AuthService } from '../../../core/auth/auth.service';
import { toApiError } from '../../../core/http/api-error';
import { PatientFormComponent } from '../patient-form/patient-form.component';
import { PatientDetail, PatientFormValue, Professional } from '../patients.models';
import { PatientsService } from '../patients.service';

/** Cadastro (sem id) e edição (com id na rota) de paciente. */
@Component({
  selector: 'app-patient-editor-page',
  imports: [PatientFormComponent, MatProgressBarModule],
  template: `
    <header class="page-header">
      <h1 class="page-header__title">{{ id() ? 'Editar paciente' : 'Novo paciente' }}</h1>
    </header>

    @if (errorMessage(); as message) {
      <p class="page-error" role="alert">{{ message }}</p>
    }

    @if (loading()) {
      <mat-progress-bar mode="indeterminate" aria-label="Carregando paciente" />
    } @else if (!id() || patient()) {
      <app-patient-form
        [patient]="patient()"
        [professionals]="professionals()"
        [submitting]="saving()"
        [submitLabel]="id() ? 'Salvar alterações' : 'Cadastrar paciente'"
        (submitted)="save($event)"
        (cancelled)="cancel()"
      />
    }
  `,
  changeDetection: ChangeDetectionStrategy.OnPush,
})
export class PatientEditorPage implements OnInit {
  private readonly patients = inject(PatientsService);
  private readonly auth = inject(AuthService);
  private readonly router = inject(Router);
  private readonly snackBar = inject(MatSnackBar);
  private readonly form = viewChild(PatientFormComponent);

  /** Parâmetro de rota (withComponentInputBinding). */
  readonly id = input<string>();

  protected readonly patient = signal<PatientDetail | null>(null);
  protected readonly professionals = signal<Professional[] | null>(null);
  protected readonly loading = signal(false);
  protected readonly saving = signal(false);
  protected readonly errorMessage = signal<string | null>(null);

  ngOnInit(): void {
    const id = this.id();
    if (id) {
      this.loading.set(true);
      this.patients.get(id).subscribe({
        next: (patient) => {
          this.loading.set(false);
          if (!patient.permissions.canEdit) {
            void this.router.navigate(['/pacientes', id]);
            return;
          }
          this.patient.set(patient);
        },
        error: (error: unknown) => {
          this.loading.set(false);
          this.errorMessage.set(toApiError(error).userMessage);
        },
      });
    } else if (this.auth.hasAnyRole('Owner', 'ClinicAdmin', 'Receptionist')) {
      this.patients.professionals().subscribe({ next: (list) => this.professionals.set(list) });
    }
  }

  protected save(value: PatientFormValue): void {
    const id = this.id();
    this.saving.set(true);
    this.errorMessage.set(null);

    const request = id ? this.patients.update(id, value) : this.patients.create(value);
    request.subscribe({
      next: (patient) => {
        this.snackBar.open(id ? 'Paciente atualizado.' : 'Paciente cadastrado.', 'Fechar', { duration: 4000 });
        void this.router.navigate(['/pacientes', patient.id]);
      },
      error: (error: unknown) => {
        this.saving.set(false);
        const apiError = toApiError(error);
        this.errorMessage.set(apiError.userMessage);
        this.form()?.applyServerErrors(apiError.fieldErrors);
      },
    });
  }

  protected cancel(): void {
    const id = this.id();
    void this.router.navigate(id ? ['/pacientes', id] : ['/pacientes']);
  }
}
