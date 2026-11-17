import { HttpClient, HttpContext } from '@angular/common/http';
import { ChangeDetectionStrategy, Component, OnInit, computed, inject, input, signal } from '@angular/core';
import { AbstractControl, NonNullableFormBuilder, ReactiveFormsModule, ValidationErrors, Validators } from '@angular/forms';
import { MatButtonModule } from '@angular/material/button';
import { MatCardModule } from '@angular/material/card';
import { MatFormFieldModule } from '@angular/material/form-field';
import { MatInputModule } from '@angular/material/input';
import { MatProgressBarModule } from '@angular/material/progress-bar';
import { Router, RouterLink } from '@angular/router';

import { OrganizationRole, OrganizationType } from '../../../core/auth/auth.models';
import { AuthService, SKIP_AUTH_REFRESH } from '../../../core/auth/auth.service';
import { toApiError } from '../../../core/http/api-error';
import { ORGANIZATION_TYPE_LABELS, formatRoles } from '../../../shared/labels';
import { PASSWORD_PATTERN } from '../../../shared/password';

export interface InvitationPreview {
  organizationName: string;
  organizationType: OrganizationType;
  email: string;
  fullName: string;
  roles: OrganizationRole[];
  expiresAtUtc: string;
  accountExists: boolean;
}

function passwordsMatch(group: AbstractControl): ValidationErrors | null {
  const { password, confirmation } = group.value as { password: string; confirmation: string };
  return confirmation && password !== confirmation ? { passwordMismatch: true } : null;
}

/**
 * Aceite de convite (link recebido por e-mail). Conta existente: confirma a própria senha.
 * Conta nova: escolhe nome e senha. Em ambos os casos a sessão começa na organização convidante.
 */
@Component({
  selector: 'app-accept-invitation-page',
  imports: [ReactiveFormsModule, RouterLink, MatCardModule, MatFormFieldModule, MatInputModule, MatButtonModule, MatProgressBarModule],
  template: `
    <div class="auth-page">
      <mat-card class="auth-card" appearance="outlined">
        @if (loading() || submitting()) {
          <mat-progress-bar mode="indeterminate" [attr.aria-label]="loading() ? 'Carregando convite' : 'Aceitando convite'" />
        }
        <mat-card-header>
          <mat-card-title><h1 class="auth-card__title">Convite para o PsicoSaaS</h1></mat-card-title>
        </mat-card-header>

        <mat-card-content>
          @if (invalidMessage(); as message) {
            <p class="auth-card__error" role="alert" data-testid="invitation-invalid">{{ message }}</p>
          }

          @if (preview(); as p) {
            <div class="invitation-summary" data-testid="invitation-summary">
              <p>
                Você foi convidado(a) para <strong>{{ p.organizationName }}</strong>
                ({{ organizationTypeLabels[p.organizationType] }}) como <strong>{{ roles() }}</strong>.
              </p>
              <p class="muted">E-mail do convite: {{ p.email }}</p>
            </div>

            @if (otherSessionEmail(); as current) {
              <p class="auth-card__notice" role="status">
                Você está conectado(a) como {{ current }}. Ao aceitar, a sessão passa para {{ p.email }}.
              </p>
            }

            @if (errorMessage(); as message) {
              <p class="auth-card__error" role="alert" data-testid="invitation-error">{{ message }}</p>
            }

            <form [formGroup]="form" (ngSubmit)="submit()" novalidate class="auth-form">
              @if (p.accountExists) {
                <p class="muted">Você já tem conta no PsicoSaaS. Confirme sua senha para entrar na organização.</p>
              } @else {
                <mat-form-field appearance="outline">
                  <mat-label>Seu nome completo</mat-label>
                  <input matInput formControlName="fullName" autocomplete="name" required />
                  @if (form.controls.fullName.invalid) {
                    <mat-error>Informe um nome entre 3 e 200 caracteres.</mat-error>
                  }
                </mat-form-field>
              }

              <mat-form-field appearance="outline">
                <mat-label>{{ p.accountExists ? 'Sua senha' : 'Crie uma senha' }}</mat-label>
                <input
                  matInput
                  type="password"
                  formControlName="password"
                  [attr.autocomplete]="p.accountExists ? 'current-password' : 'new-password'"
                  required
                />
                @if (!p.accountExists) {
                  <mat-hint>Mínimo de 10 caracteres, com maiúscula, minúscula e número.</mat-hint>
                }
                @if (form.controls.password.hasError('required')) {
                  <mat-error>Informe a senha.</mat-error>
                } @else if (form.controls.password.invalid) {
                  <mat-error>Use 10+ caracteres com maiúscula, minúscula e número.</mat-error>
                }
              </mat-form-field>

              @if (!p.accountExists) {
                <mat-form-field appearance="outline">
                  <mat-label>Confirme a senha</mat-label>
                  <input matInput type="password" formControlName="confirmation" autocomplete="new-password" required />
                </mat-form-field>
                @if (form.hasError('passwordMismatch') && form.controls.confirmation.touched) {
                  <p class="auth-card__error" role="alert">As senhas não conferem.</p>
                }
              }

              <button mat-flat-button type="submit" [disabled]="submitting()">Aceitar convite</button>
            </form>
          }
        </mat-card-content>

        <mat-card-actions class="auth-card__footer">
          <a mat-button routerLink="/login">Ir para o login</a>
        </mat-card-actions>
      </mat-card>
    </div>
  `,
  styleUrl: '../auth-page.scss',
  styles: `
    .invitation-summary p {
      margin: 8px 0;
    }
    .muted {
      color: var(--mat-sys-on-surface-variant);
    }
  `,
  changeDetection: ChangeDetectionStrategy.OnPush,
})
export class AcceptInvitationPage implements OnInit {
  private readonly http = inject(HttpClient);
  private readonly auth = inject(AuthService);
  private readonly router = inject(Router);

