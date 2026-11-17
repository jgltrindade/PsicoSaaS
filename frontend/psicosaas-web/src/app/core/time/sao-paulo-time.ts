/**
 * Datas e horários no fuso America/Sao_Paulo, independentemente do fuso do navegador.
 *
 * Convenções:
 * - "dateKey" é uma data de calendário local no formato yyyy-MM-dd (sem horário).
 * - Instantes vindos da API são ISO UTC; para exibir, convertemos para o fuso de São Paulo.
 * - Para enviar à API, montamos ISO com o deslocamento correto (ex.: 2026-11-20T14:00:00-03:00).
 * O deslocamento é calculado via Intl, então continua correto se as regras de fuso mudarem.
 */
export const SAO_PAULO_TIME_ZONE = 'America/Sao_Paulo';

interface ZonedParts {
  year: number;
  month: number;
  day: number;
  hour: number;
  minute: number;
  second: number;
}

const partsFormatter = new Intl.DateTimeFormat('en-US', {
  timeZone: SAO_PAULO_TIME_ZONE,
  hourCycle: 'h23',
  year: 'numeric',
  month: '2-digit',
  day: '2-digit',
  hour: '2-digit',
  minute: '2-digit',
  second: '2-digit',
});

function zonedParts(instant: Date): ZonedParts {
  const values: Record<string, number> = {};
  for (const part of partsFormatter.formatToParts(instant)) {
    if (part.type !== 'literal') {
      values[part.type] = Number(part.value);
    }
  }
  return {
    year: values['year'],
    month: values['month'],
    day: values['day'],
    hour: values['hour'],
    minute: values['minute'],
    second: values['second'],
  };
}

const pad = (value: number) => String(value).padStart(2, '0');

function toDate(value: Date | string): Date {
  return typeof value === 'string' ? new Date(value) : value;
}

function parseKey(dateKey: string): [number, number, number] {
  const [year, month, day] = dateKey.split('-').map(Number);
  return [year, month, day];
}

/** Deslocamento (minutos) de São Paulo em relação a UTC no instante informado (ex.: -180). */
export function offsetMinutes(instant: Date): number {
  const p = zonedParts(instant);
  const asUtc = Date.UTC(p.year, p.month - 1, p.day, p.hour, p.minute, p.second);
  return Math.round((asUtc - Math.floor(instant.getTime() / 1000) * 1000) / 60000);
}

/** Instante UTC correspondente a data/hora locais de São Paulo. */
export function zonedToUtc(dateKey: string, time: string): Date {
  const [year, month, day] = parseKey(dateKey);
  const [hour, minute] = time.split(':').map(Number);
  const guess = Date.UTC(year, month - 1, day, hour, minute);
  const firstOffset = offsetMinutes(new Date(guess));
  let result = guess - firstOffset * 60000;
  const secondOffset = offsetMinutes(new Date(result));
  if (secondOffset !== firstOffset) {
    result = guess - secondOffset * 60000;
  }
  return new Date(result);
}

/** ISO com deslocamento explícito, para envio à API. */
export function toOffsetIso(dateKey: string, time: string): string {
  const offset = offsetMinutes(zonedToUtc(dateKey, time));
  const sign = offset <= 0 ? '-' : '+';
  const abs = Math.abs(offset);
  return `${dateKey}T${time}:00${sign}${pad(Math.floor(abs / 60))}:${pad(abs % 60)}`;
}

/** Data local (yyyy-MM-dd) em São Paulo. */
export function dateKeyOf(value: Date | string): string {
  const p = zonedParts(toDate(value));
  return `${p.year}-${pad(p.month)}-${pad(p.day)}`;
}

/** Horário local (HH:mm) em São Paulo. */
export function timeOf(value: Date | string): string {
  const p = zonedParts(toDate(value));
  return `${pad(p.hour)}:${pad(p.minute)}`;
}

/** Minutos desde 00:00 em São Paulo. */
export function minutesOfDay(value: Date | string): number {
  const p = zonedParts(toDate(value));
  return p.hour * 60 + p.minute;
}

export function todayKey(now = new Date()): string {
  return dateKeyOf(now);
}

export function addDays(dateKey: string, days: number): string {
  const [year, month, day] = parseKey(dateKey);
  const date = new Date(Date.UTC(year, month - 1, day + days));
  return `${date.getUTCFullYear()}-${pad(date.getUTCMonth() + 1)}-${pad(date.getUTCDate())}`;
}

export function addMonths(dateKey: string, months: number): string {
  const [year, month] = parseKey(dateKey);
  const date = new Date(Date.UTC(year, month - 1 + months, 1));
  return `${date.getUTCFullYear()}-${pad(date.getUTCMonth() + 1)}-01`;
}

/** 0 = domingo ... 6 = sábado. */
export function weekdayOf(dateKey: string): number {
  const [year, month, day] = parseKey(dateKey);
  return new Date(Date.UTC(year, month - 1, day)).getUTCDay();
}

/** Segunda-feira da semana da data. */
export function startOfWeek(dateKey: string): string {
  return addDays(dateKey, -((weekdayOf(dateKey) + 6) % 7));
}

export function startOfMonth(dateKey: string): string {
  return `${dateKey.slice(0, 7)}-01`;
}

export function isSameMonth(a: string, b: string): boolean {
  return a.slice(0, 7) === b.slice(0, 7);
}

/** 42 dias (6 semanas, iniciando na segunda) que cobrem o mês da data. */
export function monthGridDays(dateKey: string): string[] {
  const first = startOfWeek(startOfMonth(dateKey));
  return Array.from({ length: 42 }, (_, i) => addDays(first, i));
}

/** Formata a data de calendário em pt-BR sem deslocamento de fuso. */
export function formatDateKey(dateKey: string, options: Intl.DateTimeFormatOptions): string {
  const [year, month, day] = parseKey(dateKey);
  return new Intl.DateTimeFormat('pt-BR', { ...options, timeZone: 'UTC' }).format(new Date(Date.UTC(year, month - 1, day)));
}

/** Data e hora (dd/mm/aaaa hh:mm) de um instante UTC, no fuso de São Paulo. */
export function formatDateTime(instant: string | Date): string {
  return new Intl.DateTimeFormat('pt-BR', {
    timeZone: SAO_PAULO_TIME_ZONE,
    day: '2-digit',
    month: '2-digit',
    year: 'numeric',
    hour: '2-digit',
    minute: '2-digit',
  }).format(typeof instant === 'string' ? new Date(instant) : instant);
}
