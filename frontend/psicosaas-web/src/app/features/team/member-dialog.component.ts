import { ChangeDetectionStrategy, Component, inject, signal } from '@angular/core';
import { AbstractControl, NonNullableFormBuilder, ReactiveFormsModule, ValidationErrors, Validators } from '@angular/forms';
import { MatButtonModule } from '@angular/material/button';
import { MatCheckboxModule } from '@angular/material/checkbox';
import { MAT_DIALOG_DATA, MatDialogModule, MatDialogRef } from '@angular/material/dialog';
import { MatFormFieldModule } from '@angular/material/form-field';
import { MatInputModule } from '@angular/material/input';

import { OrganizationRole } from '../../core/auth/auth.models';
import { toApiError } from '../../core/http/api-error';
import { PASSWORD_PATTERN } from '../../shared/password';
import { ALL_ROLES, ROLE_LABELS } from '../../shared/labels';
import { TeamMember, TeamService } from './team.service';

export interface MemberDialogData {
  /** Ausente: adicionar membro. Presente: editar papéis. */
  member?: TeamMember;
  /** Somente proprietários concedem/retiram o papel de proprietário. */
  canGrantOwner: boolean;
}

const atLeastOneRole = (control: AbstractControl): ValidationErrors | null =>
  (control.value as OrganizationRole[]).length > 0 ? null : { roles: true };

@Component({
  selector: 'app-member-dialog',
  imports: [ReactiveFormsModule, MatDialogModule, MatFormFieldModule, MatInputModule, MatCheckboxModule, MatButtonModule],
  template: `
    <h2 mat-dialog-title>{{ data.member ? 'Papéis de ' + data.member.fullName : 'Adicionar membro' }}</h2>
    <form [formGroup]="form" (ngSubmit)="save()" novalidate>
      <mat-dialog-content class="member-dialog">
        @if (errorMessage(); as message) {
          <p class="page-error" role="alert">{{ message }}</p>
        }

        @if (!data.member) {
          <p class="member-dialog__notice">
            Convite simulado: não há envio de e-mail no protótipo. Se o e-mail ainda não tiver conta, ela será
            criada com a senha inicial abaixo — compartilhe-a com a pessoa por um canal seguro.
          </p>

          <mat-form-field appearance="outline">
            <mat-label>Nome completo</mat-label>
            <input matInput formControlName="fullName" required />
            @if (form.controls.fullName.invalid) {
              <mat-error>Informe o nome completo.</mat-error>
            }
          </mat-form-field>

          <mat-form-field appearance="outline">
            <mat-label>E-mail</mat-label>
            <input matInput type="email" formControlName="email" required />
            @if (form.controls.email.invalid) {
              <mat-error>Informe um e-mail válido.</mat-error>
            }
          </mat-form-field>

          <mat-form-field appearance="outline">
            <mat-label>Senha inicial</mat-label>
            <input matInput type="password" formControlName="initialPassword" autocomplete="new-password" />
            <mat-hint>Usada apenas se o e-mail ainda não tiver conta.</mat-hint>
            @if (form.controls.initialPassword.invalid) {
              <mat-error>Mínimo de 10 caracteres, com maiúscula, minúscula e número.</mat-error>
            }
          </mat-form-field>
        }

        <fieldset class="member-dialog__roles">
          <legend>Papéis na organização</legend>
          @for (role of roles; track role) {
            <mat-checkbox
              [checked]="selectedRoles().includes(role)"
              [disabled]="role === 'Owner' && !data.canGrantOwner"
              (change)="toggleRole(role, $event.checked)"
            >
              {{ roleLabels[role] }}
            </mat-checkbox>
          }
          @if (form.controls.roles.invalid && form.controls.roles.touched) {
            <p class="member-dialog__error" role="alert">Selecione ao menos um papel.</p>
          }
          <p class="member-dialog__hint">
            Papéis administrativos não dão acesso a prontuários. O acesso clínico exige o papel de psicólogo(a) e vínculo
            com o paciente.
          </p>
        </fieldset>
      </mat-dialog-content>

      <mat-dialog-actions align="end">
        <button mat-button type="button" mat-dialog-close>Cancelar</button>
        <button mat-flat-button type="submit" [disabled]="saving()">Salvar</button>
      </mat-dialog-actions>
    </form>
  `,
  styles: `
    .member-dialog {
      display: flex;
      flex-direction: column;
      gap: 4px;
      min-width: min(480px, 80vw);
    }
    .member-dialog__notice,
    .member-dialog__hint {
      margin: 0 0 12px;
      font: var(--mat-sys-body-small);
      color: var(--mat-sys-on-surface-variant);
    }
    .member-dialog__roles {
      display: flex;
      flex-direction: column;
      border: 0;
      padding: 0;
      margin: 0;
    }
    .member-dialog__roles legend {
      font: var(--mat-sys-label-large);
      margin-bottom: 4px;
    }
    .member-dialog__error {
      color: var(--mat-sys-error);
      font: var(--mat-sys-body-small);
    }
  `,
  changeDetection: ChangeDetectionStrategy.OnPush,
})
export class MemberDialogComponent {
  protected readonly data = inject<MemberDialogData>(MAT_DIALOG_DATA);
  private readonly dialogRef = inject(MatDialogRef<MemberDialogComponent, TeamMember>);
  private readonly team = inject(TeamService);

  protected readonly roles = ALL_ROLES;
  protected readonly roleLabels = ROLE_LABELS;
  protected readonly saving = signal(false);
  protected readonly errorMessage = signal<string | null>(null);

  protected readonly form = inject(NonNullableFormBuilder).group({
    fullName: ['', this.data.member ? [] : [Validators.required, Validators.minLength(3)]],
    email: ['', this.data.member ? [] : [Validators.required, Validators.email]],
    initialPassword: ['', Validators.pattern(PASSWORD_PATTERN)],
    roles: [[...(this.data.member?.roles ?? [])] as OrganizationRole[], atLeastOneRole],
  });

  protected readonly selectedRoles = signal<OrganizationRole[]>(this.form.controls.roles.value);

  protected toggleRole(role: OrganizationRole, checked: boolean): void {
    const next = checked ? [...this.selectedRoles(), role] : this.selectedRoles().filter((r) => r !== role);
    this.selectedRoles.set(next);
    this.form.controls.roles.setValue(next);
    this.form.controls.roles.markAsTouched();
  }

  protected save(): void {
    if (this.form.invalid || this.saving()) {
      this.form.markAllAsTouched();
      return;
    }

    const value = this.form.getRawValue();
    const request = this.data.member
      ? this.team.updateRoles(this.data.member.membershipId, value.roles)
      : this.team.add({
          fullName: value.fullName.trim(),
          email: value.email.trim(),
          roles: value.roles,
          initialPassword: value.initialPassword || null,
        });

    this.saving.set(true);
    this.errorMessage.set(null);
    request.subscribe({
      next: (member) => this.dialogRef.close(member),
      error: (error: unknown) => {
        this.saving.set(false);
        this.errorMessage.set(toApiError(error).userMessage);
      },
    });
  }
}
