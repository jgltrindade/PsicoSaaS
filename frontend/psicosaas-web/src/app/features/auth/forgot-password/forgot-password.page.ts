import { ChangeDetectionStrategy, Component, inject, signal } from '@angular/core';
import { NonNullableFormBuilder, ReactiveFormsModule, Validators } from '@angular/forms';
import { MatButtonModule } from '@angular/material/button';
import { MatCardModule } from '@angular/material/card';
import { MatFormFieldModule } from '@angular/material/form-field';
import { MatInputModule } from '@angular/material/input';
import { MatProgressBarModule } from '@angular/material/progress-bar';
import { RouterLink } from '@angular/router';

import { toApiError } from '../../../core/http/api-error';
import { PasswordResetService } from '../password-reset.service';

@Component({
  selector: 'app-forgot-password-page',
  imports: [ReactiveFormsModule, RouterLink, MatCardModule, MatFormFieldModule, MatInputModule, MatButtonModule, MatProgressBarModule],
  template: `
    <div class="auth-page">
      <mat-card class="auth-card" appearance="outlined">
        @if (submitting()) {
          <mat-progress-bar mode="indeterminate" aria-label="Enviando" />
        }
        <mat-card-header>
          <mat-card-title><h1 class="auth-card__title">Recuperar senha</h1></mat-card-title>
          <mat-card-subtitle>Enviaremos um link para definir uma nova senha.</mat-card-subtitle>
        </mat-card-header>

        <mat-card-content>
          @if (sent()) {
            <div class="auth-card__notice" role="status" data-testid="forgot-sent">
              <p>Se houver uma conta com este e-mail, você receberá um link válido por 1 hora.</p>
              <p>
                Ambiente local: nenhum e-mail é enviado. A mensagem simulada fica na caixa de saída de
                desenvolvimento da API (veja o README).
              </p>
            </div>
          } @else {
            @if (errorMessage(); as message) {
              <p class="auth-card__error" role="alert">{{ message }}</p>
            }
            <form [formGroup]="form" (ngSubmit)="submit()" novalidate class="auth-form">
              <mat-form-field appearance="outline">
                <mat-label>E-mail</mat-label>
                <input matInput type="email" formControlName="email" autocomplete="username" required />
                @if (form.controls.email.hasError('required')) {
                  <mat-error>Informe o e-mail.</mat-error>
                } @else if (form.controls.email.hasError('email')) {
                  <mat-error>Informe um e-mail válido.</mat-error>
                }
              </mat-form-field>
              <button mat-flat-button type="submit" [disabled]="submitting()">Enviar link</button>
            </form>
          }
        </mat-card-content>

        <mat-card-actions class="auth-card__footer">
          <a mat-button routerLink="/login">Voltar para o login</a>
        </mat-card-actions>
      </mat-card>
    </div>
  `,
  styleUrl: '../auth-page.scss',
  changeDetection: ChangeDetectionStrategy.OnPush,
})
export class ForgotPasswordPage {
  private readonly service = inject(PasswordResetService);

  protected readonly form = inject(NonNullableFormBuilder).group({
    email: ['', [Validators.required, Validators.email]],
  });
  protected readonly submitting = signal(false);
  protected readonly sent = signal(false);
  protected readonly errorMessage = signal<string | null>(null);

  protected submit(): void {
    if (this.form.invalid || this.submitting()) {
      this.form.markAllAsTouched();
      return;
    }
    this.submitting.set(true);
    this.errorMessage.set(null);
    this.service.requestReset(this.form.getRawValue().email.trim()).subscribe({
      next: () => {
        this.submitting.set(false);
        this.sent.set(true);
      },
      error: (error: unknown) => {
        this.submitting.set(false);
        this.errorMessage.set(toApiError(error).userMessage);
      },
    });
  }
}
