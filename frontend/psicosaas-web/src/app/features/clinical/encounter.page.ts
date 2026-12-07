import { CurrencyPipe, NgTemplateOutlet } from '@angular/common';
import { ChangeDetectionStrategy, Component, DestroyRef, computed, effect, inject, input, signal, untracked, viewChild } from '@angular/core';
import { MatButtonModule } from '@angular/material/button';
import { MatCardModule } from '@angular/material/card';
import { MatDialog } from '@angular/material/dialog';
import { MatIconModule } from '@angular/material/icon';
import { MatProgressBarModule } from '@angular/material/progress-bar';
import { RouterLink } from '@angular/router';
import { Subscription, forkJoin, of } from 'rxjs';
import { catchError } from 'rxjs/operators';

import { toApiError } from '../../core/http/api-error';
import { addDays, dateKeyOf, formatDateKey, timeOf } from '../../core/time/sao-paulo-time';
import { APPOINTMENT_STATUS_LABELS, Appointment, MODALITY_LABELS } from '../agenda/agenda.models';
import { AppointmentFormDialogComponent, AppointmentFormDialogData } from '../agenda/appointment-form-dialog.component';
import { AppointmentsService } from '../agenda/appointments.service';
import { AudioPanelComponent } from './audio-panel.component';
import { ClinicalRecordEditorComponent } from './clinical-record-editor.component';
import { ClinicalRecord, ClinicalSessionContext } from './clinical.models';
import { ClinicalService } from './clinical.service';

export type EncounterStep = 'prepare' | 'session' | 'record' | 'conclude';

const STEPS: readonly { id: EncounterStep; label: string; hint: string }[] = [
  { id: 'prepare', label: 'Preparar', hint: 'o que retomar' },
  { id: 'session', label: 'Sessão', hint: 'áudio e anotações' },
  { id: 'record', label: 'Registro', hint: 'evolução clínica' },
  { id: 'conclude', label: 'Concluir', hint: 'finalizar e retorno' },
];

const CLOCK_REFRESH_MS = 30_000;

/**
 * Etapa em que a tela abre, deduzida da consulta (nada é gravado): registro finalizado → Concluir;
 * antes do horário → Preparar; durante → Sessão; depois (ou consulta encerrada) → Registro.
 */
export function initialEncounterStep(appointment: Appointment, record: ClinicalRecord | null, now: Date): EncounterStep {
  if (record?.status === 'Finalized') {
    return 'conclude';
  }
  if (appointment.status !== 'Scheduled' && appointment.status !== 'Confirmed') {
    return 'record';
  }
  const time = now.getTime();
  if (time < new Date(appointment.startsAtUtc).getTime()) {
    return record ? 'session' : 'prepare';
  }
  return time <= new Date(appointment.endsAtUtc).getTime() ? 'session' : 'record';
}

/**
 * Tela de atendimento em etapas (Preparar, Sessão, Registro, Concluir). As etapas orientam, não
 * bloqueiam: qualquer uma pode ser aberta a qualquer momento. Editor e áudio ficam montados o tempo
 * todo (só mudam de lugar), para não perder texto nem interromper uma gravação ao trocar de etapa.
 */
@Component({
  selector: 'app-encounter-page',
  imports: [
    RouterLink,
    CurrencyPipe,
    NgTemplateOutlet,
    MatCardModule,
    MatButtonModule,
    MatIconModule,
    MatProgressBarModule,
    ClinicalRecordEditorComponent,
    AudioPanelComponent,
  ],
  templateUrl: './encounter.page.html',
  styleUrl: './encounter.page.scss',
  changeDetection: ChangeDetectionStrategy.OnPush,
})
export class EncounterPage {
  private readonly appointments = inject(AppointmentsService);
  private readonly clinical = inject(ClinicalService);
  private readonly dialog = inject(MatDialog);

  /** Parâmetro de rota (withComponentInputBinding). */
  readonly appointmentId = input.required<string>();

