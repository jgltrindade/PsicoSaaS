import { TestBed } from '@angular/core/testing';
import { provideRouter } from '@angular/router';
import { of } from 'rxjs';

import { OrganizationRole } from '../../core/auth/auth.models';
import { AuthService } from '../../core/auth/auth.service';
import { PatientsService } from '../patients/patients.service';
import { Appointment } from './agenda.models';
import { AgendaPage } from './agenda.page';
import { AppointmentsService } from './appointments.service';

describe('AgendaPage', () => {
  const list = vi.fn();

  async function render(roles: OrganizationRole[], appointments: Appointment[] = []) {
    list.mockReset();
    list.mockReturnValue(of(appointments));
    await TestBed.configureTestingModule({
      imports: [AgendaPage],
      providers: [
        provideRouter([]),
        { provide: AppointmentsService, useValue: { list } },
        { provide: PatientsService, useValue: { professionals: () => of([{ userId: 'u-1', fullName: 'Ana Ribeiro' }]) } },
        { provide: AuthService, useValue: { hasAnyRole: (...r: OrganizationRole[]) => r.some((role) => roles.includes(role)) } },
      ],
    }).compileComponents();

    const fixture = TestBed.createComponent(AgendaPage);
    fixture.detectChanges();
    await fixture.whenStable();
    fixture.detectChanges();
    return { fixture, element: fixture.nativeElement as HTMLElement };
  }

  it('carrega as consultas do período exibido ao abrir a página', async () => {
    await render(['Receptionist']);

    expect(list).toHaveBeenCalledTimes(1);
    const range = list.mock.calls[0][0] as { from: Date; to: Date };
    expect(range.to.getTime() - range.from.getTime()).toBeGreaterThan(0);
  });

  it('recarrega ao trocar de período', async () => {
    const { fixture, element } = await render(['Receptionist']);

    element.querySelector<HTMLButtonElement>('button[aria-label="Próximo período"]')!.click();
    fixture.detectChanges();
    await fixture.whenStable();

    expect(list).toHaveBeenCalledTimes(2);
    const [first, second] = list.mock.calls.map((call) => (call[0] as { from: Date }).from.getTime());
    expect(second).toBeGreaterThan(first);
  });

  it('oculta "Nova consulta" para o financeiro', async () => {
    const { element } = await render(['Financial']);
    expect(element.querySelector('[data-testid="new-appointment"]')).toBeNull();
  });

  it('mostra a próxima consulta em aberto no painel, com o atalho para o atendimento', async () => {
    const now = Date.now();
    const appointment: Appointment = {
      id: 'ap-1',
      patientId: 'p-1',
      patientName: 'Mariana Alves',
      professionalUserId: 'u-1',
      professionalName: 'Ana Ribeiro',
      startsAtUtc: new Date(now - 10 * 60_000).toISOString(),
      endsAtUtc: new Date(now + 40 * 60_000).toISOString(),
      durationMinutes: 50,
      modality: 'Online',
      status: 'Confirmed',
      price: 200,
      administrativeNotes: null,
      cancellationReason: null,
      unitId: null,
      unitName: null,
      permissions: { canEdit: true, canChangeStatus: true, canAccessClinical: true },
    };
    const { element } = await render(['Psychologist'], [appointment]);

    const panel = element.querySelector('[data-testid="selected-appointment"]')!;
    expect(panel.querySelector('h2')?.textContent).toContain('Mariana Alves');
    expect(panel.textContent).toContain('Próxima');
    expect(panel.querySelector('a[href="/atendimentos/ap-1"]')?.textContent).toContain('Iniciar atendimento');
    expect(element.querySelector('[data-testid="agenda-summary"]')?.textContent).toContain('1 consulta');
    expect(element.querySelector('.ag-occ')?.textContent).toContain('Ana Ribeiro');
  });

  it('filtra pela pílula do psicólogo e volta a mostrar todos ao clicar de novo', async () => {
    const { fixture, element } = await render(['Receptionist']);
    const chip = [...element.querySelectorAll<HTMLButtonElement>('.ag-chip')].find((b) => b.textContent?.includes('Ana Ribeiro'))!;

    chip.click();
    fixture.detectChanges();
    await fixture.whenStable();
    expect((list.mock.calls.at(-1)![0] as { professionalUserId: string | null }).professionalUserId).toBe('u-1');
    expect(chip.getAttribute('aria-pressed')).toBe('true');

    chip.click();
    fixture.detectChanges();
    await fixture.whenStable();
    expect((list.mock.calls.at(-1)![0] as { professionalUserId: string | null }).professionalUserId).toBeNull();
  });
});
