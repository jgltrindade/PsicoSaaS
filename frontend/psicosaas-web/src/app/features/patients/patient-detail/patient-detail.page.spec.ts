import { ComponentFixture, TestBed } from '@angular/core/testing';
import { provideRouter } from '@angular/router';
import { of } from 'rxjs';

import { OrganizationRole } from '../../../core/auth/auth.models';
import { AuthService } from '../../../core/auth/auth.service';
import { PT_BR_TEST_PROVIDERS } from '../../../shared/testing/pt-br-locale';
import { AppointmentsService } from '../../agenda/appointments.service';
import { ClinicalService } from '../../clinical/clinical.service';
import { FinanceService } from '../../finance/finance.service';
import { MindMapService } from '../../mind-map/mind-map.service';
import { PatientDetail } from '../patients.models';
import { PatientsService } from '../patients.service';
import { PatientDetailPage } from './patient-detail.page';

function patient(canAccessClinical: boolean): PatientDetail {
  return {
    id: 'p-1',
    fullName: 'Mariana de Souza Alves',
    birthDate: '1991-03-14',
    phone: '11987650001',
    email: 'mariana@exemplo.test',
    cpf: null,
    emergencyContactName: 'Carlos Alves',
    emergencyContactPhone: '11998765432',
    administrativeNotes: 'Prefere segundas pela manhã.',
    status: 'Active',
    createdAtUtc: '2026-03-01T12:00:00Z',
    updatedAtUtc: '2026-03-01T12:00:00Z',
    professionals: [{ userId: 'u-ana', fullName: 'Ana Ribeiro' }],
    permissions: { canEdit: true, canManageAssignments: false, canAccessClinical },
  };
}

describe('PatientDetailPage', () => {
  const mindMapApi = { get: vi.fn(), save: vi.fn(), material: vi.fn(), uploadImage: vi.fn(), downloadImage: vi.fn() };
  const clinical = { listForPatient: vi.fn(), get: vi.fn(), downloadAudio: vi.fn() };
  let fixture: ComponentFixture<PatientDetailPage>;
  let element: HTMLElement;

  async function render(roles: OrganizationRole[], canAccessClinical: boolean): Promise<void> {
    Object.values(mindMapApi).forEach((fn) => fn.mockReset());
    Object.values(clinical).forEach((fn) => fn.mockReset());
    mindMapApi.get.mockReturnValue(of({ version: 0, nodes: [], edges: [], updatedAtUtc: null, updatedByName: null }));
    mindMapApi.material.mockReturnValue(of({ records: [], audios: [{ id: 'a-1' }, { id: 'a-2' }], images: [] }));
    clinical.listForPatient.mockReturnValue(
      of([
        { id: 'r-2', appointmentId: 'ap-2', appointmentStartsAtUtc: '2026-11-29T12:00:00Z', authorUserId: 'u-ana', authorName: 'Ana Ribeiro', status: 'Finalized', createdAtUtc: '2026-11-29T13:00:00Z', finalizedAtUtc: null, addendaCount: 1 },
        { id: 'r-1', appointmentId: 'ap-1', appointmentStartsAtUtc: '2026-11-22T12:00:00Z', authorUserId: 'u-ana', authorName: 'Ana Ribeiro', status: 'Draft', createdAtUtc: '2026-11-22T13:00:00Z', finalizedAtUtc: null, addendaCount: 0 },
      ]),
    );
    clinical.get.mockReturnValue(of({ content: 'Paciente relata melhora na rotina de sono e retomada de caminhadas.' }));

    await TestBed.configureTestingModule({
      imports: [PatientDetailPage],
      providers: [
        provideRouter([]),
        ...PT_BR_TEST_PROVIDERS,
        { provide: PatientsService, useValue: { get: () => of(patient(canAccessClinical)), professionals: () => of([]) } },
        { provide: AppointmentsService, useValue: { listForPatient: () => of({ items: [], page: 1, pageSize: 5, totalCount: 0 }) } },
        { provide: FinanceService, useValue: { listCharges: () => of({ items: [], page: 1, pageSize: 5, totalCount: 0 }) } },
        { provide: ClinicalService, useValue: clinical },
        { provide: MindMapService, useValue: mindMapApi },
        { provide: AuthService, useValue: { hasAnyRole: (...r: OrganizationRole[]) => r.some((role) => roles.includes(role)), session: () => null } },
      ],
    }).compileComponents();

    fixture = TestBed.createComponent(PatientDetailPage);
    fixture.componentRef.setInput('id', 'p-1');
    fixture.detectChanges();
    await fixture.whenStable();
    fixture.detectChanges();
    element = fixture.nativeElement as HTMLElement;
  }

  const tabLabels = () => Array.from(element.querySelectorAll('[role="tab"]')).map((tab) => tab.textContent?.trim());

  it('junta dados pessoais e contato num único cartão', async () => {
    await render(['Receptionist'], false);

    const card = element.querySelector('[data-testid="patient-card"]')!;
    expect(card.querySelector('h1')?.textContent).toContain('Mariana de Souza Alves');
    expect(card.textContent).toContain('(11) 98765-0001');
    expect(card.textContent).toContain('mariana@exemplo.test');
    expect(card.textContent).toContain('Carlos Alves · (11) 99876-5432');
    expect(card.textContent).toContain('Ana Ribeiro');
    expect(card.querySelector('[aria-hidden="true"]')?.textContent).toBe('MA');
  });

  it('para o psicólogo vinculado, destaca o prontuário e abre no mapa mental', async () => {
    await render(['Psychologist'], true);

    const band = element.querySelector('[data-testid="clinical-card"]')!;
    expect(band.textContent).toContain('Sigiloso');
    expect(element.querySelector('[data-testid="latest-record"]')?.textContent).toContain('retomada de caminhadas');
    expect(band.textContent).toMatch(/2\s*registros/);
    expect(band.textContent).toMatch(/1\s*rascunhos/);
    expect(band.textContent).toMatch(/2\s*áudios/);
    expect(clinical.get).toHaveBeenCalledWith('r-2');
    expect(tabLabels()[0]).toBe('Mapa mental');
    expect(element.querySelector('app-mind-map-canvas')).not.toBeNull();
    expect(mindMapApi.get).toHaveBeenCalledWith('p-1');
  });

  it('para quem não tem acesso clínico, não há prontuário nem mapa', async () => {
    await render(['Receptionist'], false);

    expect(element.querySelector('[data-testid="clinical-card"]')).toBeNull();
    expect(tabLabels()).toEqual(['Consultas · 0', 'Observações']);
    expect(clinical.listForPatient).not.toHaveBeenCalled();
    expect(mindMapApi.get).not.toHaveBeenCalled();
  });

  it('mostra a aba Financeiro só para papéis do financeiro', async () => {
    await render(['Financial'], false);
    expect(tabLabels()).toEqual(['Consultas · 0', 'Financeiro', 'Observações']);
  });

  it('"Ampliar" abre o mapa em tela cheia com o prontuário ao lado', async () => {
    await render(['Psychologist'], true);

    element.querySelector<HTMLButtonElement>('[data-testid="mm-expand"]')!.click();
    fixture.detectChanges();
    await fixture.whenStable();

    const expanded = document.querySelector('app-mind-map-expanded');
    expect(expanded).not.toBeNull();
    expect(expanded?.textContent).toContain('Prontuário');
    expect(expanded?.querySelector('app-mind-map-canvas')).not.toBeNull();
    document.querySelector<HTMLButtonElement>('[data-testid="mm-close"]')!.click();
  });
});
