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

export interface AddTeamMemberRequest {
  fullName: string;
  email: string;
  roles: OrganizationRole[];
  initialPassword: string | null;
}

@Injectable({ providedIn: 'root' })
export class TeamService {
  private readonly http = inject(HttpClient);
  private readonly baseUrl = '/api/team/members';

  list(): Observable<TeamMember[]> {
    return this.http.get<TeamMember[]>(this.baseUrl);
  }

  add(request: AddTeamMemberRequest): Observable<TeamMember> {
    return this.http.post<TeamMember>(this.baseUrl, request);
  }

  updateRoles(membershipId: string, roles: OrganizationRole[]): Observable<TeamMember> {
    return this.http.put<TeamMember>(`${this.baseUrl}/${membershipId}/roles`, { roles });
  }

  setActive(membershipId: string, isActive: boolean): Observable<TeamMember> {
    return this.http.post<TeamMember>(`${this.baseUrl}/${membershipId}/${isActive ? 'activate' : 'deactivate'}`, null);
  }
}
