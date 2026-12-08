import { formatDateKey } from '../../core/time/sao-paulo-time';

const BRL = new Intl.NumberFormat('pt-BR', { style: 'currency', currency: 'BRL' });
const BRL_WHOLE = new Intl.NumberFormat('pt-BR', { style: 'currency', currency: 'BRL', maximumFractionDigits: 0 });

/** R$ 1.234,56 */
export function brl(value: number): string {
  return BRL.format(value);
}

/** R$ 1.235 (legendas compactas). */
export function brlWhole(value: number): string {
  return BRL_WHOLE.format(value);
}

/** Dias corridos de `from` até `to` (datas yyyy-MM-dd). */
export function daysBetween(from: string, to: string): number {
  return Math.round((Date.UTC(...ymd(to)) - Date.UTC(...ymd(from))) / 86_400_000);
}

/** dd/mm */
export function dayMonth(dateKey: string): string {
  return `${dateKey.slice(8, 10)}/${dateKey.slice(5, 7)}`;
}

/** "jul", "ago"... */
export function shortMonth(dateKey: string): string {
  return formatDateKey(dateKey, { month: 'short' }).replace('.', '');
}

/** "1 cobrança", "3 cobranças". */
export function plural(count: number, singular: string, pluralForm: string): string {
  return `${count} ${count === 1 ? singular : pluralForm}`;
}

/** "há 1 dia", "há 12 dias" */
export function daysAgo(days: number): string {
  return `há ${plural(days, 'dia', 'dias')}`;
}

function ymd(dateKey: string): [number, number, number] {
  const [year, month, day] = dateKey.split('-').map(Number);
  return [year, month - 1, day];
}
