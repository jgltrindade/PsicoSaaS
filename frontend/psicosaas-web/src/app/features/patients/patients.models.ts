export type PatientStatus = 'Active' | 'Inactive';

export interface Professional {
  userId: string;
  fullName: string;
}

/** Situação do acompanhamento, derivada pela API. */
export type PatientFollowUp = 'Scheduled' | 'NoReturn' | 'NoProfessional' | 'Inactive';
export type PatientRhythm = 'Weekly' | 'Biweekly' | 'Monthly';
export type PatientListFilter = 'Today' | 'Next7Days' | 'NoReturn' | 'Overdue' | 'New';
export type PatientListSort = 'Name' | 'NextAppointment' | 'LastAppointment';

export interface PatientNextAppointment {
  appointmentId: string;
  startsAtUtc: string;
  professionalUserId: string;
  /** Consultas realizadas com o mesmo profissional antes desta + 1. */
  sessionNumber: number;
}

export interface PatientMissedAppointment {
  startsAtUtc: string;
  status: 'NoShow' | 'Cancelled';
}

/** Saldos em aberto (somente para papéis financeiros). */
export interface PatientBalance {
  overdue: number;
  upcoming: number;
}

export interface PatientListItem {
  id: string;
  fullName: string;
  phone: string;
  email: string | null;
  status: PatientStatus;
  professionals: Professional[];
  /** Cadastrado nos últimos 30 dias. */
  isNew: boolean;
  followUp: PatientFollowUp;
  nextAppointment: PatientNextAppointment | null;
  lastCompletedAtUtc: string | null;
  /** Falta ou cancelamento depois da última consulta realizada. */
  missedSinceLast: PatientMissedAppointment | null;
  rhythm: PatientRhythm | null;
  balance: PatientBalance | null;
}

/** Contagens do topo da lista; overdue/overdueAmount só para papéis financeiros. */
export interface PatientSummary {
  total: number;
  active: number;
  inactive: number;
  today: number;
  next7Days: number;
  noReturn: number;
  noReturnOver30Days: number;
  new: number;
  noProfessional: number;
  overdue: number | null;
  overdueAmount: number | null;
}

export interface PatientDetail {
  id: string;
  fullName: string;
  birthDate: string | null;
  phone: string;
  email: string | null;
  cpf: string | null;
  emergencyContactName: string | null;
  emergencyContactPhone: string | null;
  administrativeNotes: string | null;
  status: PatientStatus;
  createdAtUtc: string;
  updatedAtUtc: string;
  professionals: Professional[];
  /** canAccessClinical: psicólogo com vínculo ativo (prontuário e áudio). */
  permissions: { canEdit: boolean; canManageAssignments: boolean; canAccessClinical: boolean };
}

export interface PagedResult<T> {
  items: T[];
  page: number;
  pageSize: number;
  totalCount: number;
}

export interface PatientListQuery {
  search?: string;
  status?: PatientStatus | null;
  filter?: PatientListFilter | null;
  /** Um psicólogo; ignora `unassigned`. */
  professionalUserId?: string | null;
  /** Só pacientes sem psicólogo vinculado. */
  unassigned?: boolean;
  sort?: PatientListSort | null;
  page: number;
  pageSize: number;
}

/** Campos enviados no cadastro/edição; datas no formato yyyy-MM-dd. */
export interface PatientFormValue {
  fullName: string;
  birthDate: string | null;
  phone: string;
  email: string | null;
  cpf: string | null;
  emergencyContactName: string | null;
  emergencyContactPhone: string | null;
  administrativeNotes: string | null;
  status: PatientStatus;
  professionalUserIds: string[];
}
