import { ChangeDetectionStrategy, Component, OnInit, inject, signal } from '@angular/core';
import { NonNullableFormBuilder, ReactiveFormsModule, Validators } from '@angular/forms';
import { MatButtonModule } from '@angular/material/button';
import { MatDialogModule, MatDialogRef } from '@angular/material/dialog';
import { MatFormFieldModule } from '@angular/material/form-field';
import { MatInputModule } from '@angular/material/input';
import { MatProgressBarModule } from '@angular/material/progress-bar';
import { MatSelectModule } from '@angular/material/select';

import { toApiError } from '../../core/http/api-error';
import { addDays, dateKeyOf, formatDateKey, timeOf, todayKey } from '../../core/time/sao-paulo-time';
import { Appointment } from '../agenda/agenda.models';
import { Charge } from './finance.models';
import { FinanceService } from './finance.service';

/** Gera cobrança para uma consulta (dos últimos 60 dias ou próximos 30) ainda sem cobrança ativa. */
@Component({
  selector: 'app-new-charge-dialog',
  imports: [ReactiveFormsModule, MatDialogModule, MatFormFieldModule, MatInputModule, MatSelectModule, MatButtonModule, MatProgressBarModule],
  template: `
    <h2 mat-dialog-title>Nova cobrança</h2>
    <form [formGroup]="form" (ngSubmit)="save()" novalidate>
      <mat-dialog-content class="charge-form">
        @if (loading()) {
          <mat-progress-bar mode="indeterminate" aria-label="Carregando consultas" />
        }
        @if (errorMessage(); as message) {
          <p class="page-error" role="alert" data-testid="charge-error">{{ message }}</p>
        }

        <mat-form-field appearance="outline" class="charge-form__wide">
          <mat-label>Consulta</mat-label>
          <mat-select formControlName="appointmentId" (selectionChange)="onAppointmentSelected($event.value)">
            @for (appointment of appointments(); track appointment.id) {
              <mat-option [value]="appointment.id">{{ describe(appointment) }}</mat-option>
            }
          </mat-select>
          <mat-hint>Consultas sem cobrança dos últimos 60 dias e próximos 30 (canceladas não geram cobrança).</mat-hint>
          @if (form.controls.appointmentId.invalid && form.controls.appointmentId.touched) {
            <mat-error>Selecione a consulta.</mat-error>
          }
        </mat-form-field>

        <mat-form-field appearance="outline">
          <mat-label>Valor (R$)</mat-label>
          <input matInput type="number" formControlName="amount" min="0.01" max="100000" step="0.01" inputmode="decimal" />
          @if (form.controls.amount.invalid) {
            <mat-error>Informe um valor entre R$ 0,01 e R$ 100.000,00.</mat-error>
          }
        </mat-form-field>

        <mat-form-field appearance="outline">
          <mat-label>Vencimento</mat-label>
          <input matInput type="date" formControlName="dueDate" required />
          @if (form.controls.dueDate.invalid) {
            <mat-error>Informe o vencimento.</mat-error>
          }
        </mat-form-field>

        <mat-form-field appearance="outline" class="charge-form__wide">
          <mat-label>Descrição (opcional)</mat-label>
          <input matInput formControlName="description" maxlength="300" />
          <mat-hint>Somente informação administrativa. Aparece na mensagem de cobrança.</mat-hint>
        </mat-form-field>
      </mat-dialog-content>
      <mat-dialog-actions align="end">
        <button mat-button type="button" mat-dialog-close>Cancelar</button>
        <button mat-flat-button type="submit" [disabled]="saving()">Gerar cobrança</button>
      </mat-dialog-actions>
    </form>
  `,
  styles: `
    .charge-form {
      display: grid;
      grid-template-columns: repeat(2, minmax(0, 1fr));
      column-gap: 12px;
      width: min(560px, 80vw);
    }
    .charge-form__wide,
    .charge-form .page-error,
    .charge-form mat-progress-bar {
      grid-column: 1 / -1;
    }
  `,
  changeDetection: ChangeDetectionStrategy.OnPush,
})
export class NewChargeDialogComponent implements OnInit {
  private readonly finance = inject(FinanceService);
  private readonly dialogRef = inject(MatDialogRef<NewChargeDialogComponent, Charge>);
  private readonly currency = new Intl.NumberFormat('pt-BR', { style: 'currency', currency: 'BRL' });

  protected readonly appointments = signal<Appointment[]>([]);
  protected readonly loading = signal(true);
  protected readonly saving = signal(false);
  protected readonly errorMessage = signal<string | null>(null);

  protected readonly form = inject(NonNullableFormBuilder).group({
    appointmentId: ['', Validators.required],
    amount: [0, [Validators.required, Validators.min(0.01), Validators.max(100000)]],
    dueDate: ['', Validators.required],
    description: ['', Validators.maxLength(300)],
  });

  ngOnInit(): void {
    const today = todayKey();
    this.finance.billableAppointments(addDays(today, -60), addDays(today, 30)).subscribe({
      next: (list) => {
        this.appointments.set(list);
        this.loading.set(false);
      },
      error: (error: unknown) => {
        this.loading.set(false);
        this.errorMessage.set(toApiError(error).userMessage);
      },
    });
  }

  protected describe(appointment: Appointment): string {
    const date = formatDateKey(dateKeyOf(appointment.startsAtUtc), { day: '2-digit', month: '2-digit', year: 'numeric' });
    return `${date} ${timeOf(appointment.startsAtUtc)} · ${appointment.patientName} · ${this.currency.format(appointment.price)}`;
  }

  /** Valor e vencimento padrão: os da consulta. */
  protected onAppointmentSelected(appointmentId: string): void {
    const appointment = this.appointments().find((a) => a.id === appointmentId);
    if (appointment) {
      this.form.patchValue({ amount: appointment.price, dueDate: dateKeyOf(appointment.startsAtUtc) });
    }
  }

  protected save(): void {
    if (this.form.invalid || this.saving()) {
      this.form.markAllAsTouched();
      return;
    }
    const value = this.form.getRawValue();
    this.saving.set(true);
    this.errorMessage.set(null);
    this.finance
      .createCharge({
        appointmentId: value.appointmentId,
        amount: Number(value.amount),
        dueDate: value.dueDate,
        description: value.description.trim() || null,
      })
      .subscribe({
        next: (charge) => this.dialogRef.close(charge),
        error: (error: unknown) => {
          this.saving.set(false);
          this.errorMessage.set(toApiError(error).userMessage);
        },
      });
  }
}
