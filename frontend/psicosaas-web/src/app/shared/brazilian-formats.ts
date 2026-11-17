import { AbstractControl, ValidationErrors, ValidatorFn } from '@angular/forms';

/** Mesmas regras de normalização do backend (BrazilianFormats.cs). */
export function digitsOnly(value: string | null | undefined): string {
  return (value ?? '').replace(/\D/g, '');
}

export function normalizePhone(value: string | null | undefined): string | null {
  let digits = digitsOnly(value);
  if (digits.startsWith('55') && (digits.length === 12 || digits.length === 13)) {
    digits = digits.slice(2);
  }
  return (digits.length === 10 || digits.length === 11) && digits[0] !== '0' ? digits : null;
}

export function isValidCpf(value: string | null | undefined): boolean {
  const cpf = digitsOnly(value);
  if (cpf.length !== 11 || /^(\d)\1{10}$/.test(cpf)) {
    return false;
  }

  const checkDigit = (length: number): number => {
    let sum = 0;
    for (let i = 0; i < length; i++) {
      sum += Number(cpf[i]) * (length + 1 - i);
    }
    const remainder = sum % 11;
    return remainder < 2 ? 0 : 11 - remainder;
  };

  return checkDigit(9) === Number(cpf[9]) && checkDigit(10) === Number(cpf[10]);
}

/** Valida telefone brasileiro com DDD; vazio é aceito (use Validators.required se obrigatório). */
export const brazilianPhoneValidator: ValidatorFn = (control: AbstractControl): ValidationErrors | null => {
  const value = control.value as string | null;
  return !value || normalizePhone(value) ? null : { phone: true };
};

/** Valida CPF pelos dígitos verificadores; vazio é aceito. */
export const cpfValidator: ValidatorFn = (control: AbstractControl): ValidationErrors | null => {
  const value = control.value as string | null;
  return !value || isValidCpf(value) ? null : { cpf: true };
};

/** (11) 98765-4321 ou (11) 3456-7890. */
export function formatPhone(value: string | null | undefined): string {
  const digits = digitsOnly(value);
  if (digits.length === 11) {
    return `(${digits.slice(0, 2)}) ${digits.slice(2, 7)}-${digits.slice(7)}`;
  }
  if (digits.length === 10) {
    return `(${digits.slice(0, 2)}) ${digits.slice(2, 6)}-${digits.slice(6)}`;
  }
  return value ?? '';
}

/** 529.982.247-25 */
export function formatCpf(value: string | null | undefined): string {
  const digits = digitsOnly(value);
  return digits.length === 11
    ? `${digits.slice(0, 3)}.${digits.slice(3, 6)}.${digits.slice(6, 9)}-${digits.slice(9)}`
    : (value ?? '');
}

/**
 * Formata data sem horário (yyyy-MM-dd) como dd/MM/yyyy sem passar por Date, evitando o
 * deslocamento de um dia que ocorre ao interpretar a data como UTC no fuso de São Paulo.
 */
export function formatDateOnly(value: string | null | undefined): string {
  const match = /^(\d{4})-(\d{2})-(\d{2})$/.exec(value ?? '');
  return match ? `${match[3]}/${match[2]}/${match[1]}` : '';
}

/** Idade completa em anos na data informada (padrão: hoje). */
export function ageFromDateOnly(value: string | null | undefined, today = new Date()): number | null {
  const match = /^(\d{4})-(\d{2})-(\d{2})$/.exec(value ?? '');
  if (!match) {
    return null;
  }
  const [year, month, day] = [Number(match[1]), Number(match[2]), Number(match[3])];
  let age = today.getFullYear() - year;
  if (today.getMonth() + 1 < month || (today.getMonth() + 1 === month && today.getDate() < day)) {
    age--;
  }
  return age;
}

/** Data local de hoje no formato yyyy-MM-dd (para o atributo max de input type=date). */
export function todayDateOnly(today = new Date()): string {
  const pad = (n: number) => String(n).padStart(2, '0');
  return `${today.getFullYear()}-${pad(today.getMonth() + 1)}-${pad(today.getDate())}`;
}