  /** Parâmetro do link (?token=...), via withComponentInputBinding. */
  readonly token = input<string>();

  protected readonly organizationTypeLabels = ORGANIZATION_TYPE_LABELS;
  protected readonly preview = signal<InvitationPreview | null>(null);
  protected readonly loading = signal(true);
  protected readonly submitting = signal(false);
  protected readonly invalidMessage = signal<string | null>(null);
  protected readonly errorMessage = signal<string | null>(null);
  protected readonly roles = computed(() => formatRoles(this.preview()?.roles ?? []));
  protected readonly otherSessionEmail = computed(() => {
    const current = this.auth.session()?.user.email;
    const invited = this.preview()?.email;
    return current && invited && current.toLowerCase() !== invited.toLowerCase() ? current : null;
  });

  protected readonly form = inject(NonNullableFormBuilder).group(
    {
      fullName: [''],
      password: ['', Validators.required],
      confirmation: [''],
    },
    { validators: passwordsMatch },
  );

  ngOnInit(): void {
    const token = this.token();
    if (!token) {
      this.loading.set(false);
      this.invalidMessage.set('Link de convite incompleto. Abra o link recebido por e-mail.');
      return;
    }

    this.http
      .post<InvitationPreview>('/api/invitations/preview', { token }, { context: new HttpContext().set(SKIP_AUTH_REFRESH, true) })
      .subscribe({
        next: (preview) => {
          this.preview.set(preview);
          this.loading.set(false);
          this.configureForm(preview);
        },
        error: (error: unknown) => {
          this.loading.set(false);
          this.invalidMessage.set(toApiError(error).userMessage);
        },
      });
  }

  protected submit(): void {
    const preview = this.preview();
    if (!preview || this.form.invalid || this.submitting()) {
      this.form.markAllAsTouched();
      return;
    }

    const value = this.form.getRawValue();
    this.submitting.set(true);
    this.errorMessage.set(null);
    this.auth
      .acceptInvitation({
        token: this.token()!,
        password: value.password,
        fullName: preview.accountExists ? null : value.fullName.trim(),
      })
      .subscribe({
        next: () => void this.router.navigateByUrl('/'),
        error: (error: unknown) => {
          this.submitting.set(false);
          this.errorMessage.set(toApiError(error).userMessage);
        },
      });
  }

  /** Conta nova: nome e política de senha; conta existente: apenas a senha atual. */
  private configureForm(preview: InvitationPreview): void {
    const { fullName, password, confirmation } = this.form.controls;
    if (preview.accountExists) {
      fullName.disable();
      confirmation.disable();
      return;
    }

    fullName.setValue(preview.fullName);
    fullName.setValidators([Validators.required, Validators.minLength(3), Validators.maxLength(200)]);
    password.setValidators([Validators.required, Validators.pattern(PASSWORD_PATTERN), Validators.maxLength(128)]);
    confirmation.setValidators(Validators.required);
    for (const control of [fullName, password, confirmation]) {
      control.updateValueAndValidity();
    }
  }
}
