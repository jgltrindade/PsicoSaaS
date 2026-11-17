import {
  addDays,
  addMonths,
  dateKeyOf,
  formatDateKey,
  minutesOfDay,
  monthGridDays,
  offsetMinutes,
  startOfWeek,
  timeOf,
  toOffsetIso,
  zonedToUtc,
} from './sao-paulo-time';

describe('sao-paulo-time', () => {
  it('converte horário local de São Paulo para UTC (UTC-3, sem horário de verão)', () => {
    expect(zonedToUtc('2030-01-07', '09:00').toISOString()).toBe('2030-01-07T12:00:00.000Z');
    expect(zonedToUtc('2026-11-16', '23:30').toISOString()).toBe('2026-11-17T02:30:00.000Z');
    expect(offsetMinutes(new Date('2030-01-07T12:00:00Z'))).toBe(-180);
  });

  it('monta ISO com deslocamento explícito para a API', () => {
    expect(toOffsetIso('2030-01-07', '14:05')).toBe('2030-01-07T14:05:00-03:00');
  });

  it('exibe instantes UTC no fuso de São Paulo, inclusive na virada do dia', () => {
    expect(timeOf('2030-01-07T12:00:00Z')).toBe('09:00');
    expect(dateKeyOf('2030-01-08T02:30:00Z')).toBe('2030-01-07');
    expect(minutesOfDay('2030-01-07T12:50:00Z')).toBe(9 * 60 + 50);
  });

  it('respeita o horário de verão histórico (2018: UTC-2)', () => {
    expect(zonedToUtc('2018-12-10', '10:00').toISOString()).toBe('2018-12-10T12:00:00.000Z');
    expect(toOffsetIso('2018-12-10', '10:00')).toBe('2018-12-10T10:00:00-02:00');
  });

  it('faz aritmética de datas de calendário sem depender do fuso do navegador', () => {
    expect(addDays('2030-01-31', 1)).toBe('2030-02-01');
    expect(addDays('2030-03-01', -1)).toBe('2030-02-28');
    expect(addMonths('2030-01-31', 1)).toBe('2030-02-01');
    expect(startOfWeek('2030-01-09')).toBe('2030-01-07');
    expect(startOfWeek('2030-01-13')).toBe('2030-01-07');
  });

  it('gera a grade do mês com 6 semanas iniciando na segunda-feira', () => {
    const days = monthGridDays('2030-01-15');
    expect(days).toHaveLength(42);
    expect(days[0]).toBe('2029-12-31');
    expect(days).toContain('2030-01-31');
  });

  it('formata datas em pt-BR sem deslocamento', () => {
    expect(formatDateKey('2030-01-07', { day: '2-digit', month: '2-digit', year: 'numeric' })).toBe('07/01/2030');
  });
});
