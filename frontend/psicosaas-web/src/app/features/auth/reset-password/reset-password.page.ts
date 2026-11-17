import { ChangeDetectionStrategy, Component, computed, inject, input, signal } from '@angular/core';
import { AbstractControl, NonNullableFormBuilder, ReactiveFormsModule, ValidationErrors, Validators } from '@angular/forms';
import { MatButtonModule } from '@angular/material/button';
import { MatCardModule } from '@angular/material/card';
import { MatFormFieldModule } from '@angular/material/form-field';
import { MatInputModule } from '@angular/material/input';
import { MatProgressBarModule } from '@angular/material/progress-bar';
import { Router, RouterLink } from '@angular/router';

import { toApiError } from '../../../core/http/api-error';
import { PASSWORD_PATTERN } from '../../../shared/password';
import { PasswordResetService } from '../password-reset.service';

function passwordsMatch(group: AbstractControl): ValidationErrors | null {
  const { password, confirmation } = group.value as { password: string; confirmation: string };
  return password && confirmation && password !== confirmation ? { passwordMismatch: true } : null;
}

@Component({
  selector: 'app-reset-password-page',
  imports: [ReactiveFormsModule, RouterLink, MatCardModule, MatFormFieldModule, MatInputModule, MatButtonModule, MatProgressBarModule],
  template: `
    <div class="auth-page">
      <mat-card class="auth-card" appearance="outlined">
        @if (submitting()) {
          <mat-progress-bar mode="indeterminate" aria-label="Salvando nova senha" />
        }
        <mat-card-header>
          <mat-card-title><h1 class="auth-card__title">Definir nova senha</h1></mat-card-title>
          <mat-card-subtitle>Ao concluir, todas as sessões abertas serão encerradas.</mat-card-subtitle>
        </mat-card-header>

        <mat-card-content>
          @if (!hasLink()) {
            <p class="auth-card__error" role="alert" data-testid="reset-invalid-link">
              Link de redefinição incompleto. Solicite um novo link.
            </p>
          } @else {
            @if (errorMessage(); as message) {
              <p class="auth-card__error" role="alert" data-testid="reset-error">{{ message }}</p>
            }
            <form [formGroup]="form" (ngSubmit)="submit()" novalidate class="auth-form">
              <mat-form-field appearance="outline">
                <mat-label>Nova senha</mat-label>
                <input matInput type="password" formControlName="password" autocomplete="new-password" required />
                <mat-hint>Mínimo de 10 caracteres, com maiúscula, minúscula e número.</mat-hint>
                @if (form.controls.password.hasError('required')) {
                  <mat-error>Informe a nova senha.</mat-error>
                } @else if (form.controls.password.invalid) {
                  <mat-error>Use 10+ caracteres com maiúscula, minúscula e número.</mat-error>
                }
              </mat-form-field>
              <mat-form-field appearance="outline">
                <mat-label>Confirme a nova senha</mat-label>
                <input matInput type="password" formControlName="confirmation" autocomplete="new-password" required />
                @if (form.controls.confirmation.hasError('required')) {
                  <mat-error>Confirme a nova senha.</mat-error>
                }
              </mat-form-field>
              @if (form.hasError('passwordMismatch') && form.controls.confirmation.touched) {
                <p class="auth-card__error" role="alert">As senhas não conferem.</p>
              }
              <button mat-flat-button type="submit" [disabled]="submitting()">Salvar nova senha</button>
            </form>
          }
        </mat-card-content>

        <mat-card-actions class="auth-card__footer">
          <a mat-button routerLink="/esqueci-senha">Solicitar novo link</a>
          <a mat-button routerLink="/login">Voltar para o login</a>
        </mat-card-actions>
      </mat-card>
    </div>
  `,
  styleUrl: '../auth-page.scss',
  changeDetection: ChangeDetectionStrategy.OnPush,
})
export class ResetPasswordPage {
  private readonly service = inject(PasswordResetService);
  private readonly router = inject(Router);

  /** Parâmetros do link (withComponentInputBinding): ?uid=...&token=... */
  readonly uid = input<string>();
  readonly token = input<string>();

  protected readonly hasLink = computed(() => !!this.uid() && !!this.token());
  protected readonly submitting = signal(false);
  protected readonly errorMessage = signal<string | null>(null);

  protected readonly form = inject(NonNullableFormBuilder).group(
    {
      password: ['', [Validators.required, Validators.pattern(PASSWORD_PATTERN), Validators.maxLength(128)]],
      confirmation: ['', Validators.required],
    },
    { validators: passwordsMatch },
  );

  protected submit(): void {
    if (this.form.invalid || this.submitting() || !this.hasLink()) {
      this.form.markAllAsTouched();
      return;
    }
    this.submitting.set(true);
    this.errorMessage.set(null);
    this.service.resetPassword(this.uid()!, this.token()!, this.form.getRawValue().password).subscribe({
      next: () => void this.router.navigate(['/login'], { queryParams: { reset: '1' } }),
      error: (error: unknown) => {
        this.submitting.set(false);
        this.errorMessage.set(toApiError(error).userMessage);
      },
    });
  }
}
