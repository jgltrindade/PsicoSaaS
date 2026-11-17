import { HttpClient, HttpParams } from '@angular/common/http';
import { Injectable, inject } from '@angular/core';
import { Observable } from 'rxjs';

export interface OrganizationUnit {
  id: string;
  name: string;
  address: string | null;
  isActive: boolean;
}

export interface SaveOrganizationUnitRequest {
  name: string;
  address: string | null;
  isActive: boolean;
}

/** Unidades de atendimento da organização ativa (leitura por todos; gestão por Owner/ClinicAdmin). */
@Injectable({ providedIn: 'root' })
export class UnitsService {
  private readonly http = inject(HttpClient);
  private readonly baseUrl = '/api/units';

  list(includeInactive = false): Observable<OrganizationUnit[]> {
    return this.http.get<OrganizationUnit[]>(this.baseUrl, { params: new HttpParams().set('includeInactive', includeInactive) });
  }

  create(request: SaveOrganizationUnitRequest): Observable<OrganizationUnit> {
    return this.http.post<OrganizationUnit>(this.baseUrl, request);
  }

  update(id: string, request: SaveOrganizationUnitRequest): Observable<OrganizationUnit> {
    return this.http.put<OrganizationUnit>(`${this.baseUrl}/${id}`, request);
  }
}
