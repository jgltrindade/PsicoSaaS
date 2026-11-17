import { ChangeDetectionStrategy, Component, computed, input, output } from '@angular/core';

import { dateKeyOf, formatDateKey, isSameMonth, monthGridDays, timeOf, todayKey } from '../../core/time/sao-paulo-time';
import { Appointment } from './agenda.models';

const MAX_VISIBLE = 3;

/** Visão mensal: até três consultas por dia e atalho para a visão diária. */
@Component({
  selector: 'app-month-grid',
  template: `
    <div class="month">
      <div class="month__weekdays">
        @for (weekday of weekdays; track weekday) {
          <div class="month__weekday">{{ weekday }}</div>
        }
      </div>
      <div class="month__days">
        @for (day of cells(); track day.key) {
          <div class="month__cell" [class.month__cell--outside]="!day.inMonth" [class.month__cell--today]="day.isToday">
            <button type="button" class="month__day-number" [attr.aria-label]="'Ver o dia ' + day.label" (click)="daySelected.emit(day.key)">
              {{ day.number }}
            </button>
            @for (appointment of day.visible; track appointment.id) {
              <button
                type="button"
                [class]="'chip chip--' + appointment.status.toLowerCase()"
                [attr.aria-label]="time(appointment.startsAtUtc) + ', ' + appointment.patientName"
                (click)="appointmentSelected.emit(appointment)"
              >
                <strong>{{ time(appointment.startsAtUtc) }}</strong> {{ appointment.patientName }}
              </button>
            }
            @if (day.hidden > 0) {
              <button type="button" class="month__more" (click)="daySelected.emit(day.key)">+{{ day.hidden }} mais</button>
            }
          </div>
        }
      </div>
    </div>
  `,
  styleUrl: './month-grid.component.scss',
  changeDetection: ChangeDetectionStrategy.OnPush,
})
export class MonthGridComponent {
  readonly anchor = input.required<string>();
  readonly appointments = input.required<Appointment[]>();

  readonly appointmentSelected = output<Appointment>();
  readonly daySelected = output<string>();

  protected readonly weekdays = ['Seg', 'Ter', 'Qua', 'Qui', 'Sex', 'Sáb', 'Dom'];

  protected readonly cells = computed(() => {
    const today = todayKey();
    const byDay = new Map<string, Appointment[]>();
    for (const appointment of this.appointments()) {
      const key = dateKeyOf(appointment.startsAtUtc);
      byDay.set(key, [...(byDay.get(key) ?? []), appointment]);
    }

    return monthGridDays(this.anchor()).map((key) => {
      const items = byDay.get(key) ?? [];
      return {
        key,
        number: Number(key.slice(8)),
        label: formatDateKey(key, { day: '2-digit', month: 'long' }),
        inMonth: isSameMonth(key, this.anchor()),
        isToday: key === today,
        visible: items.slice(0, MAX_VISIBLE),
        hidden: Math.max(items.length - MAX_VISIBLE, 0),
      };
    });
  });

  protected time(value: string): string {
    return timeOf(value);
  }
}
