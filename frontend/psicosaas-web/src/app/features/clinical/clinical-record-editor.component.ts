import { ChangeDetectionStrategy, Component, computed, effect, inject, input, output, signal } from '@angular/core';
import { FormControl, ReactiveFormsModule, Validators } from '@angular/forms';
import { MatButtonModule } from '@angular/material/button';
import { MatFormFieldModule } from '@angular/material/form-field';
import { MatIconModule } from '@angular/material/icon';
import { MatInputModule } from '@angular/material/input';
import { MatSnackBar } from '@angular/material/snack-bar';
import { Observable } from 'rxjs';

import { toApiError } from '../../core/http/api-error';
import { dateKeyOf, formatDateKey, timeOf } from '../../core/time/sao-paulo-time';
import { CLINICAL_CONTENT_MAX_LENGTH, CLINICAL_STATUS_LABELS, ClinicalRecord } from './clinical.models';
import { ClinicalService } from './clinical.service';

/**
 * Registro clínico do atendimento: rascunho editável pelo autor, finalização com confirmação e,
 * depois de finalizado, somente adendos com justificativa.
 */
@Component({
  selector: 'app-clinical-record-editor',
  imports: [ReactiveFormsModule, MatFormFieldModule, MatInputModule, MatButtonModule, MatIconModule],
  templateUrl: './clinical-record-editor.component.html',
  styleUrl: './clinical-record-editor.component.scss',
  changeDetection: ChangeDetectionStrategy.OnPush,
})
export class ClinicalRecordEditorComponent {
  private readonly clinical = inject(ClinicalService);
  private readonly snackBar = inject(MatSnackBar);

  readonly record = input<ClinicalRecord | null>(null);
  readonly patientId = input.required<string>();
  readonly appointmentId = input.required<string>();
  /** Somente o psicólogo da consulta cria o registro. */
  readonly canCreate = input(false);

  readonly changed = output<ClinicalRecord>();

  protected readonly statusLabels = CLINICAL_STATUS_LABELS;
  protected readonly maxLength = CLINICAL_CONTENT_MAX_LENGTH;
  protected readonly content = new FormControl('', {
    nonNullable: true,
    validators: [Validators.required, Validators.maxLength(CLINICAL_CONTENT_MAX_LENGTH)],
  });
  protected readonly addendumContent = new FormControl('', { nonNullable: true, validators: [Validators.required, Validators.maxLength(20000)] });
  protected readonly addendumReason = new FormControl('', {
    nonNullable: true,
    validators: [Validators.required, Validators.minLength(3), Validators.maxLength(500)],
  });

  protected readonly busy = signal(false);
  protected readonly confirmingFinalize = signal(false);
  protected readonly errorMessage = signal<string | null>(null);

  protected readonly isEditable = computed(() => {
    const record = this.record();
    return record ? record.permissions.canEdit : this.canCreate();
  });

  constructor() {
    effect(() => {
      const record = this.record();
      this.content.reset(record?.status === 'Draft' ? record.content : '');
      this.confirmingFinalize.set(false);
    });
  }

  protected formatInstant(value: string): string {
    return `${formatDateKey(dateKeyOf(value), { day: '2-digit', month: '2-digit', year: 'numeric' })} às ${timeOf(value)}`;
  }

  protected saveDraft(): void {
    if (this.content.invalid) {
      this.content.markAsTouched();
      return;
    }

    const record = this.record();
    const value = this.content.value;
    this.run(
      record ? this.clinical.updateDraft(record.id, value) : this.clinical.create(this.patientId(), this.appointmentId(), value),
      'Rascunho salvo.',
    );
  }

  protected finalize(): void {
    const record = this.record();
    if (!record) {
      return;
    }
    if (this.content.dirty) {
      this.errorMessage.set('Salve o rascunho antes de finalizar.');
      return;
    }
    this.run(this.clinical.finalize(record.id), 'Registro finalizado.');
  }

  protected addAddendum(): void {
    const record = this.record();
    if (!record || this.addendumContent.invalid || this.addendumReason.invalid) {
      this.addendumContent.markAsTouched();
      this.addendumReason.markAsTouched();
      return;
    }

    this.run(this.clinical.addAddendum(record.id, this.addendumContent.value, this.addendumReason.value.trim()), 'Adendo registrado.', () => {
      this.addendumContent.reset();
      this.addendumReason.reset();
    });
  }

  private run(request: Observable<ClinicalRecord>, successMessage: string, onSuccess?: () => void): void {
    this.busy.set(true);
    this.errorMessage.set(null);
    request.subscribe({
      next: (record) => {
        this.busy.set(false);
        this.content.markAsPristine();
        onSuccess?.();
        this.changed.emit(record);
        this.snackBar.open(successMessage, 'Fechar', { duration: 3000 });
      },
      error: (error: unknown) => {
        this.busy.set(false);
        this.errorMessage.set(toApiError(error).userMessage);
      },
    });
  }
}
