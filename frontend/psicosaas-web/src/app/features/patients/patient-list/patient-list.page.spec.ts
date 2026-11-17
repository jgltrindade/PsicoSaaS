import { TestBed } from '@angular/core/testing';
import { provideRouter } from '@angular/router';
import { of } from 'rxjs';

import { OrganizationRole } from '../../../core/auth/auth.models';
import { AuthService } from '../../../core/auth/auth.service';
import { PatientsService } from '../patients.service';
import { PatientListPage } from './patient-list.page';

describe('PatientListPage', () => {
  const list = vi.fn();

  async function render(roles: OrganizationRole[]) {
    list.mockReturnValue(
      of({
        items: [
          {
            id: 'p-1',
            fullName: 'Mariana Alves',
            phone: '11987650001',
            email: null,
            status: 'Active',
            professionals: [{ userId: 'u-1', fullName: 'Ana Ribeiro' }],
          },
        ],
        page: 1,
        pageSize: 20,
        totalCount: 1,
      }),
    );

    await TestBed.configureTestingModule({
      imports: [PatientListPage],
      providers: [
        provideRouter([]),
        { provide: PatientsService, useValue: { list } },
        { provide: AuthService, useValue: { hasAnyRole: (...r: OrganizationRole[]) => r.some((role) => roles.includes(role)) } },
      ],
    }).compileComponents();

    const fixture = TestBed.createComponent(PatientListPage);
    fixture.detectChanges();
    await fixture.whenStable();
    fixture.detectChanges();
    return fixture.nativeElement as HTMLElement;
  }

  beforeEach(() => list.mockReset());

  it('lista pacientes com telefone formatado e psicólogos vinculados', async () => {
    const element = await render(['Receptionist']);

    expect(element.textContent).toContain('Mariana Alves');
    expect(element.textContent).toContain('(11) 98765-0001');
    expect(element.textContent).toContain('Ana Ribeiro');
    expect(list).toHaveBeenCalledWith(expect.objectContaining({ page: 1, pageSize: 20, status: 'Active' }));
  });

  it('mostra "Novo paciente" para recepção', async () => {
    const element = await render(['Receptionist']);
    expect(element.querySelector('[data-testid="new-patient"]')).not.toBeNull();
  });

  it('oculta "Novo paciente" para o financeiro (somente leitura)', async () => {
    const element = await render(['Financial']);
    expect(element.querySelector('[data-testid="new-patient"]')).toBeNull();
  });

  it('informa ao psicólogo que a lista contém apenas pacientes vinculados', async () => {
    const element = await render(['Psychologist']);
    expect(element.textContent).toContain('Exibindo apenas pacientes vinculados a você.');
  });
});
