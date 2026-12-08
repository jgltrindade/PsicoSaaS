import { dateKeyOf, formatDateKey, timeOf } from '../../core/time/sao-paulo-time';
import { Charge, PAYMENT_METHOD_LABELS, isOpenCharge } from './finance.models';
import { WhatsAppMessage } from './whatsapp.models';

export type ChargeTimelineTone = 'now' | 'reminder' | 'due' | 'payment' | 'created' | 'closed';

/** Um evento do histórico da cobrança (o primeiro é a situação atual quando ela não está quitada). */
export interface ChargeTimelineEvent {
  key: string;
  tone: ChargeTimelineTone;
  /** Linha principal da coluna de data (ex.: "Hoje", "05/12"). */
  dateLabel: string;
  /** Linha secundária (hora, dia da semana ou data). */
  subLabel: string;
  title: string;
  /** Destaque curto ao lado do título (ex.: "R$ 92,00 · PIX"). */
  pill: string | null;
  detail: string;
}

const BRL = new Intl.NumberFormat('pt-BR', { style: 'currency', currency: 'BRL' });

export function formatBrl(value: number): string {
  return BRL.format(value);
}

/** Dias corridos de `from` até `to` (datas yyyy-MM-dd); negativo se `to` for anterior. */
export function daysBetween(from: string, to: string): number {
  const toUtc = (key: string) => {
    const [year, month, day] = key.split('-').map(Number);
    return Date.UTC(year, month - 1, day);
  };
  return Math.round((toUtc(to) - toUtc(from)) / 86_400_000);
}

/** Dias em atraso de uma cobrança em aberto (0 se não estiver vencida). */
export function overdueDays(charge: Pick<Charge, 'status' | 'dueDate'>, today: string): number {
  return isOpenCharge(charge.status) ? Math.max(daysBetween(charge.dueDate, today), 0) : 0;
}

export function daysLabel(days: number): string {
  return days === 1 ? '1 dia' : `${days} dias`;
}

const shortDate = (key: string) => formatDateKey(key, { day: '2-digit', month: '2-digit' });
const weekday = (key: string) => formatDateKey(key, { weekday: 'short' }).replace('.', '');

const REMINDER_TITLES: Readonly<Record<WhatsAppMessage['status'], string>> = {
  Simulated: 'Lembrete por WhatsApp gerado (demonstração)',
  Submitted: 'Lembrete por WhatsApp enviado ao provedor',
  Failed: 'Lembrete por WhatsApp não enviado',
  Discarded: 'Lembrete por WhatsApp descartado',
};

/**
 * Histórico da cobrança, do mais recente ao mais antigo: criação, pagamentos (com o saldo que restou),
 * vencimento com saldo e lembretes de WhatsApp. Pagamentos têm só a data; a hora do lançamento é usada
 * quando foi no mesmo dia, para ordenar junto com os lembretes.
 */
export function buildChargeTimeline(charge: Charge, messages: readonly WhatsAppMessage[], today: string): ChargeTimelineEvent[] {
  const dated: (ChargeTimelineEvent & { sortKey: string })[] = [];

  const createdKey = dateKeyOf(charge.createdAtUtc);
  const sessionKey = dateKeyOf(charge.appointmentStartsAtUtc);
  dated.push({
    key: 'created',
    sortKey: `${createdKey} ${timeOf(charge.createdAtUtc)} 0`,
    tone: 'created',
    dateLabel: shortDate(createdKey),
    subLabel: timeOf(charge.createdAtUtc),
    title: `Cobrança criada · ${formatBrl(charge.amount)}`,
    pill: null,
    detail: `${charge.description} · sessão de ${shortDate(sessionKey)} às ${timeOf(charge.appointmentStartsAtUtc)} com ${charge.professionalName}`,
  });

  const payments = [...charge.payments].sort((a, b) => (a.paidOn + a.createdAtUtc).localeCompare(b.paidOn + b.createdAtUtc));
  let remaining = charge.amount;
  for (const payment of payments) {
    remaining = Math.max(remaining - payment.amount, 0);
    const sameDay = !!payment.createdAtUtc && dateKeyOf(payment.createdAtUtc) === payment.paidOn;
    const after = remaining > 0 ? `saldo passou para ${formatBrl(remaining)}` : 'cobrança quitada';
    dated.push({
      key: `payment-${payment.id}`,
      sortKey: `${payment.paidOn} ${sameDay ? timeOf(payment.createdAtUtc) : '12:00'} 2`,
      tone: 'payment',
      dateLabel: shortDate(payment.paidOn),
      subLabel: sameDay ? timeOf(payment.createdAtUtc) : weekday(payment.paidOn),
      title: 'Pagamento recebido',
      pill: `${formatBrl(payment.amount)} · ${PAYMENT_METHOD_LABELS[payment.method]}`,
      detail: [`Lançado por ${payment.recordedByName}`, after, payment.notes].filter(Boolean).join(' · '),
    });
  }

  if (charge.status !== 'Cancelled' && charge.dueDate < today) {
    const paidByDue = charge.payments.filter((p) => p.paidOn <= charge.dueDate).reduce((sum, p) => sum + p.amount, 0);
    const balanceAtDue = Math.round((charge.amount - paidByDue) * 100) / 100;
    if (balanceAtDue > 0) {
      dated.push({
        key: 'due',
        sortKey: `${charge.dueDate} 23:59 3`,
        tone: 'due',
        dateLabel: shortDate(charge.dueDate),
        subLabel: weekday(charge.dueDate),
        title: `Venceu com saldo de ${formatBrl(balanceAtDue)}`,
        pill: null,
        detail: 'Data de vencimento da cobrança',
      });
    }
  }

  for (const message of messages) {
    const key = dateKeyOf(message.createdAtUtc);
    dated.push({
      key: `reminder-${message.id}`,
      sortKey: `${key} ${timeOf(message.createdAtUtc)} 1`,
      tone: 'reminder',
      dateLabel: shortDate(key),
      subLabel: timeOf(message.createdAtUtc),
      title: REMINDER_TITLES[message.status],
      pill: null,
      detail: `Gerado por ${message.createdByName}`,
    });
  }

  dated.sort((a, b) => b.sortKey.localeCompare(a.sortKey));
  const events: ChargeTimelineEvent[] = dated.map(({ sortKey: _sortKey, ...event }) => event);

  const current = currentEvent(charge, today);
  return current ? [current, ...events] : events;
}

function currentEvent(charge: Charge, today: string): ChargeTimelineEvent | null {
  if (isOpenCharge(charge.status)) {
    const late = overdueDays(charge, today);
    const detail =
      late > 0
        ? `Vencida há ${daysLabel(late)} · aguardando o pagamento`
        : charge.dueDate === today
          ? 'Vence hoje'
          : `Vence em ${formatDateKey(charge.dueDate, { day: '2-digit', month: '2-digit', year: 'numeric' })}`;
    return {
      key: 'now',
      tone: 'now',
      dateLabel: 'Hoje',
      subLabel: shortDate(today),
      title: `Faltam ${formatBrl(charge.balance)}`,
      pill: null,
      detail,
    };
  }
  if (charge.status === 'Refunded' || charge.status === 'Cancelled') {
    const refunded = charge.status === 'Refunded';
    return {
      key: 'closed',
      tone: 'closed',
      dateLabel: 'Situação',
      subLabel: 'atual',
      title: refunded ? `Estorno registrado · ${formatBrl(charge.paidAmount)}` : 'Cobrança cancelada',
      pill: null,
      detail: charge.statusReason ? `Motivo: ${charge.statusReason}` : 'Sem motivo informado',
    };
  }
  return null;
}
