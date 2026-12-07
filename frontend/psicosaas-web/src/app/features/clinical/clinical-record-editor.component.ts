import { ChangeDetectionStrategy, Component, DestroyRef, computed, effect, inject, input, output, signal, untracked } from '@angular/core';
import { takeUntilDestroyed } from '@angular/core/rxjs-interop';
import { FormControl, ReactiveFormsModule, Validators } from '@angular/forms';
import { MatButtonModule } from '@angular/material/button';
import { MatFormFieldModule } from '@angular/material/form-field';
import { MatIconModule } from '@angular/material/icon';
import { MatInputModule } from '@angular/material/input';
import { MatSnackBar } from '@angular/material/snack-bar';
import { Observable, debounceTime, merge, of, switchMap } from 'rxjs';

import { toApiError } from '../../core/http/api-error';
import { dateKeyOf, formatDateKey, timeOf } from '../../core/time/sao-paulo-time';
import { CLINICAL_CONTENT_MAX_LENGTH, CLINICAL_NEXT_SESSION_MAX_LENGTH, CLINICAL_STATUS_LABELS, ClinicalRecord } from './clinical.models';
import { ClinicalService } from './clinical.service';

/** Espera depois da última tecla antes de salvar o rascunho sozinho (cada gravação é auditada). */
export const AUTOSAVE_DELAY_MS = 2500;

/** "notes": anotações rápidas durante a sessão; "full": registro completo, finalização e adendos. */
export type ClinicalEditorMode = 'notes' | 'full';

type SaveState = 'idle' | 'dirty' | 'saving' | 'saved' | 'error';

