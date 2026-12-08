import { ComponentFixture, TestBed } from '@angular/core/testing';
import { MatDialog } from '@angular/material/dialog';
import { provideRouter } from '@angular/router';
import { RouterTestingHarness } from '@angular/router/testing';
import { of } from 'rxjs';

import { OrganizationRole } from '../../../core/auth/auth.models';
import { AuthService } from '../../../core/auth/auth.service';
import { AppointmentFormDialogComponent } from '../../agenda/appointment-form-dialog.component';
import { PatientListItem, PatientSummary } from '../patients.models';
import { PatientsService } from '../patients.service';
import { PATIENT_VIEW_KEY, PatientListPage } from './patient-list.page';
import { patientItem, patientSummary } from './patient-list-test-data';

describe('PatientListPage', () => {
  const list = vi.fn();
  const summary = vi.fn();
  const professionals = vi.fn();
  const open = vi.fn();

  function page(items: PatientListItem[]) {
    return of({ items, page: 1, pageSize: 20, totalCount: items.length });
  }

  function providers(roles: OrganizationRole[]) {
    return [
      { provide: PatientsService, useValue: { list, summary, professionals } },
      { provide: AuthService, useValue: { hasAnyRole: (...r: OrganizationRole[]) => r.some((role) => roles.includes(role)) } },
      { provide: MatDialog, useValue: { open } },
    ];
  }

  async function renderFixture(
    roles: OrganizationRole[],
    options: { items?: PatientListItem[]; summary?: PatientSummary } = {},
  ): Promise<ComponentFixture<PatientListPage>> {
    list.mockReturnValue(page(options.items ?? [patientItem()]));
    summary.mockReturnValue(of(options.summary ?? patientSummary()));

    await TestBed.configureTestingModule({
      imports: [PatientListPage],
      providers: [provideRouter([]), ...providers(roles)],
    }).compileComponents();

    const fixture = TestBed.createComponent(PatientListPage);
    fixture.detectChanges();
    await fixture.whenStable();
    fixture.detectChanges();
    return fixture;
  }

  async function render(roles: OrganizationRole[], options: { items?: PatientListItem[]; summary?: PatientSummary } = {}) {
    return (await renderFixture(roles, options)).nativeElement as HTMLElement;
  }

  async function click(fixture: ComponentFixture<PatientListPage>, selector: string) {
    (fixture.nativeElement as HTMLElement).querySelector<HTMLElement>(selector)!.click();
    fixture.detectChanges();
    await fixture.whenStable();
    fixture.detectChanges();
  }

  beforeEach(() => {
    list.mockReset();
    summary.mockReset();
    professionals.mockReset().mockReturnValue(of([{ userId: 'u-1', fullName: 'Ana Ribeiro' }]));
    open.mockReset();
    localStorage.removeItem(PATIENT_VIEW_KEY);
  });

  afterEach(() => localStorage.removeItem(PATIENT_VIEW_KEY));

  it('lista pacientes com psicólogo, última e próxima consulta e "Abrir"; começa nos ativos', async () => {
    const element = await render(['Receptionist']);

    expect(element.textContent).toContain('Mariana Alves');
    expect(element.textContent).toContain('(11) 98765-0001');
    expect(element.textContent).toContain('Ana Ribeiro');
    expect(element.querySelector('[data-testid="next-cell"]')?.textContent).toContain('· 14:00');
    expect(element.querySelector('a[aria-label="Abrir Mariana Alves"]')?.getAttribute('href')).toBe('/pacientes/p-1');
    expect(list).toHaveBeenCalledWith(expect.objectContaining({ page: 1, pageSize: 20, status: 'Active', sort: 'Name' }));
    expect(summary).toHaveBeenCalledWith(null);
  });

  it('quadros e botões rápidos aplicam o mesmo filtro; clicar de novo volta para todos', async () => {
    const fixture = await renderFixture(['Receptionist']);
    const element = fixture.nativeElement as HTMLElement;
    expect(element.querySelector('[data-testid="tile-active"]')?.getAttribute('aria-pressed')).toBe('true');
    expect(element.querySelector('[data-testid="chip-active"]')?.getAttribute('aria-pressed')).toBe('true');

    await click(fixture, '[data-testid="tile-noReturn"]');
    expect(list).toHaveBeenLastCalledWith(expect.objectContaining({ filter: 'NoReturn', page: 1 }));
    expect(list.mock.lastCall![0].status).toBeUndefined();
    expect(element.querySelector('[data-testid="chip-noReturn"]')?.getAttribute('aria-pressed')).toBe('true');
    expect(element.querySelector('[data-testid="chip-active"]')?.getAttribute('aria-pressed')).toBe('false');

    await click(fixture, '[data-testid="chip-noReturn"]');
    expect(list.mock.lastCall![0].filter).toBeUndefined();
    expect(list.mock.lastCall![0].status).toBeUndefined();
    expect(element.querySelector('[aria-pressed="true"]')).toBeNull();

    await click(fixture, '[data-testid="chip-inactive"]');
    expect(list).toHaveBeenLastCalledWith(expect.objectContaining({ status: 'Inactive' }));

    await click(fixture, '[data-testid="chip-today"]');
    expect(list).toHaveBeenLastCalledWith(expect.objectContaining({ filter: 'Today' }));
  });

  it('mostra as contagens do resumo nos quadros e nos botões', async () => {
    const element = await render(['Receptionist']);
    const tiles = element.querySelector('[data-testid="summary-tiles"]')!.textContent!;

    expect(tiles).toContain('Ativos');
    expect(tiles).toContain('8 inativos');
    expect(tiles).toContain('3 hoje');
    expect(tiles).toContain('2 há mais de 30 dias');
    expect(tiles).toContain('1 sem psicólogo');
    expect(element.querySelector('[data-testid="chip-next7"]')?.textContent).toContain('14');
    expect(element.textContent).toContain('40 cadastrados · 32 ativos');
  });

  it('cobrança vencida e coluna Financeiro só para papéis financeiros', async () => {
    const element = await render(['Financial'], {
      items: [patientItem({ balance: { overdue: 180, upcoming: 0 } })],
      summary: patientSummary({ overdue: 2, overdueAmount: 540 }),
    });

    expect(element.querySelector('[data-testid="tile-overdue"]')?.textContent).toContain('R$\u00a0540,00 no total');
    expect(element.querySelector('[data-testid="chip-overdue"]')).not.toBeNull();
    expect(element.querySelector('th')?.parentElement?.textContent).toContain('Financeiro');
    expect(element.textContent).toContain('R$\u00a0180,00 vencido');

    TestBed.resetTestingModule();
    const reception = await render(['Receptionist']);
    expect(reception.querySelector('[data-testid="tile-overdue"]')).toBeNull();
    expect(reception.querySelector('[data-testid="chip-overdue"]')).toBeNull();
    expect(reception.querySelector('th')?.parentElement?.textContent).not.toContain('Financeiro');
  });

  it('filtra por psicólogo ou por "sem psicólogo", atualizando o resumo', async () => {
    const fixture = await renderFixture(['Receptionist']);

    await click(fixture, '[data-testid="professional-filter"] .mat-mdc-select-trigger');
    document.querySelectorAll<HTMLElement>('mat-option').forEach((option) => {
      if (option.textContent?.includes('Ana Ribeiro')) {
        option.click();
      }
    });
    fixture.detectChanges();
    expect(list).toHaveBeenLastCalledWith(expect.objectContaining({ professionalUserId: 'u-1', unassigned: false }));
    expect(summary).toHaveBeenLastCalledWith('u-1');

    await click(fixture, '[data-testid="professional-filter"] .mat-mdc-select-trigger');
    document.querySelectorAll<HTMLElement>('mat-option').forEach((option) => {
      if (option.textContent?.includes('Sem psicólogo')) {
        option.click();
      }
    });
    fixture.detectChanges();
    expect(list).toHaveBeenLastCalledWith(expect.objectContaining({ professionalUserId: null, unassigned: true }));
    expect(summary).toHaveBeenLastCalledWith(null);
  });

  it('psicólogo: aviso de vínculo, sem filtro de psicólogo e sem buscar a equipe', async () => {
    const element = await render(['Psychologist']);

    expect(element.textContent).toContain('Exibindo apenas pacientes vinculados a você.');
    expect(element.querySelector('[data-testid="professional-filter"]')).toBeNull();
    expect(professionals).not.toHaveBeenCalled();
    expect(element.textContent).toContain('vinculados a você');
  });

  it('alterna entre lista e cards sem nova requisição e lembra a escolha', async () => {
    const fixture = await renderFixture(['Receptionist']);
    const element = fixture.nativeElement as HTMLElement;
    expect(element.querySelector('table')).not.toBeNull();
    expect(element.querySelector('[data-testid="patient-cards"]')).toBeNull();

    await click(fixture, '[data-testid="view-cards"] button');

    const cards = element.querySelectorAll('[data-testid="patient-card"]');
    expect(cards.length).toBe(1);
    expect(cards[0].textContent).toContain('Mariana Alves');
    expect(cards[0].textContent).toContain('(11) 98765-0001');
    expect(element.querySelector('table')).toBeNull();
    expect(element.querySelector('mat-paginator')).not.toBeNull();
    expect(list).toHaveBeenCalledTimes(1);
    expect(localStorage.getItem(PATIENT_VIEW_KEY)).toBe('cards');

    await click(fixture, '[data-testid="view-table"] button');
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

  it('"Agendar" no card abre a agenda com o paciente e recarrega ao salvar', async () => {
    localStorage.setItem(PATIENT_VIEW_KEY, 'cards');
    open.mockReturnValue({ afterClosed: () => of({ id: 'a-1' }) });
    const fixture = await renderFixture(['Receptionist']);

    await click(fixture, '[data-testid="card-schedule"]');

    expect(open).toHaveBeenCalledWith(AppointmentFormDialogComponent, {
      data: { patient: { id: 'p-1', fullName: 'Mariana Alves', professionals: [{ userId: 'u-1', fullName: 'Ana Ribeiro' }] } },
    });
    expect(list).toHaveBeenCalledTimes(2);
    expect(summary).toHaveBeenCalledTimes(2);
  });

  it('mostra "Novo paciente" para recepção e oculta para o financeiro', async () => {
    expect((await render(['Receptionist'])).querySelector('[data-testid="new-patient"]')).not.toBeNull();
    TestBed.resetTestingModule();
    expect((await render(['Financial'])).querySelector('[data-testid="new-patient"]')).toBeNull();
  });

  it('aplica a busca vinda da página inicial (?busca=) já na primeira carga', async () => {
    list.mockReturnValue(page([]));
    summary.mockReturnValue(of(patientSummary()));
    TestBed.configureTestingModule({
      providers: [provideRouter([{ path: 'pacientes', component: PatientListPage }]), ...providers([])],
    });

    const harness = await RouterTestingHarness.create();
    await harness.navigateByUrl('/pacientes?busca=Mariana', PatientListPage);

    expect(list).toHaveBeenCalledTimes(1);
    expect(list).toHaveBeenCalledWith(expect.objectContaining({ search: 'Mariana' }));
    expect(harness.routeNativeElement?.querySelector<HTMLInputElement>('input')?.value).toBe('Mariana');
  });
});
