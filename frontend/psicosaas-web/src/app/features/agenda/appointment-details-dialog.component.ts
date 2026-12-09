import { CurrencyPipe } from '@angular/common';
import { ChangeDetectionStrategy, Component, computed, inject, signal } from '@angular/core';
import { FormControl, ReactiveFormsModule, Validators } from '@angular/forms';
import { MatButtonModule } from '@angular/material/button';
import { MAT_DIALOG_DATA, MatDialogModule, MatDialogRef } from '@angular/material/dialog';
import { MatFormFieldModule } from '@angular/material/form-field';
import { MatInputModule } from '@angular/material/input';
import { RouterLink } from '@angular/router';
import { Observable } from 'rxjs';

import { toApiError } from '../../core/http/api-error';
import { formatDateKey, dateKeyOf, timeOf } from '../../core/time/sao-paulo-time';
import { APPOINTMENT_STATUS_LABELS, Appointment, MODALITY_LABELS } from './agenda.models';
import { AppointmentsService } from './appointments.service';

export type AppointmentDetailsResult = { action: 'changed'; appointment: Appointment } | { action: 'edit'; appointment: Appointment };

@Component({
  selector: 'app-appointment-details-dialog',
  imports: [ReactiveFormsModule, RouterLink, MatDialogModule, MatButtonModule, MatFormFieldModule, MatInputModule, CurrencyPipe],
  template: `
    <h2 mat-dialog-title>Consulta de {{ appointment().patientName }}</h2>
    <mat-dialog-content class="details">
      @if (errorMessage(); as message) {
        <p class="page-error" role="alert">{{ message }}</p>
      }

      <dl class="details__list">
        <dt>Quando</dt>
        <dd>{{ when() }}</dd>
        <dt>Situação</dt>
        <dd><span [class]="'status status--' + appointment().status.toLowerCase()">{{ statusLabels[appointment().status] }}</span></dd>
        <dt>Paciente</dt>
        <dd><a [routerLink]="['/pacientes', appointment().patientId]" mat-dialog-close>{{ appointment().patientName }}</a></dd>
        <dt>Psicólogo(a)</dt>
        <dd>{{ appointment().professionalName }}</dd>
        <dt>Modalidade</dt>
        <dd>{{ modalityLabels[appointment().modality] }}</dd>
        @if (appointment().unitName) {
          <dt>Unidade</dt>
          <dd>{{ appointment().unitName }}</dd>
        }
        <dt>Valor</dt>
        <dd>{{ appointment().price | currency }}</dd>
        @if (appointment().administrativeNotes) {
          <dt>Observações</dt>
          <dd>{{ appointment().administrativeNotes }}</dd>
        }
        @if (appointment().cancellationReason) {
          <dt>Motivo do cancelamento</dt>
          <dd>{{ appointment().cancellationReason }}</dd>
        }
      </dl>

      @if (cancelling()) {
        <mat-form-field appearance="outline" class="details__reason">
          <mat-label>Motivo do cancelamento</mat-label>
          <textarea matInput [formControl]="reason" rows="2" maxlength="500" required></textarea>
          <mat-hint>Informação administrativa (ex.: "paciente solicitou remarcação").</mat-hint>
          @if (reason.invalid && reason.touched) {
            <mat-error>Informe o motivo (mínimo de 3 caracteres).</mat-error>
          }
        </mat-form-field>
        <p class="details__note">
          Uma cobrança pendente desta consulta será cancelada junto (fica no histórico). Se já houver pagamento,
          o financeiro precisa estornar antes.
        </p>
      }
    </mat-dialog-content>

    <mat-dialog-actions align="end" class="details__actions">
      @if (cancelling()) {
        <button mat-button type="button" (click)="cancelling.set(false)">Voltar</button>
        <button mat-flat-button type="button" class="danger" [disabled]="busy()" (click)="confirmCancel()">Confirmar cancelamento</button>
      } @else {
        @if (appointment().permissions.canChangeStatus) {
          <button mat-button type="button" class="danger" [disabled]="busy()" (click)="cancelling.set(true)">Cancelar consulta</button>
          @if (hasStarted()) {
            <button mat-button type="button" [disabled]="busy()" (click)="run(service.markNoShow(appointment().id))">Registrar falta</button>
            <button mat-stroked-button type="button" [disabled]="busy()" (click)="run(service.complete(appointment().id))">Concluir</button>
          }
          @if (appointment().status === 'Scheduled') {
            <button mat-stroked-button type="button" [disabled]="busy()" (click)="run(service.confirm(appointment().id))">Confirmar</button>
          }
        }
        @if (appointment().permissions.canEdit) {
          <button mat-flat-button type="button" [disabled]="busy()" (click)="edit()">Editar</button>
        }
        @if (appointment().permissions.canAccessClinical) {
          <a mat-flat-button [routerLink]="['/atendimentos', appointment().id]" mat-dialog-close data-testid="open-encounter">Abrir atendimento</a>
        }
        <button mat-button type="button" mat-dialog-close>Fechar</button>
      }
    </mat-dialog-actions>
  `,
  styles: `
    .details {
      min-width: min(440px, 80vw);
    }
    .details__list {
      display: grid;
      grid-template-columns: max-content 1fr;
      gap: 8px 16px;
      margin: 0 0 8px;
    }
    .details__list dt {
      color: var(--mat-sys-on-surface-variant);
    }
    .details__list dd {
      margin: 0;
      overflow-wrap: anywhere;
    }
    .details__reason {
      width: 100%;
    }
    .details__note {
      margin: 0;
      font: var(--mat-sys-body-small);
      color: var(--mat-sys-on-surface-variant);
    }
    .details__actions {
      flex-wrap: wrap;
      gap: 4px;
    }
    .danger {
      --mat-button-text-label-text-color: var(--mat-sys-error);
      --mat-button-filled-container-color: var(--mat-sys-error);
      --mat-button-filled-label-text-color: var(--mat-sys-on-error);
    }
    .status {
      padding: 2px 10px;
      border-radius: var(--app-radius-sm);
      font: var(--mat-sys-label-medium);
      background: var(--mat-sys-primary-container);
      color: var(--mat-sys-on-primary-container);
    }
    .status--confirmed {
      background: var(--mat-sys-tertiary-container);
      color: var(--mat-sys-on-tertiary-container);
    }
    .status--completed {
      background: var(--mat-sys-surface-container-highest);
      color: var(--mat-sys-on-surface);
    }
    .status--cancelled,
    .status--noshow {
      background: var(--mat-sys-error-container);
      color: var(--mat-sys-on-error-container);
    }
  `,
  changeDetection: ChangeDetectionStrategy.OnPush,
})
export class AppointmentDetailsDialogComponent {
  private readonly dialogRef = inject(MatDialogRef<AppointmentDetailsDialogComponent, AppointmentDetailsResult>);
  protected readonly service = inject(AppointmentsService);

