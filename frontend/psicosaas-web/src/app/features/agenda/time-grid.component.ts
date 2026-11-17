import { ChangeDetectionStrategy, Component, computed, input, output } from '@angular/core';

import { dateKeyOf, formatDateKey, minutesOfDay, timeOf, todayKey } from '../../core/time/sao-paulo-time';
import { APPOINTMENT_STATUS_LABELS, Appointment } from './agenda.models';
import { PositionedEvent, layoutDayEvents } from './calendar-layout';

const PX_PER_MINUTE = 1;
const DEFAULT_START_HOUR = 7;
const DEFAULT_END_HOUR = 21;

interface DayColumn {
  key: string;
  label: string;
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
          <div class="grid__day-label" [class.grid__day-label--today]="day.isToday">{{ day.label }}</div>
        }
      </div>

      <div class="grid__body" [style.height.px]="bodyHeight()">
        <div class="grid__hours" aria-hidden="true">
          @for (hour of hours(); track hour) {
            <div class="grid__hour" [style.height.px]="60 * pxPerMinute">{{ hour }}:00</div>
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

            @for (event of day.events; track event.item.id) {
              <button
                type="button"

                [class]="'event event--' + event.item.status.toLowerCase()"
                [style.top.px]="(event.start - startMinutes()) * pxPerMinute"
                [style.height.px]="(event.end - event.start) * pxPerMinute"
                [style.left]="'calc(' + (event.lane / event.lanes) * 100 + '% + 2px)'"
                [style.width]="'calc(' + 100 / event.lanes + '% - 4px)'"
                [attr.aria-label]="describe(event.item)"
                (click)="appointmentSelected.emit(event.item)"
              >
                <span class="event__time">{{ time(event.item.startsAtUtc) }}</span>
                <span class="event__title">{{ event.item.patientName }}</span>
                @if (showProfessional()) {
                  <span class="event__subtitle">{{ event.item.professionalName }}</span>
                }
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
  readonly showProfessional = input(false);

  readonly appointmentSelected = output<Appointment>();
  readonly slotSelected = output<SlotSelection>();

  protected readonly pxPerMinute = PX_PER_MINUTE;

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

  protected readonly columns = computed<DayColumn[]>(() => {
    const today = todayKey();
    const byDay = new Map<string, Appointment[]>();
    for (const appointment of this.appointments()) {
      const key = dateKeyOf(appointment.startsAtUtc);
      byDay.set(key, [...(byDay.get(key) ?? []), appointment]);
    }

    return this.days().map((key) => ({
      key,
      label: formatDateKey(key, { weekday: 'short', day: '2-digit', month: '2-digit' }),
      isToday: key === today,
      events: layoutDayEvents(
        (byDay.get(key) ?? []).map((item) => {
          const start = minutesOfDay(item.startsAtUtc);
          return { item, start, end: Math.min(start + item.durationMinutes, 24 * 60) };
        }),
      ),
    }));
  });

  protected time(value: string): string {
    return timeOf(value);
  }

  protected describe(appointment: Appointment): string {
    const end = timeOf(appointment.endsAtUtc);
    return `${timeOf(appointment.startsAtUtc)} às ${end}, ${appointment.patientName}, com ${appointment.professionalName}, ${APPOINTMENT_STATUS_LABELS[appointment.status]}`;
  }
}
