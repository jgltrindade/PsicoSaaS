import { TestBed } from '@angular/core/testing';
import { provideRouter } from '@angular/router';

import { PatientListItem } from '../patients.models';
import { PatientCardComponent, avatarTone, initialsOf } from './patient-card.component';
import { NOW, patientItem } from './patient-list-test-data';

describe('PatientCardComponent', () => {
  interface Permissions {
    canSchedule?: boolean;
    canManageAssignments?: boolean;
    canEdit?: boolean;
  }

  async function render(item: PatientListItem, permissions: Permissions = {}) {
    await TestBed.configureTestingModule({
      imports: [PatientCardComponent],
      providers: [provideRouter([])],
    }).compileComponents();
    const fixture = TestBed.createComponent(PatientCardComponent);
    fixture.componentRef.setInput('patient', item);
    fixture.componentRef.setInput('now', NOW);
    fixture.componentRef.setInput('canSchedule', permissions.canSchedule ?? false);
    fixture.componentRef.setInput('canManageAssignments', permissions.canManageAssignments ?? false);
    fixture.componentRef.setInput('canEdit', permissions.canEdit ?? false);
    fixture.detectChanges();
    await fixture.whenStable();
    return { fixture, element: fixture.nativeElement as HTMLElement };
  }

  it('gera iniciais do primeiro e do último nome e cor estável por pessoa', () => {
    expect(initialsOf('Mariana de Souza Alves')).toBe('MA');
    expect(initialsOf('  joão  ')).toBe('J');
    expect(initialsOf('')).toBe('?');
    expect(avatarTone('Ana Ribeiro')).toBe(avatarTone('Ana Ribeiro'));
    expect([0, 1, 2]).toContain(avatarTone('Bruno Costa'));
  });

  it('mostra quem é, a próxima consulta em destaque, etiquetas e "Abrir"', async () => {
    const { element } = await render(patientItem({ isNew: true, balance: { overdue: 180, upcoming: 0 } }), { canSchedule: true });

    expect(element.querySelector('h3')?.textContent).toContain('Mariana Alves');
    expect(element.textContent).toContain('Ana Ribeiro · (11) 98765-0001');
    expect(element.querySelector('[data-testid="card-status"]')?.textContent).toContain('qui, 10/12 · 14:00');
    expect(element.querySelector('[data-testid="card-status"]')?.textContent).toContain('Sessão 12');
    expect(element.textContent).toContain('Semanal');
    expect(element.textContent).toContain('Novo');
    expect(element.textContent).toContain('R$\u00a0180,00 vencido');
    expect(element.querySelector('a[aria-label="Abrir Mariana Alves"]')?.getAttribute('href')).toBe('/pacientes/p-1');
    expect(element.querySelector('[data-testid="card-whatsapp"]')?.getAttribute('href')).toBe('https://wa.me/5511987650001');
    expect(element.querySelector('[data-testid="card-whatsapp"]')?.getAttribute('rel')).toBe('noopener noreferrer');
    expect(element.querySelector('[data-testid="patient-card"]')?.getAttribute('aria-labelledby')).toBe('patient-card-p-1');
  });

  it('"Agendar" emite o paciente; sem permissão de agenda, o botão não aparece', async () => {
    const item = patientItem({ followUp: 'NoReturn', nextAppointment: null });
    const { fixture, element } = await render(item, { canSchedule: true });
    const emitted: PatientListItem[] = [];
    fixture.componentInstance.schedule.subscribe((p) => emitted.push(p));

    element.querySelector<HTMLButtonElement>('[data-testid="card-schedule"]')!.click();
    expect(emitted).toEqual([item]);
    expect(element.querySelector('[data-testid="card-status"]')?.textContent).toContain('Sem retorno marcado');

    TestBed.resetTestingModule();
    const readOnly = await render(item);
    expect(readOnly.element.querySelector('[data-testid="card-schedule"]')).toBeNull();
  });

  it('sem psicólogo: borda tracejada e "Vincular psicólogo" para quem gerencia vínculos', async () => {
    const item = patientItem({ followUp: 'NoProfessional', professionals: [], nextAppointment: null, lastCompletedAtUtc: null });
    const { element } = await render(item, { canSchedule: true, canManageAssignments: true });

    expect(element.querySelector('.card--dashed')).not.toBeNull();
    expect(element.textContent).toContain('Sem psicólogo vinculado');
    expect(element.querySelector('[data-testid="card-assign"]')?.getAttribute('href')).toBe('/pacientes/p-1');
    expect(element.querySelector('[data-testid="card-schedule"]')).toBeNull();
  });

  it('inativo: oferece "Editar dados" a quem pode editar e não mostra WhatsApp', async () => {
    const item = patientItem({ status: 'Inactive', followUp: 'Inactive', nextAppointment: null, rhythm: null });
    const { element } = await render(item, { canSchedule: true, canEdit: true });

    expect(element.querySelector('[data-testid="card-status"]')?.textContent).toContain('Inativo');
    expect(element.querySelector('[data-testid="card-edit"]')?.getAttribute('href')).toBe('/pacientes/p-1/editar');
    expect(element.querySelector('[data-testid="card-whatsapp"]')).toBeNull();
  });

  it('saldo em dia não vira etiqueta', async () => {
    const { element } = await render(patientItem({ balance: { overdue: 0, upcoming: 0 } }));
    expect(element.textContent).not.toContain('Em dia');
  });
});
