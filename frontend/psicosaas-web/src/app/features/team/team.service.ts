import { HttpClient } from '@angular/common/http';
import { Injectable, inject } from '@angular/core';
import { Observable } from 'rxjs';

import { OrganizationRole } from '../../core/auth/auth.models';

export interface TeamMember {
  membershipId: string;
  userId: string;
  fullName: string;
  email: string;
  roles: OrganizationRole[];
  isActive: boolean;
  isCurrentUser: boolean;
}

export type InvitationStatus = 'Pending' | 'Accepted' | 'Revoked' | 'Expired';

/** Convite visto pelo gestor (não revela se o e-mail já tem conta). */
export interface Invitation {
  id: string;
  email: string;
  fullName: string;
  roles: OrganizationRole[];
  status: InvitationStatus;
  createdAtUtc: string;
  expiresAtUtc: string;
}

export interface CreateInvitationRequest {
  fullName: string;
  email: string;
  roles: OrganizationRole[];
}

@Injectable({ providedIn: 'root' })
export class TeamService {
  private readonly http = inject(HttpClient);
  private readonly baseUrl = '/api/team/members';

  list(): Observable<TeamMember[]> {
    return this.http.get<TeamMember[]>(this.baseUrl);
  }

  /** A pessoa só entra na organização ao aceitar o link enviado por e-mail. */
  invite(request: CreateInvitationRequest): Observable<Invitation> {
    return this.http.post<Invitation>('/api/team/invitations', request);
  }

  listInvitations(): Observable<Invitation[]> {
    return this.http.get<Invitation[]>('/api/team/invitations');
  }

  revokeInvitation(id: string): Observable<Invitation> {
    return this.http.post<Invitation>(`/api/team/invitations/${id}/revoke`, null);
  }

  updateRoles(membershipId: string, roles: OrganizationRole[]): Observable<TeamMember> {
    return this.http.put<TeamMember>(`${this.baseUrl}/${membershipId}/roles`, { roles });
  }

  setActive(membershipId: string, isActive: boolean): Observable<TeamMember> {
    return this.http.post<TeamMember>(`${this.baseUrl}/${membershipId}/${isActive ? 'activate' : 'deactivate'}`, null);
  }
}
