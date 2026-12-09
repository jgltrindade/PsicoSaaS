import { ChangeDetectionStrategy, Component, DestroyRef, computed, inject, input, output, signal } from '@angular/core';

import { dateKeyOf, formatDateKey, minutesOfDay, timeOf, todayKey } from '../../core/time/sao-paulo-time';
import { APPOINTMENT_STATUS_LABELS, Appointment, MODALITY_LABELS } from './agenda.models';
import { PositionedEvent, layoutDayEvents } from './calendar-layout';

const PX_PER_MINUTE = 1;
const DEFAULT_START_HOUR = 7;
const DEFAULT_END_HOUR = 21;

interface DayColumn {
  key: string;
  label: string;
  weekday: string;
  number: string;
  isToday: boolean;
  events: PositionedEvent<Appointment>[];
}

export interface SlotSelection {
  date: string;
  time: string;
}

/** Grade de horários para as visões de dia e semana (horários de São Paulo). */
@Component({
  selector: 'app-time-grid',
  template: `
    <div class="grid" [style.--days]="columns().length">
      <div class="grid__header">
        <div class="grid__corner"></div>
        @for (day of columns(); track day.key) {
          <div class="grid__day-label" [class.grid__day-label--today]="day.isToday" [attr.aria-label]="day.label">
            <span class="grid__weekday">{{ day.weekday }}{{ day.isToday ? ' · hoje' : '' }}</span>
            <span class="grid__day-number">{{ day.number }}</span>
          </div>
        }
      </div>

      <div class="grid__body" [style.height.px]="bodyHeight()">
        <div class="grid__hours" aria-hidden="true">
          @for (hour of hours(); track hour) {
            <div class="grid__hour" [style.height.px]="60 * pxPerMinute">{{ hour < 10 ? '0' + hour : hour }}h</div>
          }
        </div>

        @for (day of columns(); track day.key) {
          <div class="grid__column" [class.grid__column--today]="day.isToday">
            @if (canCreate()) {
              @for (slot of slots(); track slot) {
                <button
                  type="button"
                  class="grid__slot"
                  [style.height.px]="30 * pxPerMinute"
                  [attr.aria-label]="'Agendar em ' + day.label + ' às ' + slot"
                  (click)="slotSelected.emit({ date: day.key, time: slot })"
                ></button>
              }
            } @else {
              @for (hour of hours(); track hour) {
                <div class="grid__hour-line" [style.height.px]="60 * pxPerMinute"></div>
              }
            }

            @if (day.isToday && nowOffset() !== null) {
              <div class="grid__now" [style.top.px]="nowOffset()" aria-hidden="true"></div>
            }

            @for (event of day.events; track event.item.id) {
              <button
                type="button"
                [class]="'event event--' + event.item.status.toLowerCase() + ' app-tone--' + (tones()[event.item.professionalUserId] ?? 'sage')"
                [class.event--selected]="event.item.id === selectedId()"
                [attr.aria-pressed]="event.item.id === selectedId()"
                [style.top.px]="(event.start - startMinutes()) * pxPerMinute"
                [style.height.px]="(event.end - event.start) * pxPerMinute"
                [style.left]="'calc(' + (event.lane / event.lanes) * 100 + '% + 2px)'"
                [style.width]="'calc(' + 100 / event.lanes + '% - 4px)'"
                [attr.aria-label]="describe(event.item)"
                (click)="appointmentSelected.emit(event.item)"
              >
                <span class="event__title">{{ event.item.patientName }}</span>
                <span class="event__meta">{{ meta(event.item) }}</span>
              </button>
            }
          </div>
        }
      </div>
    </div>
  `,
  styleUrl: './time-grid.component.scss',
  changeDetection: ChangeDetectionStrategy.OnPush,
})
export class TimeGridComponent {
  readonly days = input.required<string[]>();
  readonly appointments = input.required<Appointment[]>();
  readonly canCreate = input(false);
  /** Tom de cor de cada psicólogo (classe app-tone--*), por id. */
  readonly tones = input<Record<string, string>>({});
  readonly selectedId = input<string | null>(null);

  readonly appointmentSelected = output<Appointment>();
  readonly slotSelected = output<SlotSelection>();

  protected readonly pxPerMinute = PX_PER_MINUTE;
  private readonly now = signal(new Date());

  constructor() {
    const timer = setInterval(() => this.now.set(new Date()), 60_000);
    inject(DestroyRef).onDestroy(() => clearInterval(timer));
  }

  /** Amplia o intervalo padrão (7h–21h) se houver consultas fora dele. */
  private readonly hourRange = computed(() => {
    let start = DEFAULT_START_HOUR;
    let end = DEFAULT_END_HOUR;
    for (const appointment of this.appointments()) {
      start = Math.min(start, Math.floor(minutesOfDay(appointment.startsAtUtc) / 60));
      end = Math.max(end, Math.ceil((minutesOfDay(appointment.startsAtUtc) + appointment.durationMinutes) / 60));
    }
    return { start, end: Math.min(end, 24) };
  });

  protected readonly startMinutes = computed(() => this.hourRange().start * 60);
  protected readonly hours = computed(() => {
    const { start, end } = this.hourRange();
    return Array.from({ length: end - start }, (_, i) => start + i);
  });
  protected readonly slots = computed(() =>
    this.hours().flatMap((hour) => [`${String(hour).padStart(2, '0')}:00`, `${String(hour).padStart(2, '0')}:30`]),
  );
  protected readonly bodyHeight = computed(() => this.hours().length * 60 * PX_PER_MINUTE);

  /** Linha do horário atual na coluna de hoje, se estiver dentro da grade. */
  protected readonly nowOffset = computed(() => {
    const minutes = minutesOfDay(this.now()) - this.startMinutes();
    return minutes >= 0 && minutes <= this.hours().length * 60 ? minutes * PX_PER_MINUTE : null;
  });

  protected readonly columns = computed<DayColumn[]>(() => {
    const today = todayKey();
    const byDay = new Map<string, Appointment[]>();
    for (const appointment of this.appointments()) {
      const key = dateKeyOf(appointment.startsAtUtc);
      byDay.set(key, [...(byDay.get(key) ?? []), appointment]);
    }

    return this.days().map((key) => ({
      key,
      label: formatDateKey(key, { weekday: 'long', day: 'numeric', month: 'long' }),
      weekday: formatDateKey(key, { weekday: 'short' }).replace('.', ''),
      number: formatDateKey(key, { day: 'numeric' }),
      isToday: key === today,
      events: layoutDayEvents(
        (byDay.get(key) ?? []).map((item) => {
          const start = minutesOfDay(item.startsAtUtc);
          return { item, start, end: Math.min(start + item.durationMinutes, 24 * 60) };
        }),
      ),
    }));
  });

  protected meta(appointment: Appointment): string {
    const parts = [timeOf(appointment.startsAtUtc), appointment.unitName ?? MODALITY_LABELS[appointment.modality]];
    if (appointment.status === 'Cancelled' || appointment.status === 'NoShow') {
      parts.push(APPOINTMENT_STATUS_LABELS[appointment.status]);
    }
    return parts.join(' · ');
  }

  protected describe(appointment: Appointment): string {
    const end = timeOf(appointment.endsAtUtc);
    return `${timeOf(appointment.startsAtUtc)} às ${end}, ${appointment.patientName}, com ${appointment.professionalName}, ${APPOINTMENT_STATUS_LABELS[appointment.status]}`;
  }
}
