import { TestBed } from '@angular/core/testing';
import { provideRouter } from '@angular/router';

import { PatientListItem } from '../patients.models';
import { PatientCardComponent, avatarTone, initialsOf } from './patient-card.component';

describe('PatientCardComponent', () => {
  const patient: PatientListItem = {
    id: 'p-1',
    fullName: 'Mariana de Souza Alves',
    phone: '11987650001',
    email: 'mariana@exemplo.test',
    status: 'Inactive',
    professionals: [
      { userId: 'u-1', fullName: 'Ana Ribeiro' },
      { userId: 'u-2', fullName: 'Bruno Costa' },
    ],
  };

  async function render(item: PatientListItem, canEdit: boolean) {
    await TestBed.configureTestingModule({
      imports: [PatientCardComponent],
      providers: [provideRouter([])],
    }).compileComponents();
    const fixture = TestBed.createComponent(PatientCardComponent);
    fixture.componentRef.setInput('patient', item);
    fixture.componentRef.setInput('canEdit', canEdit);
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

  it('mostra identificação, situação, contato e psicólogos vinculados', async () => {
    const { element } = await render(patient, true);

    expect(element.querySelector('h2')?.textContent).toContain('Mariana de Souza Alves');
    expect(element.querySelector('h2 a')?.getAttribute('href')).toBe('/pacientes/p-1');
    expect(element.textContent).toContain('Inativo');
    expect(element.textContent).toContain('(11) 98765-0001');
    expect(element.querySelector('[data-testid="card-call"]')?.getAttribute('href')).toBe('tel:+5511987650001');
    expect(element.querySelector('[data-testid="card-email"]')?.getAttribute('href')).toBe('mailto:mariana@exemplo.test');
    expect(element.querySelectorAll('.person').length).toBe(2);
    expect(element.textContent).toContain('Bruno Costa');
    expect(element.querySelector('[data-testid="patient-card"]')?.getAttribute('aria-labelledby')).toBe('patient-card-p-1');
  });

  it('sem e-mail ou vínculo, omite o botão de e-mail e avisa que não há psicólogo', async () => {
    const { element } = await render({ ...patient, email: null, professionals: [] }, false);

    expect(element.querySelector('[data-testid="card-email"]')).toBeNull();
    expect(element.textContent).toContain('Nenhum psicólogo vinculado');
  });

  it('o menu de ações só oferece edição a quem pode editar', async () => {
    const editable = await render(patient, true);
    editable.element.querySelector<HTMLButtonElement>('button[aria-label="Ações para Mariana de Souza Alves"]')!.click();
    editable.fixture.detectChanges();
    expect(document.querySelector('[data-testid="card-edit"]')).not.toBeNull();
    document.body.querySelectorAll('.cdk-overlay-container').forEach((overlay) => (overlay.innerHTML = ''));

    TestBed.resetTestingModule();
    const readOnly = await render(patient, false);
    readOnly.element.querySelector<HTMLButtonElement>('button[aria-label="Ações para Mariana de Souza Alves"]')!.click();
    readOnly.fixture.detectChanges();
    expect(document.querySelector('[data-testid="card-edit"]')).toBeNull();
    expect(document.body.textContent).toContain('Abrir ficha');
  });
});