/**
 * Registro clínico do atendimento: rascunho editável pelo autor (salvo automaticamente), campo
 * "Para a próxima sessão", finalização com confirmação e, depois de finalizado, somente adendos.
 * Nas anotações rápidas ("notes") o texto é o mesmo rascunho, só com menos campos à vista.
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
  readonly mode = input<ClinicalEditorMode>('full');

  readonly changed = output<ClinicalRecord>();

  protected readonly statusLabels = CLINICAL_STATUS_LABELS;
  protected readonly maxLength = CLINICAL_CONTENT_MAX_LENGTH;
  protected readonly nextSessionMaxLength = CLINICAL_NEXT_SESSION_MAX_LENGTH;
  protected readonly content = new FormControl('', {
    nonNullable: true,
    validators: [Validators.required, Validators.maxLength(CLINICAL_CONTENT_MAX_LENGTH)],
  });
  protected readonly nextSessionNotes = new FormControl('', {
    nonNullable: true,
    validators: [Validators.maxLength(CLINICAL_NEXT_SESSION_MAX_LENGTH)],
  });
  protected readonly addendumContent = new FormControl('', { nonNullable: true, validators: [Validators.required, Validators.maxLength(20000)] });
  protected readonly addendumReason = new FormControl('', {
    nonNullable: true,
    validators: [Validators.required, Validators.minLength(3), Validators.maxLength(500)],
  });

  protected readonly busy = signal(false);
  protected readonly confirmingFinalize = signal(false);
  protected readonly errorMessage = signal<string | null>(null);
  protected readonly saveState = signal<SaveState>('idle');
  private readonly savedAtUtc = signal<string | null>(null);

  /** Registro que o formulário espelha; trocar de registro (ou finalizar) recarrega os campos. */
  private syncedKey: string | null = null;
  private saving = false;
  private saveAgain = false;

  protected readonly isEditable = computed(() => {
    const record = this.record();
    return record ? record.permissions.canEdit : this.canCreate();
  });

  protected readonly saveLabel = computed(() => {
    switch (this.saveState()) {
      case 'saving':
        return 'Salvando…';
      case 'dirty':
        return 'Alterações não salvas';
      case 'error':
        return 'Não foi possível salvar';
      default: {
        const at = this.savedAtUtc() ?? this.record()?.updatedAtUtc;
        return at ? `Salvo às ${timeOf(at)}` : '';
      }
    }
  });

  constructor() {
    effect(() => {
      const record = this.record();
      const key = record ? `${record.id}:${record.status}` : null;
      untracked(() => {
        if (key === this.syncedKey && key !== null) {
          return; // O próprio salvamento devolveu este registro: mantém o que foi digitado enquanto isso.
        }
        this.syncedKey = key;
        const draft = record?.status === 'Draft';
        this.content.reset(draft ? record.content : '', { emitEvent: false });
        this.nextSessionNotes.reset(draft ? (record.nextSessionNotes ?? '') : '', { emitEvent: false });
        this.confirmingFinalize.set(false);
        this.saveState.set('idle');
        this.savedAtUtc.set(null);
      });
    });

    const changes = merge(this.content.valueChanges, this.nextSessionNotes.valueChanges).pipe(takeUntilDestroyed());
    changes.subscribe(() => {
      if (this.isEditable() && this.saveState() !== 'saving') {
        this.saveState.set('dirty');
      }
    });
    changes.pipe(debounceTime(AUTOSAVE_DELAY_MS)).subscribe(() => this.autosave());

    // Saiu da tela com alterações pendentes: tenta salvar mesmo assim (sem aviso, a página já foi embora).
    inject(DestroyRef).onDestroy(() => {
      if (this.hasPendingChanges() && this.canSave()) {
        this.request().subscribe({ error: () => undefined });
      }
    });
  }

  protected formatInstant(value: string): string {
    return `${formatDateKey(dateKeyOf(value), { day: '2-digit', month: '2-digit', year: 'numeric' })} às ${timeOf(value)}`;
  }

  protected saveDraft(): void {
    if (this.content.invalid || this.nextSessionNotes.invalid) {
      this.content.markAsTouched();
      this.nextSessionNotes.markAsTouched();
      return;
    }
    this.save('Rascunho salvo.');
  }

  protected finalize(): void {
    const record = this.record();
    if (!record || this.content.invalid || this.nextSessionNotes.invalid) {
      this.content.markAsTouched();
      return;
    }

    // Salva o que ainda não foi gravado e só então finaliza: o texto finalizado é o que está na tela.
    const pending = this.hasPendingChanges() ? this.request() : of(record);
    this.busy.set(true);
    this.errorMessage.set(null);
    pending.pipe(switchMap((saved) => this.clinical.finalize(saved.id))).subscribe({
      next: (finalized) => this.succeed(finalized, 'Registro finalizado.'),
      error: (error: unknown) => this.fail(error),
    });
  }

  protected addAddendum(): void {
    const record = this.record();
    if (!record || this.addendumContent.invalid || this.addendumReason.invalid) {
      this.addendumContent.markAsTouched();
      this.addendumReason.markAsTouched();
      return;
    }

    this.busy.set(true);
    this.errorMessage.set(null);
    this.clinical.addAddendum(record.id, this.addendumContent.value, this.addendumReason.value.trim()).subscribe({
      next: (updated) => {
        this.addendumContent.reset();
        this.addendumReason.reset();
        this.succeed(updated, 'Adendo registrado.');
      },
      error: (error: unknown) => this.fail(error),
    });
  }

  private autosave(): void {
    if (this.hasPendingChanges() && this.canSave()) {
      this.save();
    }
  }

  /** Grava o rascunho; uma alteração feita durante a gravação dispara outra ao terminar. */
  private save(successMessage?: string): void {
    if (this.saving) {
      this.saveAgain = true;
      return;
    }

    const content = this.content.value;
    const notes = this.nextSessionNotes.value;
    this.saving = true;
    this.saveState.set('saving');
    this.errorMessage.set(null);

    this.request().subscribe({
      next: (record) => {
        this.saving = false;
        this.syncedKey = `${record.id}:${record.status}`;
        this.savedAtUtc.set(record.updatedAtUtc);
        const unchanged = this.content.value === content && this.nextSessionNotes.value === notes;
        if (unchanged) {
          this.content.markAsPristine();
          this.nextSessionNotes.markAsPristine();
        }
        this.saveState.set(unchanged ? 'saved' : 'dirty');
        this.changed.emit(record);
        if (successMessage) {
          this.snackBar.open(successMessage, 'Fechar', { duration: 3000 });
        }
        if (this.saveAgain || !unchanged) {
          this.saveAgain = false;
          this.autosave();
        }
      },
      error: (error: unknown) => {
        this.saving = false;
        this.saveAgain = false;
        this.saveState.set('error');
        this.errorMessage.set(toApiError(error).userMessage);
      },
    });
  }

  private request(): Observable<ClinicalRecord> {
    const record = this.record();
    const content = this.content.value;
    const notes = this.nextSessionNotes.value;
    return record
      ? this.clinical.updateDraft(record.id, content, notes)
      : this.clinical.create(this.patientId(), this.appointmentId(), content, notes);
  }

  private hasPendingChanges(): boolean {
    return this.content.dirty || this.nextSessionNotes.dirty;
  }

  /** Rascunho vazio não é criado nem gravado (a API exige texto). */
  private canSave(): boolean {
    return this.isEditable() && this.content.value.trim().length > 0 && this.content.valid && this.nextSessionNotes.valid;
  }

  private succeed(record: ClinicalRecord, message: string): void {
    this.busy.set(false);
    this.content.markAsPristine();
    this.nextSessionNotes.markAsPristine();
    this.changed.emit(record);
    this.snackBar.open(message, 'Fechar', { duration: 3000 });
  }

  private fail(error: unknown): void {
    this.busy.set(false);
    this.errorMessage.set(toApiError(error).userMessage);
  }
}