  protected readonly steps = STEPS;
  protected readonly statusLabels = APPOINTMENT_STATUS_LABELS;
  protected readonly modalityLabels = MODALITY_LABELS;
  protected readonly appointment = signal<Appointment | null>(null);
  protected readonly record = signal<ClinicalRecord | null>(null);
  protected readonly context = signal<ClinicalSessionContext | null>(null);
  protected readonly contextError = signal(false);
  protected readonly step = signal<EncounterStep>('prepare');
  protected readonly loading = signal(true);
  protected readonly errorMessage = signal<string | null>(null);
  protected readonly actionError = signal<string | null>(null);
  protected readonly completing = signal(false);
  protected readonly now = signal(new Date());

  private readonly audioPanel = viewChild(AudioPanelComponent);
  protected readonly recording = computed(() => this.audioPanel()?.recording() ?? false);

  private loadRequest?: Subscription;

  /** Registrar e gravar não se aplica a consultas canceladas. */
  protected readonly canWrite = computed(() => this.appointment()?.status !== 'Cancelled');
  protected readonly canRecordAudio = computed(() => {
    const status = this.appointment()?.status;
    return status !== 'Cancelled' && status !== 'NoShow';
  });
  /** Falta e cancelamento não seguem o roteiro da sessão. */
  protected readonly showSteps = computed(() => this.canRecordAudio());
  protected readonly recordFinalized = computed(() => this.record()?.status === 'Finalized');

  protected readonly initials = computed(() => {
    const parts = (this.appointment()?.patientName ?? '').trim().split(/\s+/).filter(Boolean);
    return ((parts[0]?.[0] ?? '') + (parts.length > 1 ? parts[parts.length - 1][0] : '')).toLocaleUpperCase('pt-BR');
  });

  protected readonly summary = computed(() => {
    const a = this.appointment();
    if (!a) {
      return '';
    }
    const date = formatDateKey(dateKeyOf(a.startsAtUtc), { weekday: 'long', day: 'numeric', month: 'long' });
    const parts = [
      `${date.charAt(0).toLocaleUpperCase('pt-BR')}${date.slice(1)}, ${timeOf(a.startsAtUtc)}–${timeOf(a.endsAtUtc)}`,
      this.modalityLabels[a.modality] + (a.unitName ? ` · ${a.unitName}` : ''),
    ];
    const session = this.context()?.sessionNumber;
    return (session ? [`${session}ª sessão`, ...parts] : parts).join(' · ');
  });

  /** Relógio da sessão: só no dia da consulta e com ela em aberto. */
  protected readonly clock = computed(() => {
    const a = this.appointment();
    const now = this.now();
    if (!a || (a.status !== 'Scheduled' && a.status !== 'Confirmed') || dateKeyOf(a.startsAtUtc) !== dateKeyOf(now)) {
      return null;
    }
    const start = new Date(a.startsAtUtc).getTime();
    const end = new Date(a.endsAtUtc).getTime();
    if (now.getTime() < start) {
      return { label: `Começa às ${timeOf(a.startsAtUtc)}`, detail: `${a.durationMinutes} min`, progress: null, over: false };
    }
    const elapsed = Math.floor((now.getTime() - start) / 60_000);
    if (now.getTime() <= end) {
      return { label: `${elapsed} min`, detail: `de ${a.durationMinutes} min · termina às ${timeOf(a.endsAtUtc)}`, progress: (elapsed / a.durationMinutes) * 100, over: false };
    }
    const over = Math.floor((now.getTime() - end) / 60_000);
    return { label: `Horário encerrado às ${timeOf(a.endsAtUtc)}`, detail: over > 0 ? `+${over} min` : '', progress: 100, over: true };
  });

  protected readonly canComplete = computed(() => {
    const a = this.appointment();
    return (
      !!a &&
      a.permissions.canChangeStatus &&
      (a.status === 'Scheduled' || a.status === 'Confirmed') &&
      this.now().getTime() >= new Date(a.startsAtUtc).getTime()
    );
  });

