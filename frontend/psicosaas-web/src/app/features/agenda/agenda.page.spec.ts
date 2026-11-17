import { TestBed } from '@angular/core/testing';
import { provideRouter } from '@angular/router';
import { of } from 'rxjs';

import { OrganizationRole } from '../../core/auth/auth.models';
import { AuthService } from '../../core/auth/auth.service';
import { PatientsService } from '../patients/patients.service';
import { AgendaPage } from './agenda.page';
import { AppointmentsService } from './appointments.service';

describe('AgendaPage', () => {
  const list = vi.fn();

  async function render(roles: OrganizationRole[]) {
    list.mockReset();
    list.mockReturnValue(of([]));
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
});
