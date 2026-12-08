import {
  appointmentLabel,
  cardStatus,
  financeCell,
  lastCell,
  nextCell,
  professionalNames,
  shortDate,
  whatsappHref,
} from './patient-list-format';
import { NOW, patientItem } from './patient-list-test-data';

describe('patient-list-format', () => {
  it('formata datas curtas e consultas relativas a hoje no fuso de São Paulo', () => {
    expect(shortDate('2026-12-10T17:00:00Z')).toBe('qui, 10/12');
    expect(appointmentLabel('2026-12-08T18:00:00Z', NOW)).toBe('Hoje · 15:00');
    // 01:30 UTC do dia 10 ainda é dia 9 em São Paulo.
    expect(appointmentLabel('2026-12-10T01:30:00Z', NOW)).toBe('Amanhã · 22:30');
    expect(appointmentLabel('2026-12-10T17:00:00Z', NOW)).toBe('qui, 10/12 · 14:00');
  });

  it('próxima consulta: destaque para hoje, aviso para sem retorno, neutro nos demais', () => {
    expect(nextCell(patientItem(), NOW)).toEqual({ text: 'qui, 10/12 · 14:00', tone: 'scheduled' });
    expect(
      nextCell(patientItem({ nextAppointment: { ...patientItem().nextAppointment!, startsAtUtc: '2026-12-08T18:00:00Z' } }), NOW),
    ).toEqual({ text: 'Hoje · 15:00', tone: 'today' });

    const noReturn = patientItem({ followUp: 'NoReturn', nextAppointment: null });
    expect(nextCell(noReturn, NOW)).toEqual({ text: 'Sem retorno marcado', tone: 'warning' });
    expect(nextCell({ ...noReturn, missedSinceLast: { startsAtUtc: '2026-12-01T13:00:00Z', status: 'NoShow' } }, NOW).text).toBe(
      'Faltou, sem retorno',
    );
    expect(nextCell({ ...noReturn, missedSinceLast: { startsAtUtc: '2026-12-01T13:00:00Z', status: 'Cancelled' } }, NOW).text).toBe(
      'Desmarcou, sem retorno',
    );
    expect(nextCell(patientItem({ followUp: 'NoProfessional', nextAppointment: null }), NOW)).toEqual({ text: 'Nenhuma', tone: 'muted' });
    expect(nextCell(patientItem({ followUp: 'Inactive', nextAppointment: null }), NOW)).toEqual({ text: '—', tone: 'muted' });
  });

  it('última consulta só traz nota quando o paciente está sem retorno', () => {
    expect(lastCell(patientItem(), NOW)).toEqual({ text: 'qui, 03/12', note: null });
    expect(lastCell(patientItem({ lastCompletedAtUtc: null, followUp: 'NoProfessional' }), NOW)).toEqual({ text: 'Nenhuma', note: null });

    const noReturn = patientItem({ followUp: 'NoReturn', nextAppointment: null, lastCompletedAtUtc: '2026-11-03T17:00:00Z' });
    expect(lastCell(noReturn, NOW)).toEqual({ text: 'ter, 03/11', note: 'há 35 dias' });
    expect(lastCell({ ...noReturn, missedSinceLast: { startsAtUtc: '2026-11-10T17:00:00Z', status: 'NoShow' } }, NOW).note).toBe(
      'faltou em 10/11',
    );
    expect(lastCell({ ...noReturn, missedSinceLast: { startsAtUtc: '2026-11-10T17:00:00Z', status: 'Cancelled' } }, NOW).note).toBe(
      'desmarcou 10/11',
    );
  });

  it('financeiro: vencido tem prioridade sobre a vencer; sem saldo para quem não é do financeiro', () => {
    expect(financeCell(null)).toBeNull();
    expect(financeCell({ overdue: 180, upcoming: 200 })).toEqual({ text: 'R$\u00a0180,00 vencido', overdue: true });
    expect(financeCell({ overdue: 0, upcoming: 200 })).toEqual({ text: 'R$\u00a0200,00 a vencer', overdue: false });
    expect(financeCell({ overdue: 0, upcoming: 0 })).toEqual({ text: 'Em dia', overdue: false });
  });

  it('card: título e detalhe conforme a situação', () => {
    expect(cardStatus(patientItem(), NOW)).toEqual({
      tone: 'scheduled',
      title: 'qui, 10/12 · 14:00',
      detail: 'Sessão 12 · última em qui, 03/12',
    });
    expect(
      cardStatus(
        patientItem({
          lastCompletedAtUtc: null,
          nextAppointment: { ...patientItem().nextAppointment!, startsAtUtc: '2026-12-08T18:00:00Z', sessionNumber: 1 },
        }),
        NOW,
      ),
    ).toEqual({ tone: 'today', title: 'Hoje · 15:00', detail: 'Primeira consulta' });

    const missed = patientItem({
      followUp: 'NoReturn',
      nextAppointment: null,
      missedSinceLast: { startsAtUtc: '2026-12-01T13:00:00Z', status: 'NoShow' },
    });
    expect(cardStatus(missed, NOW)).toEqual({
      tone: 'warning',
      title: 'Faltou em 01/12 e não remarcou',
      detail: 'Última consulta qui, 03/12',
    });
    expect(cardStatus({ ...missed, missedSinceLast: null }, NOW)).toEqual({
      tone: 'warning',
      title: 'Sem retorno marcado',
      detail: 'Última consulta qui, 03/12 · há 5 dias',
    });
    expect(cardStatus(patientItem({ followUp: 'NoProfessional', nextAppointment: null }), NOW).tone).toBe('error');
    expect(cardStatus(patientItem({ followUp: 'Inactive', nextAppointment: null }), NOW)).toEqual({
      tone: 'muted',
      title: 'Inativo',
      detail: 'Última consulta qui, 03/12',
    });
  });

  it('monta o link do WhatsApp e a lista de psicólogos', () => {
    expect(whatsappHref('(11) 98765-0001')).toBe('https://wa.me/5511987650001');
    expect(
      professionalNames(
        patientItem({
          professionals: [
            { userId: 'u-1', fullName: 'Ana Ribeiro' },
            { userId: 'u-2', fullName: 'Bruno Costa' },
          ],
        }),
      ),
    ).toBe('Ana Ribeiro, Bruno Costa');
    expect(professionalNames(patientItem({ professionals: [] }))).toBe('');
  });
});
