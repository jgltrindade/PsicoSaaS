import { ChangeDetectionStrategy, Component, inject, signal } from '@angular/core';
import { toSignal } from '@angular/core/rxjs-interop';
import {
  AbstractControl,
  NonNullableFormBuilder,
  ReactiveFormsModule,
  ValidationErrors,
  ValidatorFn,
  Validators,
} from '@angular/forms';
import { MatButtonModule } from '@angular/material/button';
import { MatCardModule } from '@angular/material/card';
import { MatCheckboxModule } from '@angular/material/checkbox';
import { MatFormFieldModule } from '@angular/material/form-field';
import { MatInputModule } from '@angular/material/input';
import { MatProgressBarModule } from '@angular/material/progress-bar';
import { MatRadioModule } from '@angular/material/radio';
import { Router, RouterLink } from '@angular/router';

import { OrganizationType } from '../../../core/auth/auth.models';
import { AuthService } from '../../../core/auth/auth.service';
import { toApiError } from '../../../core/http/api-error';
import { ORGANIZATION_TYPE_LABELS } from '../../../shared/labels';

/** Mesma política de senha da API (ASP.NET Core Identity). */
export const PASSWORD_PATTERN = /^(?=.*[a-z])(?=.*[A-Z])(?=.*\d).{10,}$/;

const passwordsMatch: ValidatorFn = (group: AbstractControl): ValidationErrors | null => {
  const password = group.get('password')?.value as string | undefined;
  const confirmation = group.get('passwordConfirmation')?.value as string | undefined;
  return password && confirmation && password !== confirmation ? { passwordMismatch: true } : null;
};

@Component({
  selector: 'app-register-organization-page',
  imports: [
    ReactiveFormsModule,
    RouterLink,
    MatCardModule,
    MatFormFieldModule,
    MatInputModule,
    MatButtonModule,
    MatRadioModule,
    MatCheckboxModule,
    MatProgressBarModule,
  ],
  templateUrl: './register-organization.page.html',
  styleUrls: ['../auth-page.scss', './register-organization.page.scss'],
  changeDetection: ChangeDetectionStrategy.OnPush,
})
export class RegisterOrganizationPage {
  private readonly auth = inject(AuthService);
  private readonly router = inject(Router);

  protected readonly organizationTypes: readonly { value: OrganizationType; label: string }[] = [
    { value: 'Individual', label: ORGANIZATION_TYPE_LABELS.Individual },
    { value: 'Clinic', label: ORGANIZATION_TYPE_LABELS.Clinic },
  ];

  protected readonly form = inject(NonNullableFormBuilder).group(
    {
      organizationType: ['Individual' as OrganizationType, Validators.required],
      organizationName: ['', [Validators.required, Validators.minLength(2), Validators.maxLength(200)]],
      ownerIsPsychologist: [true],
      fullName: ['', [Validators.required, Validators.minLength(3), Validators.maxLength(200)]],
      email: ['', [Validators.required, Validators.email, Validators.maxLength(256)]],
      password: ['', [Validators.required, Validators.pattern(PASSWORD_PATTERN), Validators.maxLength(128)]],
      passwordConfirmation: ['', Validators.required],
    },
    { validators: passwordsMatch },
  );

  protected readonly organizationType = toSignal(this.form.controls.organizationType.valueChanges, {
    initialValue: this.form.controls.organizationType.value,
  });

  protected readonly submitting = signal(false);
  protected readonly errorMessage = signal<string | null>(null);

  protected submit(): void {
    if (this.form.invalid || this.submitting()) {
      this.form.markAllAsTouched();
      return;
    }

    const value = this.form.getRawValue();
    this.submitting.set(true);
    this.errorMessage.set(null);

    this.auth
      .registerOrganization({
        organizationName: value.organizationName.trim(),
        organizationType: value.organizationType,
        fullName: value.fullName.trim(),
        email: value.email.trim(),
        password: value.password,
        ownerIsPsychologist: value.organizationType === 'Individual' || value.ownerIsPsychologist,
      })
      .subscribe({
        next: () => void this.router.navigateByUrl('/'),
        error: (error: unknown) => {
          this.submitting.set(false);
          this.errorMessage.set(toApiError(error).userMessage);
        },
      });
  }
}
