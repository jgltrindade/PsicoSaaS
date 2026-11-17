import { CurrencyPipe } from '@angular/common';
import { ChangeDetectionStrategy, Component, OnInit, computed, inject, input, signal } from '@angular/core';
import { MatButtonModule } from '@angular/material/button';
import { MatCardModule } from '@angular/material/card';
import { MatIconModule } from '@angular/material/icon';
import { MatProgressBarModule } from '@angular/material/progress-bar';
import { RouterLink } from '@angular/router';

import { toApiError } from '../../core/http/api-error';
import { dateKeyOf, formatDateKey, timeOf } from '../../core/time/sao-paulo-time';
import { APPOINTMENT_STATUS_LABELS, Appointment, MODALITY_LABELS } from '../agenda/agenda.models';
import { AppointmentsService } from '../agenda/appointments.service';
import { AudioPanelComponent } from './audio-panel.component';
import { ClinicalRecordEditorComponent } from './clinical-record-editor.component';
import { ClinicalRecord } from './clinical.models';
import { ClinicalService } from './clinical.service';

/** Tela de atendimento: dados da consulta, registro clínico e área de áudio. */
@Component({
  selector: 'app-encounter-page',
  imports: [
    RouterLink,
    CurrencyPipe,
    MatCardModule,
    MatButtonModule,
    MatIconModule,
    MatProgressBarModule,
    ClinicalRecordEditorComponent,
    AudioPanelComponent,
  ],
  template: `
    @if (loading()) {
      <mat-progress-bar mode="indeterminate" aria-label="Carregando atendimento" />
    }

    @if (errorMessage(); as message) {
      <p class="page-error" role="alert">{{ message }}</p>
      <a mat-button routerLink="/agenda"><mat-icon>arrow_back</mat-icon> Voltar para a agenda</a>
    }

    @if (appointment(); as a) {
      <header class="page-header">
        <div>
          <a mat-button routerLink="/agenda" class="back-link"><mat-icon>arrow_back</mat-icon> Agenda</a>
          <h1 class="page-header__title">Atendimento — {{ a.patientName }}</h1>
          <p class="page-header__subtitle">
            {{ when() }} · {{ modalityLabels[a.modality] }} · {{ statusLabels[a.status] }} · {{ a.price | currency }}
          </p>
        </div>
        <div class="page-header__actions">
          <a mat-stroked-button [routerLink]="['/pacientes', a.patientId]"><mat-icon>person</mat-icon> Cadastro do paciente</a>
        </div>
      </header>

      @if (a.permissions.canAccessClinical) {
        <div class="encounter">
          <mat-card appearance="outlined">
            <mat-card-content>
              <app-clinical-record-editor
                [record]="record()"
                [patientId]="a.patientId"
                [appointmentId]="a.id"
                [canCreate]="canWrite()"
                (changed)="record.set($event)"
              />
            </mat-card-content>
          </mat-card>
          <mat-card appearance="outlined">
            <mat-card-content>
              <app-audio-panel [appointmentId]="a.id" [canRecord]="canWrite() && a.status !== 'NoShow'" />
            </mat-card-content>
          </mat-card>
        </div>
      } @else {
        <p class="page-error" role="alert">O atendimento clínico é acessível apenas ao psicólogo responsável pela consulta.</p>
      }
    }
  `,
  styles: `
    .back-link {
      margin-left: -12px;
    }
    .encounter {
      display: grid;
      grid-template-columns: minmax(0, 3fr) minmax(280px, 2fr);
      gap: 16px;
      align-items: start;
    }
    @media (max-width: 959.98px) {
      .encounter {
        grid-template-columns: 1fr;
      }
    }
  `,
  changeDetection: ChangeDetectionStrategy.OnPush,
})
export class EncounterPage implements OnInit {
  private readonly appointments = inject(AppointmentsService);
  private readonly clinical = inject(ClinicalService);

  /** Parâmetro de rota (withComponentInputBinding). */
  readonly appointmentId = input.required<string>();

  protected readonly statusLabels = APPOINTMENT_STATUS_LABELS;
  protected readonly modalityLabels = MODALITY_LABELS;
  protected readonly appointment = signal<Appointment | null>(null);
  protected readonly record = signal<ClinicalRecord | null>(null);
  protected readonly loading = signal(true);
  protected readonly errorMessage = signal<string | null>(null);

  /** Registrar e gravar não se aplica a consultas canceladas. */
  protected readonly canWrite = computed(() => this.appointment()?.status !== 'Cancelled');
  protected readonly when = computed(() => {
    const a = this.appointment();
    if (!a) {
      return '';
    }
    const date = formatDateKey(dateKeyOf(a.startsAtUtc), { weekday: 'long', day: '2-digit', month: 'long', year: 'numeric' });
    return `${date}, ${timeOf(a.startsAtUtc)}–${timeOf(a.endsAtUtc)}`;
  });

  ngOnInit(): void {
    this.appointments.get(this.appointmentId()).subscribe({
      next: (appointment) => {
        this.appointment.set(appointment);
        if (!appointment.permissions.canAccessClinical) {
          this.loading.set(false);
          return;
        }
        this.clinical.getForAppointment(appointment.id).subscribe({
          next: (record) => {
            this.record.set(record);
            this.loading.set(false);
          },
          error: (error: unknown) => this.fail(error),
        });
      },
      error: (error: unknown) => this.fail(error),
    });
  }

  private fail(error: unknown): void {
    this.loading.set(false);
    this.errorMessage.set(toApiError(error).userMessage);
  }
}