  protected readonly appointment = signal(inject<Appointment>(MAT_DIALOG_DATA));
  protected readonly statusLabels = APPOINTMENT_STATUS_LABELS;
  protected readonly modalityLabels = MODALITY_LABELS;
  protected readonly cancelling = signal(false);
  protected readonly busy = signal(false);
  protected readonly errorMessage = signal<string | null>(null);
  protected readonly reason = new FormControl('', { nonNullable: true, validators: [Validators.required, Validators.minLength(3)] });

  protected readonly hasStarted = computed(() => new Date(this.appointment().startsAtUtc).getTime() <= Date.now());
  protected readonly when = computed(() => {
    const a = this.appointment();
    const date = formatDateKey(dateKeyOf(a.startsAtUtc), { weekday: 'long', day: '2-digit', month: 'long', year: 'numeric' });
    return `${date}, ${timeOf(a.startsAtUtc)}–${timeOf(a.endsAtUtc)} (${a.durationMinutes} min)`;
  });

  protected confirmCancel(): void {
    if (this.reason.invalid) {
      this.reason.markAsTouched();
      return;
    }
    this.run(this.service.cancel(this.appointment().id, this.reason.value.trim()));
  }

  protected edit(): void {
    this.dialogRef.close({ action: 'edit', appointment: this.appointment() });
  }

  protected run(request: Observable<Appointment>): void {
    this.busy.set(true);
    this.errorMessage.set(null);
    request.subscribe({
      next: (appointment) => this.dialogRef.close({ action: 'changed', appointment }),
      error: (error: unknown) => {
        this.busy.set(false);
        this.errorMessage.set(toApiError(error).userMessage);
      },
    });
  }
}
