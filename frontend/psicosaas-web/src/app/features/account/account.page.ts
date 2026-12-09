import { ChangeDetectionStrategy, Component, OnInit, inject, signal } from '@angular/core';
import { AbstractControl, NonNullableFormBuilder, ReactiveFormsModule, ValidationErrors, Validators } from '@angular/forms';
import { MatButtonModule } from '@angular/material/button';
import { MatCardModule } from '@angular/material/card';
import { MatFormFieldModule } from '@angular/material/form-field';
import { MatInputModule } from '@angular/material/input';
import { MatSnackBar } from '@angular/material/snack-bar';

import { AuthService } from '../../core/auth/auth.service';
import { toApiError } from '../../core/http/api-error';
import { formatDateTime } from '../../core/time/sao-paulo-time';
import { PASSWORD_PATTERN } from '../../shared/password';
import { SessionsService, UserSession } from './sessions.service';

function passwordsMatch(group: AbstractControl): ValidationErrors | null {
  const { newPassword, confirmation } = group.value as { newPassword: string; confirmation: string };
  return confirmation && newPassword !== confirmation ? { passwordMismatch: true } : null;
}

/** Minha conta: troca de senha e sessões ativas (encerrar uma ou todas as outras). */
@Component({
  selector: 'app-account-page',
  imports: [ReactiveFormsModule, MatCardModule, MatFormFieldModule, MatInputModule, MatButtonModule],
  template: `
    <header class="page-header">
      <div>
        <h1 class="page-header__title">Minha conta</h1>
        <p class="page-header__subtitle">{{ session()?.user?.fullName }} · {{ session()?.user?.email }}</p>
      </div>
    </header>

    <div class="account-grid">
      <mat-card appearance="outlined">
        <mat-card-header><mat-card-title>Alterar senha</mat-card-title></mat-card-header>
        <mat-card-content>
          @if (passwordError(); as message) {
            <p class="page-error" role="alert" data-testid="password-error">{{ message }}</p>
          }
          <form [formGroup]="form" (ngSubmit)="changePassword()" novalidate class="account-form">
            <mat-form-field appearance="outline">
              <mat-label>Senha atual</mat-label>
              <input matInput type="password" formControlName="currentPassword" autocomplete="current-password" required />
              @if (form.controls.currentPassword.invalid) {
                <mat-error>Informe a senha atual.</mat-error>
              }
            </mat-form-field>
            <mat-form-field appearance="outline">
              <mat-label>Nova senha</mat-label>
              <input matInput type="password" formControlName="newPassword" autocomplete="new-password" required />
              <mat-hint>Mínimo de 10 caracteres, com maiúscula, minúscula e número.</mat-hint>
              @if (form.controls.newPassword.invalid) {
                <mat-error>Use 10+ caracteres com maiúscula, minúscula e número.</mat-error>
              }
            </mat-form-field>
            <mat-form-field appearance="outline">
              <mat-label>Confirme a nova senha</mat-label>
              <input matInput type="password" formControlName="confirmation" autocomplete="new-password" required />
            </mat-form-field>
            @if (form.hasError('passwordMismatch') && form.controls.confirmation.touched) {
              <p class="page-error" role="alert">As senhas não conferem.</p>
            }
            <p class="muted">Ao trocar a senha, todas as sessões abertas são encerradas; este navegador continua conectado.</p>
            <div class="actions">
              <button mat-flat-button type="submit" [disabled]="changing()">Alterar senha</button>
            </div>
          </form>
        </mat-card-content>
      </mat-card>

      <mat-card appearance="outlined">
        <mat-card-header>
          <mat-card-title>Sessões ativas</mat-card-title>
          <mat-card-subtitle>Navegadores conectados à sua conta. Cada sessão expira após 7 dias sem uso ou 30 dias após o login.</mat-card-subtitle>
        </mat-card-header>
        <mat-card-content>
          @if (sessionsError(); as message) {
            <p class="page-error" role="alert">{{ message }}</p>
          }
          <ul class="sessions" aria-label="Sessões ativas">
            @for (item of sessions(); track item.id) {
              <li class="sessions__item" data-testid="session-item">
                <div>
                  <strong>{{ item.device }}</strong>
                  @if (item.isCurrent) {
                    <span class="sessions__badge">Esta sessão</span>
                  }
                  <div class="muted">
                    {{ item.organizationName }}@if (item.ipAddress) { · IP {{ item.ipAddress }} }
                  </div>
                  <div class="muted">
                    Entrou em {{ dateTime(item.startedAtUtc) }} · último uso {{ dateTime(item.lastActivityAtUtc) }} · expira até
                    {{ dateTime(item.absoluteExpiresAtUtc) }}
                  </div>
                </div>
                <button mat-button type="button" (click)="revoke(item)" [attr.aria-label]="'Encerrar sessão ' + item.device">
                  {{ item.isCurrent ? 'Sair' : 'Encerrar' }}
                </button>
              </li>
            }
          </ul>
          @if (otherSessions() > 0) {
            <div class="actions">
              <button mat-stroked-button type="button" (click)="revokeOthers()" data-testid="revoke-others">Encerrar todas as outras</button>
            </div>
          }
        </mat-card-content>
      </mat-card>
    </div>
  `,
  styles: `
    .account-grid {
      display: grid;
      grid-template-columns: repeat(auto-fill, minmax(360px, 1fr));
      gap: 16px;
    }
    .account-form {
      display: flex;
      flex-direction: column;
      margin-top: 8px;
    }
    .actions {
      display: flex;
      justify-content: flex-end;
    }
    .muted {
      color: var(--mat-sys-on-surface-variant);
      font: var(--mat-sys-body-small);
    }
    .sessions {
      list-style: none;
      margin: 8px 0;
      padding: 0;
    }
    .sessions__item {
      display: flex;
      justify-content: space-between;
      align-items: center;
      gap: 8px;
      padding: 8px 0;
      border-bottom: 1px solid var(--mat-sys-outline-variant);
    }
    .sessions__badge {
      margin-left: 8px;
      padding: 2px 8px;
      border-radius: var(--app-radius-sm);
      font: var(--mat-sys-label-small);
      background: var(--mat-sys-primary-container);
      color: var(--mat-sys-on-primary-container);
    }
  `,
  changeDetection: ChangeDetectionStrategy.OnPush,
})
export class AccountPage implements OnInit {
  private readonly auth = inject(AuthService);
  private readonly sessionsService = inject(SessionsService);
  private readonly snackBar = inject(MatSnackBar);

