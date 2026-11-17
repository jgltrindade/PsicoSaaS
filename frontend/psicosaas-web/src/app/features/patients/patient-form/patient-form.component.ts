import { ChangeDetectionStrategy, Component, effect, inject, input, output } from '@angular/core';
import { NonNullableFormBuilder, ReactiveFormsModule, Validators } from '@angular/forms';
import { MatButtonModule } from '@angular/material/button';
import { MatFormFieldModule } from '@angular/material/form-field';
import { MatIconModule } from '@angular/material/icon';
import { MatInputModule } from '@angular/material/input';
import { MatSelectModule } from '@angular/material/select';

import { brazilianPhoneValidator, cpfValidator, formatCpf, formatPhone, todayDateOnly } from '../../../shared/brazilian-formats';
import { PATIENT_STATUS_LABELS } from '../../../shared/labels';
import { PatientDetail, PatientFormValue, PatientStatus, Professional } from '../patients.models';

/** Formulário reutilizado no cadastro e na edição de pacientes (somente dados administrativos). */
@Component({
  selector: 'app-patient-form',
  imports: [ReactiveFormsModule, MatFormFieldModule, MatInputModule, MatSelectModule, MatButtonModule, MatIconModule],
  templateUrl: './patient-form.component.html',
  styleUrl: './patient-form.component.scss',
  changeDetection: ChangeDetectionStrategy.OnPush,
})
export class PatientFormComponent {
  /** Paciente para edição; ausente no cadastro. */
  readonly patient = input<PatientDetail | null>(null);
  /** Psicólogos disponíveis para vínculo no cadastro (exibido apenas quando informado). */
  readonly professionals = input<Professional[] | null>(null);
  readonly submitting = input(false);
  readonly submitLabel = input('Salvar');

  readonly submitted = output<PatientFormValue>();
  readonly cancelled = output<void>();

  protected readonly today = todayDateOnly();
  protected readonly statuses: { value: PatientStatus; label: string }[] = [
    { value: 'Active', label: PATIENT_STATUS_LABELS.Active },
    { value: 'Inactive', label: PATIENT_STATUS_LABELS.Inactive },
  ];

  protected readonly form = inject(NonNullableFormBuilder).group({
    fullName: ['', [Validators.required, Validators.minLength(3), Validators.maxLength(200)]],
    birthDate: [''],
    phone: ['', [Validators.required, brazilianPhoneValidator]],
    email: ['', [Validators.email, Validators.maxLength(256)]],
    cpf: ['', cpfValidator],
    emergencyContactName: ['', Validators.maxLength(200)],
    emergencyContactPhone: ['', brazilianPhoneValidator],
    administrativeNotes: ['', Validators.maxLength(1000)],
    status: ['Active' as PatientStatus],
    professionalUserIds: [[] as string[]],
  });

  constructor() {
    effect(() => {
      const patient = this.patient();
      if (patient) {
        this.form.reset({
          fullName: patient.fullName,
          birthDate: patient.birthDate ?? '',
          phone: formatPhone(patient.phone),
          email: patient.email ?? '',
          cpf: patient.cpf ? formatCpf(patient.cpf) : '',
          emergencyContactName: patient.emergencyContactName ?? '',
          emergencyContactPhone: patient.emergencyContactPhone ? formatPhone(patient.emergencyContactPhone) : '',
          administrativeNotes: patient.administrativeNotes ?? '',
          status: patient.status,
          professionalUserIds: [],
        });
      }
    });
  }

  protected submit(): void {
    if (this.form.invalid || this.submitting()) {
      this.form.markAllAsTouched();
      return;
    }

    const value = this.form.getRawValue();
    this.submitted.emit({
      fullName: value.fullName.trim(),
      birthDate: value.birthDate || null,
      phone: value.phone,
      email: emptyToNull(value.email),
      cpf: emptyToNull(value.cpf),
      emergencyContactName: emptyToNull(value.emergencyContactName),
      emergencyContactPhone: emptyToNull(value.emergencyContactPhone),
      administrativeNotes: emptyToNull(value.administrativeNotes),
      status: value.status,
      professionalUserIds: value.professionalUserIds,
    });
  }

  /** Mensagens de validação vindas da API (chaves em camelCase). */
  applyServerErrors(errors: Readonly<Record<string, readonly string[]>>): void {
    for (const [field, messages] of Object.entries(errors)) {
      const control = this.form.get(field);
      if (control && messages.length > 0) {
        control.setErrors({ server: messages[0] });
        control.markAsTouched();
      }
    }
  }
}

function emptyToNull(value: string): string | null {
  const trimmed = value.trim();
  return trimmed.length > 0 ? trimmed : null;
}
