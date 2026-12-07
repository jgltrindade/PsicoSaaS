import { TestBed } from '@angular/core/testing';
import { provideRouter } from '@angular/router';
import { RouterTestingHarness } from '@angular/router/testing';
import { of } from 'rxjs';

import { OrganizationRole } from '../../../core/auth/auth.models';
import { AuthService } from '../../../core/auth/auth.service';
import { PatientsService } from '../patients.service';
import { PATIENT_VIEW_KEY, PatientListPage } from './patient-list.page';

describe('PatientListPage', () => {
  const list = vi.fn();

  afterEach(() => localStorage.removeItem(PATIENT_VIEW_KEY));

  async function renderFixture(roles: OrganizationRole[]) {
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
    return fixture;
  }

  async function render(roles: OrganizationRole[]) {
    return (await renderFixture(roles)).nativeElement as HTMLElement;
  }

  beforeEach(() => {
    list.mockReset();
    localStorage.removeItem(PATIENT_VIEW_KEY);
  });

  it('alterna entre lista e cards sem nova requisição e lembra a escolha', async () => {
    const fixture = await renderFixture(['Receptionist']);
    const element = fixture.nativeElement as HTMLElement;
    expect(element.querySelector('table')).not.toBeNull();
    expect(element.querySelector('[data-testid="patient-cards"]')).toBeNull();

    element.querySelector<HTMLButtonElement>('[data-testid="view-cards"] button')!.click();
    fixture.detectChanges();
    await fixture.whenStable();

    const cards = element.querySelectorAll('[data-testid="patient-card"]');
    expect(cards.length).toBe(1);
    expect(cards[0].textContent).toContain('Mariana Alves');
    expect(cards[0].textContent).toContain('(11) 98765-0001');
    expect(cards[0].textContent).toContain('Ana Ribeiro');
    expect(element.querySelector('table')).toBeNull();
    expect(element.querySelector('mat-paginator')).not.toBeNull();
    expect(list).toHaveBeenCalledTimes(1);
    expect(localStorage.getItem(PATIENT_VIEW_KEY)).toBe('cards');

    element.querySelector<HTMLButtonElement>('[data-testid="view-table"] button')!.click();
    fixture.detectChanges();
    expect(element.querySelector('table')).not.toBeNull();
    expect(localStorage.getItem(PATIENT_VIEW_KEY)).toBe('table');
    expect(list).toHaveBeenCalledTimes(1);
  });

  it('abre direto em cards quando essa foi a última escolha', async () => {
    localStorage.setItem(PATIENT_VIEW_KEY, 'cards');
    const element = await render(['Psychologist']);

    expect(element.querySelectorAll('[data-testid="patient-card"]').length).toBe(1);
    expect(element.querySelector('table')).toBeNull();
  });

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

  it('aplica a busca vinda da página inicial (?busca=) já na primeira carga', async () => {
    list.mockReturnValue(of({ items: [], page: 1, pageSize: 20, totalCount: 0 }));
    TestBed.configureTestingModule({
      providers: [
        provideRouter([{ path: 'pacientes', component: PatientListPage }]),
        { provide: PatientsService, useValue: { list } },
        { provide: AuthService, useValue: { hasAnyRole: () => false } },
      ],
    });

    const harness = await RouterTestingHarness.create();
    await harness.navigateByUrl('/pacientes?busca=Mariana', PatientListPage);

    expect(list).toHaveBeenCalledTimes(1);
    expect(list).toHaveBeenCalledWith(expect.objectContaining({ search: 'Mariana' }));
    expect(harness.routeNativeElement?.querySelector<HTMLInputElement>('input[type="search"], input')?.value).toBe('Mariana');
  });
});
