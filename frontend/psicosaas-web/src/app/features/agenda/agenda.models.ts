export type AppointmentStatus = 'Scheduled' | 'Confirmed' | 'Completed' | 'Cancelled' | 'NoShow';
export type AppointmentModality = 'InPerson' | 'Online';
export type CalendarView = 'day' | 'week' | 'month';

export interface Appointment {
  id: string;
  patientId: string;
  patientName: string;
  professionalUserId: string;
  professionalName: string;
  startsAtUtc: string;
  endsAtUtc: string;
  durationMinutes: number;
  modality: AppointmentModality;
  status: AppointmentStatus;
  price: number;
  administrativeNotes: string | null;
  cancellationReason: string | null;
  unitId: string | null;
  unitName: string | null;
  /** canAccessClinical: o próprio psicólogo da consulta pode abrir o atendimento. */
  permissions: { canEdit: boolean; canChangeStatus: boolean; canAccessClinical: boolean };
}

export interface AppointmentScheduleRequest {
  professionalUserId: string;
  /** ISO com deslocamento (ex.: 2026-11-20T14:00:00-03:00). */
  startsAt: string;
  durationMinutes: number;
  modality: AppointmentModality;
  price: number;
  administrativeNotes: string | null;
  /** Unidade de atendimento (opcional). */
  unitId: string | null;
}

export interface CreateAppointmentRequest extends AppointmentScheduleRequest {
  patientId: string;
}

export const APPOINTMENT_STATUS_LABELS: Readonly<Record<AppointmentStatus, string>> = {
  Scheduled: 'Agendada',
  Confirmed: 'Confirmada',
  Completed: 'Concluída',
  Cancelled: 'Cancelada',
  NoShow: 'Falta',
};

export const MODALITY_LABELS: Readonly<Record<AppointmentModality, string>> = {
  InPerson: 'Presencial',
  Online: 'Online',
};