  protected readonly nextAppointmentAt = computed(() => this.context()?.nextAppointmentAtUtc ?? null);

  constructor() {
    const timer = setInterval(() => this.now.set(new Date()), CLOCK_REFRESH_MS);
    inject(DestroyRef).onDestroy(() => {
      clearInterval(timer);
      this.loadRequest?.unsubscribe();
    });

    // A rota reaproveita a página ao abrir outro atendimento ("Ler registro completo"): recarrega tudo.
    effect(() => {
      const id = this.appointmentId();
      untracked(() => this.load(id));
    });
  }

  protected goTo(step: EncounterStep): void {
    this.step.set(step);
  }

  protected isDone(step: EncounterStep): boolean {
    const order = STEPS.findIndex((s) => s.id === step);
    const current = STEPS.findIndex((s) => s.id === this.step());
    return order < current || (step === 'conclude' && this.recordFinalized() && this.appointment()?.status === 'Completed');
  }

  protected onRecordChanged(record: ClinicalRecord): void {
    const wasFinalized = this.recordFinalized();
    this.record.set(record);
    if (record.status === 'Finalized' && !wasFinalized && this.showSteps()) {
      this.step.set('conclude');
    }
  }

  protected completeAppointment(): void {
    const a = this.appointment();
    if (!a) {
      return;
    }
    this.completing.set(true);
    this.actionError.set(null);
    this.appointments.complete(a.id).subscribe({
      next: (updated) => {
        this.completing.set(false);
        this.appointment.set(updated);
      },
      error: (error: unknown) => {
        this.completing.set(false);
        this.actionError.set(toApiError(error).userMessage);
      },
    });
  }

  /** Abre o agendamento já com o paciente, o psicólogo e o mesmo horário uma semana depois. */
  protected scheduleReturn(): void {
    const a = this.appointment();
    if (!a) {
      return;
    }
    const data: AppointmentFormDialogData = {
      patient: { id: a.patientId, fullName: a.patientName, professionals: [{ userId: a.professionalUserId, fullName: a.professionalName }] },
      date: addDays(dateKeyOf(a.startsAtUtc), 7),
      time: timeOf(a.startsAtUtc),
    };
    this.dialog
      .open<AppointmentFormDialogComponent, AppointmentFormDialogData, Appointment>(AppointmentFormDialogComponent, { data })
      .afterClosed()
      .subscribe((saved) => {
        if (saved) {
          this.context.update((c) => (c ? { ...c, nextAppointmentAtUtc: saved.startsAtUtc } : c));
        }
      });
  }

  protected shortDate(utc: string): string {
    return formatDateKey(dateKeyOf(utc), { day: '2-digit', month: '2-digit' });
  }

  protected dateTime(utc: string): string {
    return `${formatDateKey(dateKeyOf(utc), { weekday: 'short', day: '2-digit', month: '2-digit' }).replace('.', '')} às ${timeOf(utc)}`;
  }

  private load(appointmentId: string): void {
    this.loadRequest?.unsubscribe();
    this.loading.set(true);
    this.errorMessage.set(null);
    this.actionError.set(null);
    this.appointment.set(null);
    this.record.set(null);
    this.context.set(null);
    this.contextError.set(false);

    this.loadRequest = this.appointments.get(appointmentId).subscribe({
      next: (appointment) => {
        if (!appointment.permissions.canAccessClinical) {
          this.appointment.set(appointment);
          this.loading.set(false);
          return;
        }
        this.loadRequest = forkJoin({
          record: this.clinical.getForAppointment(appointment.id),
          // Sem o contexto a tela continua útil: só o "Para lembrar" fica indisponível.
          context: this.clinical.sessionContext(appointment.id).pipe(catchError(() => of(null))),
        }).subscribe({
          next: ({ record, context }) => {
            this.record.set(record);
            this.context.set(context);
            this.contextError.set(context === null);
            this.step.set(initialEncounterStep(appointment, record, new Date()));
            this.appointment.set(appointment);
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
