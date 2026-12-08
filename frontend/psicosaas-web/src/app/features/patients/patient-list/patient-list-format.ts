import { addDays, dateKeyOf, formatDateKey, timeOf, todayKey } from '../../../core/time/sao-paulo-time';
import { digitsOnly } from '../../../shared/brazilian-formats';
import { brl, daysBetween } from '../../finance/finance-format';
import { PatientBalance, PatientListItem, PatientRhythm } from '../patients.models';

/**
 * Textos da lista de pacientes (tabela e cards), derivados dos campos da API. Funções puras, com
 * "agora" explícito, para que a mesma regra valha nos testes e na tela. Datas no calendário de São Paulo.
 */

export const RHYTHM_LABELS: Readonly<Record<PatientRhythm, string>> = {
  Weekly: 'Semanal',
  Biweekly: 'Quinzenal',
  Monthly: 'Mensal',
};

/** "qui, 03/12" */
export function shortDate(utc: string): string {
  return formatDateKey(dateKeyOf(utc), { weekday: 'short', day: '2-digit', month: '2-digit' }).replace('.', '');
}

/** "Hoje · 15:00", "Amanhã · 09:00" ou "qui, 10/12 · 14:00". */
export function appointmentLabel(utc: string, now: Date): string {
  const key = dateKeyOf(utc);
  const today = todayKey(now);
  const day = key === today ? 'Hoje' : key === addDays(today, 1) ? 'Amanhã' : shortDate(utc);
  return `${day} · ${timeOf(utc)}`;
}

export type NextTone = 'today' | 'scheduled' | 'warning' | 'muted';

/** Coluna "Próxima consulta". */
export function nextCell(item: PatientListItem, now: Date): { text: string; tone: NextTone } {
  switch (item.followUp) {
    case 'Scheduled': {
      const startsAt = item.nextAppointment!.startsAtUtc;
      return { text: appointmentLabel(startsAt, now), tone: dateKeyOf(startsAt) === todayKey(now) ? 'today' : 'scheduled' };
    }
    case 'NoReturn':
      return { text: noReturnShort(item), tone: 'warning' };
    case 'NoProfessional':
      return { text: 'Nenhuma', tone: 'muted' };
    default:
      return { text: '—', tone: 'muted' };
  }
}

/** Coluna "Última consulta": data e, quando ajuda, uma nota (falta, desmarcação ou há quantos dias). */
export function lastCell(item: PatientListItem, now: Date): { text: string; note: string | null } {
  const text = item.lastCompletedAtUtc ? shortDate(item.lastCompletedAtUtc) : 'Nenhuma';
  if (item.followUp !== 'NoReturn') {
    return { text, note: null };
  }
  if (item.missedSinceLast) {
    const verb = item.missedSinceLast.status === 'NoShow' ? 'faltou em' : 'desmarcou';
    return { text, note: `${verb} ${dayMonth(item.missedSinceLast.startsAtUtc)}` };
  }
  return { text, note: item.lastCompletedAtUtc ? daysSince(item.lastCompletedAtUtc, now) : null };
}

/** Coluna "Financeiro" (null quando a API não envia saldo para o papel). */
export function financeCell(balance: PatientBalance | null): { text: string; overdue: boolean } | null {
  if (!balance) {
    return null;
  }
  if (balance.overdue > 0) {
    return { text: `${brl(balance.overdue)} vencido`, overdue: true };
  }
  if (balance.upcoming > 0) {
    return { text: `${brl(balance.upcoming)} a vencer`, overdue: false };
  }
  return { text: 'Em dia', overdue: false };
}

export type CardTone = 'today' | 'scheduled' | 'warning' | 'error' | 'muted';

/** Bloco de destaque do card: próxima consulta ou o motivo de atenção. */
export function cardStatus(item: PatientListItem, now: Date): { tone: CardTone; title: string; detail: string } {
  const last = item.lastCompletedAtUtc ? shortDate(item.lastCompletedAtUtc) : null;
  switch (item.followUp) {
    case 'Scheduled': {
      const next = item.nextAppointment!;
      const session = next.sessionNumber <= 1 ? 'Primeira consulta' : `Sessão ${next.sessionNumber}`;
      return {
        tone: dateKeyOf(next.startsAtUtc) === todayKey(now) ? 'today' : 'scheduled',
        title: appointmentLabel(next.startsAtUtc, now),
        detail: last ? `${session} · última em ${last}` : session,
      };
    }
    case 'NoReturn': {
      const missed = item.missedSinceLast;
      const title = missed
        ? `${missed.status === 'NoShow' ? 'Faltou' : 'Desmarcou'} em ${dayMonth(missed.startsAtUtc)} e não remarcou`
        : 'Sem retorno marcado';
      const detail = last
        ? `Última consulta ${last}${missed ? '' : ` · ${daysSince(item.lastCompletedAtUtc!, now)}`}`
        : 'Nenhuma consulta realizada ainda';
      return { tone: 'warning', title, detail };
    }
    case 'NoProfessional':
      return {
        tone: 'error',
        title: 'Sem psicólogo vinculado',
        detail: 'Vincule um profissional para agendar a primeira consulta.',
      };
    default:
      return { tone: 'muted', title: 'Inativo', detail: last ? `Última consulta ${last}` : 'Nenhuma consulta realizada' };
  }
}

/** Conversa no WhatsApp com o número do paciente, sem mensagem pronta. */
export function whatsappHref(phone: string): string {
  return `https://wa.me/55${digitsOnly(phone)}`;
}

/** "Ana Ribeiro" ou "Ana Ribeiro, Rafael Souza"; vazio quando não há vínculo. */
export function professionalNames(item: PatientListItem): string {
  return item.professionals.map((p) => p.fullName).join(', ');
}

function noReturnShort(item: PatientListItem): string {
  switch (item.missedSinceLast?.status) {
    case 'NoShow':
      return 'Faltou, sem retorno';
    case 'Cancelled':
      return 'Desmarcou, sem retorno';
    default:
      return 'Sem retorno marcado';
  }
}

function dayMonth(utc: string): string {
  return formatDateKey(dateKeyOf(utc), { day: '2-digit', month: '2-digit' });
}

function daysSince(utc: string, now: Date): string {
  const days = daysBetween(dateKeyOf(utc), todayKey(now));
  return days <= 0 ? 'hoje' : days === 1 ? 'há 1 dia' : `há ${days} dias`;
}
