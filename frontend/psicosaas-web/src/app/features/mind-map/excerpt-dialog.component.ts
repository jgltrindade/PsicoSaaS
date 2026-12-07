import { ChangeDetectionStrategy, Component, OnInit, inject, signal } from '@angular/core';
import { FormControl, ReactiveFormsModule, Validators } from '@angular/forms';
import { MatButtonModule } from '@angular/material/button';
import { MAT_DIALOG_DATA, MatDialogModule, MatDialogRef } from '@angular/material/dialog';
import { MatFormFieldModule } from '@angular/material/form-field';
import { MatInputModule } from '@angular/material/input';
import { MatProgressBarModule } from '@angular/material/progress-bar';
import { Observable } from 'rxjs';

import { toApiError } from '../../core/http/api-error';
import { MIND_MAP_LIMITS } from './mind-map.models';

export interface ExcerptDialogData {
  recordLabel: string;
  content: Observable<string>;
}

/** Escolha do trecho de um registro finalizado: o texto completo vem editável para manter só o essencial. */
@Component({
  selector: 'app-excerpt-dialog',
  imports: [ReactiveFormsModule, MatDialogModule, MatButtonModule, MatFormFieldModule, MatInputModule, MatProgressBarModule],
  template: `
    <h2 mat-dialog-title>Trecho do registro de {{ data.recordLabel }}</h2>
    <mat-dialog-content>
      @if (loading()) {
        <mat-progress-bar mode="indeterminate" aria-label="Carregando registro" />
      }
      @if (errorMessage(); as message) {
        <p class="page-error" role="alert">{{ message }}</p>
      }
      <p class="hint">Apague o que não for necessário e mantenha só o trecho que vai para o mapa.</p>
      <mat-form-field appearance="outline" class="field">
        <mat-label>Trecho</mat-label>
        <textarea matInput [formControl]="text" rows="8" [maxlength]="maxLength" data-testid="excerpt-text"></textarea>
        <mat-hint align="end">{{ text.value.length }}/{{ maxLength }}</mat-hint>
        @if (text.hasError('required')) {
          <mat-error>Escreva o trecho.</mat-error>
        }
      </mat-form-field>
    </mat-dialog-content>
    <mat-dialog-actions align="end">
      <button mat-button type="button" mat-dialog-close>Cancelar</button>
      <button mat-flat-button type="button" [disabled]="loading() || text.invalid" (click)="confirm()">Adicionar ao mapa</button>
    </mat-dialog-actions>
  `,
  styles: `
    .field {
      width: 100%;
    }
    .hint {
      margin: 0 0 12px;
      color: var(--mat-sys-on-surface-variant);
    }
  `,
  changeDetection: ChangeDetectionStrategy.OnPush,
})
export class ExcerptDialogComponent implements OnInit {
  protected readonly data = inject<ExcerptDialogData>(MAT_DIALOG_DATA);
  private readonly dialogRef = inject(MatDialogRef<ExcerptDialogComponent, string>);

  protected readonly maxLength = MIND_MAP_LIMITS.maxText;
  protected readonly text = new FormControl('', { nonNullable: true, validators: [Validators.required, Validators.maxLength(MIND_MAP_LIMITS.maxText)] });
  protected readonly loading = signal(true);
  protected readonly errorMessage = signal<string | null>(null);

  ngOnInit(): void {
    this.data.content.subscribe({
      next: (content) => {
        this.text.setValue(content.slice(0, this.maxLength));
        this.loading.set(false);
      },
      error: (error: unknown) => {
        this.loading.set(false);
        this.errorMessage.set(toApiError(error).userMessage);
      },
    });
  }

  protected confirm(): void {
    const value = this.text.value.trim();
    if (value) {
      this.dialogRef.close(value);
    }
  }
}
