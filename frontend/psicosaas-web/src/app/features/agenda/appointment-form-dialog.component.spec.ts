import { TestBed } from '@angular/core/testing';
import { MAT_DIALOG_DATA, MatDialogRef } from '@angular/material/dialog';
import { of, throwError } from 'rxjs';

import { OrganizationRole } from '../../core/auth/auth.models';
import { AuthService } from '../../core/auth/auth.service';
import { ApiError } from '../../core/http/api-error';
import { PatientsService } from '../patients/patients.service';
import { AppointmentFormDialogComponent, AppointmentFormDialogData } from './appointment-form-dialog.component';
import { AppointmentsService } from './appointments.service';

describe('AppointmentFormDialogComponent', () => {
  const create = vi.fn();
  const close = vi.fn();

  const patient = {
    id: 'p-1',
    fullName: 'Mariana Alves',
    professionals: [
      { userId: 'u-ana', fullName: 'Ana Ribeiro' },
      { userId: 'u-bruno', fullName: 'Bruno Costa' },
    ],
  };

  beforeEach(() => {
    create.mockReset();
    close.mockReset();
  });

  async function render(roles: OrganizationRole[], data: AppointmentFormDialogData) {
    await TestBed.configureTestingModule({
      imports: [AppointmentFormDialogComponent],
      providers: [
        { provide: MAT_DIALOG_DATA, useValue: data },
        { provide: MatDialogRef, useValue: { close } },
        { provide: AppointmentsService, useValue: { create, update: vi.fn() } },
        { provide: PatientsService, useValue: { list: vi.fn(() => of({ items: [] })), get: vi.fn() } },
        {
          provide: AuthService,
          useValue: {
            hasAnyRole: (...r: OrganizationRole[]) => r.some((role) => roles.includes(role)),
            session: () => ({ user: { id: 'u-ana' } }),
          },
        },
      ],
    }).compileComponents();

    const fixture = TestBed.createComponent(AppointmentFormDialogComponent);
    fixture.detectChanges();
    await fixture.whenStable();
    return { fixture, element: fixture.nativeElement as HTMLElement };
  }

  function setInput(element: HTMLElement, selector: string, value: string): void {
    const input = element.querySelector<HTMLInputElement>(selector)!;
    input.value = value;
    input.dispatchEvent(new Event('input'));
  }

  async function submit(fixture: { whenStable(): Promise<unknown>; detectChanges(): void }, element: HTMLElement) {
    element.querySelector<HTMLButtonElement>('button[type="submit"]')!.click();
    await fixture.whenStable();
    fixture.detectChanges();
  }

  it('envia o horário local de São Paulo com deslocamento explícito', async () => {
    create.mockReturnValue(of({ id: 'a-1' }));
    const { fixture, element } = await render(['Receptionist'], { patient, date: '2030-01-07', time: '09:00' });
    const component = fixture.componentInstance as unknown as { form: { patchValue(v: object): void } };
    component.form.patchValue({ professionalUserId: 'u-bruno', price: 250 });

    await submit(fixture, element);

    expect(create).toHaveBeenCalledWith(
      expect.objectContaining({
        patientId: 'p-1',
        professionalUserId: 'u-bruno',
        startsAt: '2030-01-07T09:00:00-03:00',
        durationMinutes: 50,
        price: 250,
      }),
    );
    expect(close).toHaveBeenCalledWith({ id: 'a-1' });
  });

  it('exige psicólogo, data e horário', async () => {
    const { fixture, element } = await render(['Receptionist'], { patient });
    setInput(element, 'input[type="date"]', '');
    await submit(fixture, element);

    expect(create).not.toHaveBeenCalled();
    expect(element.textContent).toContain('Selecione o psicólogo.');
    expect(element.textContent).toContain('Informe a data.');
    expect(element.textContent).toContain('Informe o horário.');
  });

  it('psicólogo sem papel administrativo só pode escolher a si mesmo (pré-selecionado)', async () => {
    const { fixture } = await render(['Psychologist'], { patient });
    const component = fixture.componentInstance as unknown as {
      professionalOptions(): { userId: string }[];
      form: { controls: { professionalUserId: { value: string } } };
    };

    expect(component.professionalOptions().map((p) => p.userId)).toEqual(['u-ana']);
    expect(component.form.controls.professionalUserId.value).toBe('u-ana');
  });

  it('exibe o erro de conflito de horário retornado pela API', async () => {
    create.mockReturnValue(throwError(() => new ApiError(422, 'Regra', 'O psicólogo já possui uma consulta nesse horário.')));
    const { fixture, element } = await render(['Psychologist'], { patient, date: '2030-01-07', time: '09:00' });

    await submit(fixture, element);

    expect(element.querySelector('[data-testid="appointment-error"]')?.textContent).toContain('já possui uma consulta');
    expect(close).not.toHaveBeenCalled();
  });
});