  protected readonly session = this.auth.session;
  protected readonly sessions = signal<UserSession[]>([]);
  protected readonly otherSessions = signal(0);
  protected readonly sessionsError = signal<string | null>(null);
  protected readonly passwordError = signal<string | null>(null);
  protected readonly changing = signal(false);

  protected readonly form = inject(NonNullableFormBuilder).group(
    {
      currentPassword: ['', Validators.required],
      newPassword: ['', [Validators.required, Validators.pattern(PASSWORD_PATTERN), Validators.maxLength(128)]],
      confirmation: ['', Validators.required],
    },
    { validators: passwordsMatch },
  );

  ngOnInit(): void {
    this.loadSessions();
  }

  protected dateTime(value: string): string {
    return formatDateTime(value);
  }

  protected changePassword(): void {
    if (this.form.invalid || this.changing()) {
      this.form.markAllAsTouched();
      return;
    }
    const { currentPassword, newPassword } = this.form.getRawValue();
    this.changing.set(true);
    this.passwordError.set(null);
    this.auth.changePassword(currentPassword, newPassword).subscribe({
      next: () => {
        this.changing.set(false);
        this.form.reset();
        this.snackBar.open('Senha alterada. As outras sessões foram encerradas.', 'Fechar', { duration: 5000 });
        this.loadSessions();
      },
      error: (error: unknown) => {
        this.changing.set(false);
        this.passwordError.set(toApiError(error).userMessage);
      },
    });
  }

  protected revoke(item: UserSession): void {
    if (item.isCurrent) {
      void this.auth.logout();
      return;
    }
    this.sessionsService.revoke(item.id).subscribe({
      next: () => {
        this.snackBar.open('Sessão encerrada.', 'Fechar', { duration: 4000 });
        this.loadSessions();
      },
      error: (error: unknown) => this.sessionsError.set(toApiError(error).userMessage),
    });
  }

  protected revokeOthers(): void {
    this.sessionsService.revokeOthers().subscribe({
      next: ({ revoked }) => {
        this.snackBar.open(`${revoked} sessão(ões) encerrada(s).`, 'Fechar', { duration: 4000 });
        this.loadSessions();
      },
      error: (error: unknown) => this.sessionsError.set(toApiError(error).userMessage),
    });
  }

  private loadSessions(): void {
    this.sessionsService.list().subscribe({
      next: (sessions) => {
        this.sessions.set(sessions);
        this.otherSessions.set(sessions.filter((s) => !s.isCurrent).length);
      },
      error: (error: unknown) => this.sessionsError.set(toApiError(error).userMessage),
    });
  }
}
