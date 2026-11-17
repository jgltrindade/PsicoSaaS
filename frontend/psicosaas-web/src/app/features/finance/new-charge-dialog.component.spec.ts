import { TestBed } from '@angular/core/testing';
import { MatDialogRef } from '@angular/material/dialog';
import { of } from 'rxjs';

import { Appointment } from '../agenda/agenda.models';
import { fakeCharge } from './finance-test-data';
import { FinanceService } from './finance.service';
import { NewChargeDialogComponent } from './new-charge-dialog.component';

describe('NewChargeDialogComponent', () => {
  const appointment: Appointment = {
    id: 'a-1',
    patientId: 'p-1',
    patientName: 'Mariana Alves',
    professionalUserId: 'u-1',
    professionalName: 'Ana Ribeiro',
    startsAtUtc: '2030-03-04T20:00:00Z',
    endsAtUtc: '2030-03-04T20:50:00Z',
    durationMinutes: 50,
    modality: 'InPerson',
    status: 'Completed',
    price: 200,
    administrativeNotes: null,
    cancellationReason: null,
    unitId: null,
    unitName: null,
    permissions: { canEdit: false, canChangeStatus: false, canAccessClinical: false },
  };
  const service = { billableAppointments: vi.fn(() => of([appointment])), createCharge: vi.fn() };
  const close = vi.fn();

  it('preenche valor e vencimento a partir da consulta e gera a cobrança', async () => {
    service.createCharge.mockReturnValue(of(fakeCharge()));
    await TestBed.configureTestingModule({
      imports: [NewChargeDialogComponent],
      providers: [
        { provide: FinanceService, useValue: service },
        { provide: MatDialogRef, useValue: { close } },
      ],
    }).compileComponents();
    const fixture = TestBed.createComponent(NewChargeDialogComponent);
    fixture.detectChanges();
    await fixture.whenStable();

    const component = fixture.componentInstance as unknown as {
      onAppointmentSelected(id: string): void;
      form: { patchValue(v: object): void; getRawValue(): { amount: number; dueDate: string } };
      describe(a: Appointment): string;
    };
    expect(component.describe(appointment)).toContain('04/03/2030 17:00 · Mariana Alves · R$');

    component.form.patchValue({ appointmentId: 'a-1' });
    component.onAppointmentSelected('a-1');
    expect(component.form.getRawValue()).toMatchObject({ amount: 200, dueDate: '2030-03-04' });

    (fixture.nativeElement as HTMLElement).querySelector<HTMLButtonElement>('button[type="submit"]')!.click();
    expect(service.createCharge).toHaveBeenCalledWith({ appointmentId: 'a-1', amount: 200, dueDate: '2030-03-04', description: null });
    expect(close).toHaveBeenCalled();
  });
});
