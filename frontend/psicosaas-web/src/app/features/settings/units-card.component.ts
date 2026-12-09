import { ChangeDetectionStrategy, Component, OnInit, inject, signal } from '@angular/core';
import { NonNullableFormBuilder, ReactiveFormsModule, Validators } from '@angular/forms';
import { MatButtonModule } from '@angular/material/button';
import { MatCardModule } from '@angular/material/card';
import { MatFormFieldModule } from '@angular/material/form-field';
import { MatInputModule } from '@angular/material/input';
import { Observable } from 'rxjs';

import { toApiError } from '../../core/http/api-error';
import { OrganizationUnit, UnitsService } from './units.service';

/** Cadastro de unidades de atendimento. Unidades não são excluídas: são desativadas. */
@Component({
  selector: 'app-units-card',
  imports: [ReactiveFormsModule, MatCardModule, MatFormFieldModule, MatInputModule, MatButtonModule],
  template: `
    <mat-card appearance="outlined">
      <mat-card-header>
        <mat-card-title>Unidades de atendimento</mat-card-title>
        <mat-card-subtitle>Opcionais; podem ser escolhidas ao agendar consultas.</mat-card-subtitle>
      </mat-card-header>
      <mat-card-content>
        @if (errorMessage(); as message) {
          <p class="page-error" role="alert">{{ message }}</p>
        }

        @if (units().length === 0) {
          <p class="muted">Nenhuma unidade cadastrada.</p>
        } @else {
          <ul class="units" aria-label="Unidades cadastradas">
            @for (unit of units(); track unit.id) {
              <li class="units__item" [class.units__item--inactive]="!unit.isActive" data-testid="unit-item">
                <div>
                  <strong>{{ unit.name }}</strong>
                  @if (!unit.isActive) {
                    <span class="units__badge">Inativa</span>
                  }
                  @if (unit.address) {
                    <div class="muted">{{ unit.address }}</div>
                  }
                </div>
                <div class="units__actions">
                  <button mat-button type="button" (click)="edit(unit)" [attr.aria-label]="'Editar ' + unit.name">Editar</button>
                  <button
                    mat-button
                    type="button"
                    [disabled]="saving()"
                    (click)="toggle(unit)"
                    [attr.aria-label]="(unit.isActive ? 'Desativar ' : 'Reativar ') + unit.name"
                  >
                    {{ unit.isActive ? 'Desativar' : 'Reativar' }}
                  </button>
                </div>
              </li>
            }
          </ul>
        }

        <form [formGroup]="form" (ngSubmit)="save()" novalidate class="units__form" aria-labelledby="unit-form-title">
          <h3 class="units__form-title" id="unit-form-title">{{ editing() ? 'Editar unidade' : 'Nova unidade' }}</h3>
          <mat-form-field appearance="outline">
            <mat-label>Nome da unidade</mat-label>
            <input matInput formControlName="name" maxlength="150" required data-testid="unit-name" />
            @if (form.controls.name.invalid) {
              <mat-error>Informe um nome entre 2 e 150 caracteres.</mat-error>
            }
          </mat-form-field>
          <mat-form-field appearance="outline">
            <mat-label>Endereço (opcional)</mat-label>
            <input matInput formControlName="address" maxlength="300" data-testid="unit-address" />
          </mat-form-field>
          <div class="units__form-actions">
            @if (editing()) {
              <button mat-button type="button" (click)="resetForm()">Cancelar edição</button>
            }
            <button mat-flat-button type="submit" [disabled]="saving()">{{ editing() ? 'Salvar unidade' : 'Adicionar unidade' }}</button>
          </div>
        </form>
      </mat-card-content>
    </mat-card>
  `,
  styles: `
    .units {
      list-style: none;
      margin: 8px 0 16px;
      padding: 0;
    }
    .units__item {
      display: flex;
      justify-content: space-between;
      align-items: center;
      gap: 8px;
      padding: 8px 0;
      border-bottom: 1px solid var(--mat-sys-outline-variant);
    }
    .units__item--inactive strong {
      color: var(--mat-sys-on-surface-variant);
    }
    .units__badge {
      margin-left: 8px;
      padding: 2px 8px;
      border-radius: var(--app-radius-sm);
      font: var(--mat-sys-label-small);
      background: var(--mat-sys-surface-container-highest);
    }
    .units__actions {
      display: flex;
      flex-wrap: wrap;
    }
    .units__form {
      display: flex;
      flex-direction: column;
    }
    .units__form-title {
      margin: 8px 0 12px;
      font: var(--mat-sys-title-small);
    }
    .units__form-actions {
      display: flex;
      justify-content: flex-end;
      gap: 8px;
    }
    .muted {
      color: var(--mat-sys-on-surface-variant);
    }
  `,
  changeDetection: ChangeDetectionStrategy.OnPush,
})
export class UnitsCardComponent implements OnInit {
  private readonly service = inject(UnitsService);

  protected readonly units = signal<OrganizationUnit[]>([]);
  protected readonly editing = signal<OrganizationUnit | null>(null);
  protected readonly saving = signal(false);
  protected readonly errorMessage = signal<string | null>(null);

  protected readonly form = inject(NonNullableFormBuilder).group({
    name: ['', [Validators.required, Validators.minLength(2), Validators.maxLength(150)]],
    address: ['', Validators.maxLength(300)],
  });

  ngOnInit(): void {
    this.service.list(true).subscribe({
      next: (units) => this.units.set(units),
      error: (error: unknown) => this.errorMessage.set(toApiError(error).userMessage),
    });
  }

  protected edit(unit: OrganizationUnit): void {
    this.editing.set(unit);
    this.form.reset({ name: unit.name, address: unit.address ?? '' });
  }

  protected resetForm(): void {
    this.editing.set(null);
    this.form.reset({ name: '', address: '' });
  }

  protected save(): void {
    if (this.form.invalid || this.saving()) {
      this.form.markAllAsTouched();
      return;
    }
    const value = this.form.getRawValue();
    const current = this.editing();
    const request = {
      name: value.name.trim(),
      address: value.address.trim() || null,
      isActive: current?.isActive ?? true,
    };
    this.submit(current ? this.service.update(current.id, request) : this.service.create(request), () => this.resetForm());
  }

  protected toggle(unit: OrganizationUnit): void {
    this.submit(this.service.update(unit.id, { name: unit.name, address: unit.address, isActive: !unit.isActive }));
  }

  private submit(request: Observable<OrganizationUnit>, onSuccess?: () => void): void {
    this.saving.set(true);
    this.errorMessage.set(null);
    request.subscribe({
      next: (saved) => {
        this.saving.set(false);
        this.units.update((units) =>
          [...units.filter((u) => u.id !== saved.id), saved].sort((a, b) => a.name.localeCompare(b.name, 'pt-BR')),
        );
        onSuccess?.();
      },
      error: (error: unknown) => {
        this.saving.set(false);
        this.errorMessage.set(toApiError(error).userMessage);
      },
    });
  }
}
