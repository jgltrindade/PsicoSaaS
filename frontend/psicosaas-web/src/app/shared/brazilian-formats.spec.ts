import { FormControl } from '@angular/forms';

import {
  ageFromDateOnly,
  brazilianPhoneValidator,
  cpfValidator,
  formatCpf,
  formatDateOnly,
  formatPhone,
  isValidCpf,
  normalizePhone,
} from './brazilian-formats';

describe('brazilian formats', () => {
  it('valida CPF pelos dígitos verificadores (mesma regra do backend)', () => {
    expect(isValidCpf('529.982.247-25')).toBe(true);
    expect(isValidCpf('11144477735')).toBe(true);
    expect(isValidCpf('529.982.247-26')).toBe(false);
    expect(isValidCpf('111.111.111-11')).toBe(false);
    expect(isValidCpf('123')).toBe(false);
  });

  it('normaliza telefone com ou sem código do país', () => {
    expect(normalizePhone('(11) 98765-4321')).toBe('11987654321');
    expect(normalizePhone('+55 11 98765-4321')).toBe('11987654321');
    expect(normalizePhone('21 3456-7890')).toBe('2134567890');
    expect(normalizePhone('98765-4321')).toBeNull();
    expect(normalizePhone('(01) 98765-4321')).toBeNull();
  });

  it('validators aceitam vazio e rejeitam formatos inválidos', () => {
    expect(cpfValidator(new FormControl(''))).toBeNull();
    expect(cpfValidator(new FormControl('111.111.111-11'))).toEqual({ cpf: true });
    expect(brazilianPhoneValidator(new FormControl(''))).toBeNull();
    expect(brazilianPhoneValidator(new FormControl('1234'))).toEqual({ phone: true });
  });

  it('formata telefone e CPF para exibição', () => {
    expect(formatPhone('11987654321')).toBe('(11) 98765-4321');
    expect(formatPhone('2134567890')).toBe('(21) 3456-7890');
    expect(formatCpf('52998224725')).toBe('529.982.247-25');
  });

  it('formata data sem horário sem deslocamento de fuso', () => {
    expect(formatDateOnly('1990-01-01')).toBe('01/01/1990');
    expect(formatDateOnly(null)).toBe('');
  });

  it('calcula idade considerando se o aniversário já passou', () => {
    const today = new Date(2026, 10, 16);
    expect(ageFromDateOnly('1990-11-16', today)).toBe(36);
    expect(ageFromDateOnly('1990-11-17', today)).toBe(35);
    expect(ageFromDateOnly(null, today)).toBeNull();
  });
});
