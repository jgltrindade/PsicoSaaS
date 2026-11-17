import { HttpClient, HttpContext, HttpContextToken } from '@angular/common/http';
import { Injectable, computed, inject, signal } from '@angular/core';
import { Router } from '@angular/router';
import { Observable, catchError, finalize, firstValueFrom, map, shareReplay, switchMap, tap, throwError, timer } from 'rxjs';

import {
  AuthResponse,
  LoginRequest,
  OrganizationRole,
  RegisterOrganizationRequest,
  Session,
} from './auth.models';

/** Requisições marcadas com este token não disparam renovação automática ao receber 401. */
export const SKIP_AUTH_REFRESH = new HttpContextToken<boolean>(() => false);

const AUTH_API = '/api/auth';

/** Espera antes de repetir uma renovação que perdeu a disputa para outra aba (409). */
export const REFRESH_RETRY_DELAY_MS = 150;

/**
 * Sessão do usuário. O access token fica somente em memória (signal); o refresh token
 * fica em cookie HttpOnly gerenciado pela API e nunca é acessível ao JavaScript.
 */
@Injectable({ providedIn: 'root' })
export class AuthService {
  private readonly http = inject(HttpClient);
  private readonly router = inject(Router);

  private readonly accessToken = signal<string | null>(null);
  private readonly sessionState = signal<Session | null>(null);
  private refreshInFlight: Observable<AuthResponse> | null = null;

  readonly session = this.sessionState.asReadonly();
  readonly isAuthenticated = computed(() => this.sessionState() !== null && this.accessToken() !== null);
  readonly activeOrganization = computed(() => this.sessionState()?.activeOrganization ?? null);
  readonly roles = computed(() => new Set<OrganizationRole>(this.activeOrganization()?.roles ?? []));

  getAccessToken(): string | null {
    return this.accessToken();
  }

  hasAnyRole(...roles: OrganizationRole[]): boolean {
    const current = this.roles();
    return roles.some((role) => current.has(role));
  }

  login(request: LoginRequest): Observable<Session> {
    return this.http
      .post<AuthResponse>(`${AUTH_API}/login`, request, { context: skipRefresh() })
      .pipe(map((response) => this.applyAuthResponse(response)));
  }

  registerOrganization(request: RegisterOrganizationRequest): Observable<Session> {
    return this.http
      .post<AuthResponse>(`${AUTH_API}/register-organization`, request, { context: skipRefresh() })
      .pipe(map((response) => this.applyAuthResponse(response)));
  }

  /**
   * Renova o access token pelo cookie de refresh. Chamadas simultâneas desta aba compartilham a mesma
   * requisição. Se outra aba renovou no mesmo instante, a API responde 409 (sem encerrar a sessão) e o
   * cookie já foi atualizado: tenta de novo uma única vez.
   */
  refresh(): Observable<AuthResponse> {
    const request = () => this.http.post<AuthResponse>(`${AUTH_API}/refresh`, null, { context: skipRefresh() });
    this.refreshInFlight ??= request()
      .pipe(
        catchError((error: unknown) =>
          isConflict(error) ? timer(REFRESH_RETRY_DELAY_MS).pipe(switchMap(() => request())) : throwError(() => error),
        ),
        tap((response) => this.applyAuthResponse(response)),
        finalize(() => (this.refreshInFlight = null)),
        shareReplay({ bufferSize: 1, refCount: false }),
      );

    return this.refreshInFlight;
  }

  /** Executado na inicialização: tenta recuperar a sessão a partir do cookie HttpOnly. */
  async restoreSession(): Promise<void> {
    try {
      await firstValueFrom(this.refresh());
    } catch {
      this.clearSession();
    }
  }

  /**
   * Aceita um convite (criando a conta ou confirmando a senha da conta existente) e inicia a sessão
   * na organização que convidou. Sem renovação automática: um erro aqui nunca é "sessão expirada".
   */
  acceptInvitation(request: { token: string; password: string; fullName: string | null }): Observable<Session> {
    return this.http
      .post<AuthResponse>('/api/invitations/accept', request, { context: skipRefresh() })
      .pipe(map((response) => this.applyAuthResponse(response)));
  }

  /**
   * Troca a senha. A API encerra todas as sessões (inclusive a atual) e devolve uma sessão nova para
   * este navegador, que passa a ser usada imediatamente.
   */
  changePassword(currentPassword: string, newPassword: string): Observable<Session> {
    return this.http
      .post<AuthResponse>(`${AUTH_API}/change-password`, { currentPassword, newPassword })
      .pipe(map((response) => this.applyAuthResponse(response)));
  }

  switchOrganization(organizationId: string): Observable<Session> {
    return this.http
      .post<AuthResponse>('/api/organizations/switch', { organizationId })
      .pipe(map((response) => this.applyAuthResponse(response)));
  }

  async logout(): Promise<void> {
    try {
      await firstValueFrom(this.http.post<void>(`${AUTH_API}/logout`, null, { context: skipRefresh() }));
    } catch {
      // A sessão local é encerrada mesmo se a API estiver indisponível.
    } finally {
      this.clearSession();
      await this.router.navigateByUrl('/login');
    }
  }

  /** Chamado quando a renovação falha: encerra a sessão local e volta ao login. */
  handleSessionExpired(): void {
    this.clearSession();
    void this.router.navigate(['/login'], { queryParams: { expired: 1 } });
  }

  clearSession(): void {
    this.accessToken.set(null);
    this.sessionState.set(null);
  }

  private applyAuthResponse(response: AuthResponse): Session {
    this.accessToken.set(response.accessToken);
    this.sessionState.set(response.session);
    return response.session;
  }
}

function isConflict(error: unknown): boolean {
  return typeof error === 'object' && error !== null && (error as { status?: number }).status === 409;
}

function skipRefresh(): HttpContext {
  return new HttpContext().set(SKIP_AUTH_REFRESH, true);
}
