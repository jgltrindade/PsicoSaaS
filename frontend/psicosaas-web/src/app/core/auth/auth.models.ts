export type OrganizationRole = 'Owner' | 'ClinicAdmin' | 'Psychologist' | 'Receptionist' | 'Financial';

export type OrganizationType = 'Individual' | 'Clinic';

export interface SessionUser {
  id: string;
  fullName: string;
  email: string;
}

export interface OrganizationSummary {
  id: string;
  name: string;
  type: OrganizationType;
  roles: OrganizationRole[];
}

export interface Session {
  user: SessionUser;
  activeOrganization: OrganizationSummary;
  organizations: OrganizationSummary[];
}

export interface AuthResponse {
  accessToken: string;
  accessTokenExpiresAtUtc: string;
  session: Session;
}

export interface LoginRequest {
  email: string;
  password: string;
}

export interface RegisterOrganizationRequest {
  organizationName: string;
  organizationType: OrganizationType;
  fullName: string;
  email: string;
  password: string;
  ownerIsPsychologist: boolean;
}
