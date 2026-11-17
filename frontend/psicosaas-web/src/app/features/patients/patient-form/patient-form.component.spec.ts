import { ComponentRef } from '@angular/core';
import { ComponentFixture, TestBed } from '@angular/core/testing';

import { PatientDetail, PatientFormValue } from '../patients.models';
import { PatientFormComponent } from './patient-form.component';

describe('PatientFormComponent', () => {
  let fixture: ComponentFixture<PatientFormComponent>;
  let ref: ComponentRef<PatientFormComponent>;
  let element: HTMLElement;
  let emitted: PatientFormValue[];

  beforeEach(async () => {
    await TestBed.configureTestingModule({ imports: [PatientFormComponent] }).compileComponents();
    fixture = TestBed.createComponent(PatientFormComponent);
    ref = fixture.componentRef;
    element = fixture.nativeElement as HTMLElement;
    emitted = [];
    fixture.componentInstance.submitted.subscribe((value) => emitted.push(value));
    fixture.detectChanges();
  });

  function type(selector: string, value: string): void {
    const input = element.querySelector<HTMLInputElement | HTMLTextAreaElement>(selector)!;
    input.value = value;
    input.dispatchEvent(new Event('input'));
  }

  async function submit(): Promise<void> {
    element.querySelector<HTMLButtonElement>('button[type="submit"]')!.click();
    await fixture.whenStable();
    fixture.detectChanges();
  }

  it('exige nome e telefone', async () => {
    await submit();

    expect(emitted).toHaveLength(0);
    expect(element.textContent).toContain('Informe o nome completo.');
    expect(element.textContent).toContain('Informe o telefone.');
  });

  it('bloqueia CPF e telefone inválidos', async () => {
    type('input[formControlName="fullName"]', 'Paciente Teste');
    type('input[formControlName="phone"]', '1234');
    type('input[formControlName="cpf"]', '111.111.111-11');
    await submit();

    expect(emitted).toHaveLength(0);
    expect(element.textContent).toContain('Informe um telefone válido com DDD.');
    expect(element.textContent).toContain('Informe um CPF válido.');
  });

  it('emite valores com campos opcionais vazios como null', async () => {
    type('input[formControlName="fullName"]', '  Paciente Teste  ');
    type('input[formControlName="phone"]', '(11) 98765-4321');
    await submit();

    expect(emitted).toHaveLength(1);
    expect(emitted[0]).toMatchObject({
      fullName: 'Paciente Teste',
      phone: '(11) 98765-4321',
      birthDate: null,
      email: null,
      cpf: null,
      status: 'Active',
    });
  });

  it('preenche os dados formatados na edição e mostra a situação', async () => {
    const patient: PatientDetail = {
      id: 'p-1',
      fullName: 'Paciente Existente',
      birthDate: '1990-04-12',
      phone: '11987654321',
      email: null,
      cpf: '52998224725',
      emergencyContactName: null,
      emergencyContactPhone: null,
      administrativeNotes: null,
      status: 'Inactive',
      createdAtUtc: '',
      updatedAtUtc: '',
      professionals: [],
      permissions: { canEdit: true, canManageAssignments: true, canAccessClinical: false },
    };
    ref.setInput('patient', patient);
    fixture.detectChanges();
    await fixture.whenStable();

    expect(element.querySelector<HTMLInputElement>('input[formControlName="phone"]')!.value).toBe('(11) 98765-4321');
    expect(element.querySelector<HTMLInputElement>('input[formControlName="cpf"]')!.value).toBe('529.982.247-25');
    expect(element.textContent).toContain('Situação');
  });

  it('mostra seleção de psicólogos apenas no cadastro quando a lista é informada', () => {
    expect(element.textContent).not.toContain('Psicólogos responsáveis');

    ref.setInput('professionals', [{ userId: 'psi-1', fullName: 'Psi Teste' }]);
    fixture.detectChanges();
    expect(element.textContent).toContain('Psicólogos responsáveis');
  });

  it('exibe aviso para não registrar conteúdo clínico nas observações', () => {
    expect(element.textContent).toContain('Não registre conteúdo clínico aqui.');
  });
});
