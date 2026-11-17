import { ComponentFixture, TestBed } from '@angular/core/testing';

import { Appointment } from './agenda.models';
import { SlotSelection, TimeGridComponent } from './time-grid.component';

function appointment(overrides: Partial<Appointment>): Appointment {
  return {
    id: 'a-1',
    patientId: 'p-1',
    patientName: 'Mariana Alves',
    professionalUserId: 'u-1',
    professionalName: 'Ana Ribeiro',
    startsAtUtc: '2030-01-07T12:00:00Z',
    endsAtUtc: '2030-01-07T12:50:00Z',
    durationMinutes: 50,
    modality: 'InPerson',
    status: 'Confirmed',
    price: 200,
    administrativeNotes: null,
    cancellationReason: null,
    unitId: null,
    unitName: null,
    permissions: { canEdit: true, canChangeStatus: true, canAccessClinical: false },
    ...overrides,
  };
}

describe('TimeGridComponent', () => {
  let fixture: ComponentFixture<TimeGridComponent>;
  let element: HTMLElement;

  beforeEach(async () => {
    await TestBed.configureTestingModule({ imports: [TimeGridComponent] }).compileComponents();
    fixture = TestBed.createComponent(TimeGridComponent);
    fixture.componentRef.setInput('days', ['2030-01-07', '2030-01-08']);
    fixture.componentRef.setInput('appointments', [
      appointment({}),
      appointment({ id: 'a-2', patientName: 'Pedro Lima', professionalName: 'Bruno Costa', status: 'Scheduled' }),
    ]);
    fixture.componentRef.setInput('canCreate', true);
    fixture.detectChanges();
    element = fixture.nativeElement as HTMLElement;
  });

  it('posiciona consultas no horário de São Paulo (09:00 = 2h abaixo do início às 7h)', () => {
    const event = element.querySelector<HTMLElement>('.event--confirmed')!;
    expect(event.style.top).toBe('120px');
    expect(event.style.height).toBe('50px');
    expect(event.getAttribute('aria-label')).toBe('09:00 às 09:50, Mariana Alves, com Ana Ribeiro, Confirmada');
  });

  it('coloca consultas simultâneas lado a lado', () => {
    const events = Array.from(element.querySelectorAll<HTMLElement>('.event'));
    expect(events).toHaveLength(2);
    expect(events.map((e) => e.style.width)).toEqual(['calc(50% - 4px)', 'calc(50% - 4px)']);
  });

  it('emite a data e o horário do intervalo clicado', () => {
    const selected: SlotSelection[] = [];
    fixture.componentInstance.slotSelected.subscribe((slot) => selected.push(slot));

    element.querySelector<HTMLButtonElement>('button[aria-label$="às 10:30"]')!.click();

    expect(selected).toEqual([{ date: '2030-01-07', time: '10:30' }]);
  });

  it('não oferece intervalos clicáveis sem permissão de agendar', () => {
    fixture.componentRef.setInput('canCreate', false);
    fixture.detectChanges();
    expect(element.querySelector('.grid__slot')).toBeNull();
  });
});
