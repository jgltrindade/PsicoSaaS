import { provideHttpClient } from '@angular/common/http';
import { HttpTestingController, provideHttpClientTesting } from '@angular/common/http/testing';
import { TestBed } from '@angular/core/testing';
import { provideRouter, Router } from '@angular/router';
import { firstValueFrom } from 'rxjs';

import { fakeAuthResponse, fakeSession } from './auth-test-data';
import { AuthService, REFRESH_RETRY_DELAY_MS } from './auth.service';

describe('AuthService', () => {
  let auth: AuthService;
  let httpTesting: HttpTestingController;

  beforeEach(() => {
    TestBed.configureTestingModule({
      providers: [provideRouter([]), provideHttpClient(), provideHttpClientTesting()],
    });
    auth = TestBed.inject(AuthService);
    httpTesting = TestBed.inject(HttpTestingController);
  });

  afterEach(() => httpTesting.verify());

  it('login guarda o token em memória e expõe a sessão e os papéis', async () => {
    const login = firstValueFrom(auth.login({ email: 'teste@demo.psicosaas.test', password: 'Senha12345' }));
    const call = httpTesting.expectOne('/api/auth/login');
    expect(call.request.body).toEqual({ email: 'teste@demo.psicosaas.test', password: 'Senha12345' });
    call.flush(fakeAuthResponse('token-abc'));
    await login;

    expect(auth.isAuthenticated()).toBe(true);
    expect(auth.getAccessToken()).toBe('token-abc');
    expect(auth.activeOrganization()?.name).toBe('Consultório Teste');
    expect(auth.hasAnyRole('Psychologist')).toBe(true);
    expect(auth.hasAnyRole('Financial', 'Receptionist')).toBe(false);
  });

  it('chamadas simultâneas de refresh compartilham uma única requisição', async () => {
    const first = firstValueFrom(auth.refresh());
    const second = firstValueFrom(auth.refresh());

    httpTesting.expectOne('/api/auth/refresh').flush(fakeAuthResponse('token-renovado'));

    await expect(first).resolves.toMatchObject({ accessToken: 'token-renovado' });
    await expect(second).resolves.toMatchObject({ accessToken: 'token-renovado' });
  });

  it('refresh que perdeu a disputa para outra aba (409) tenta de novo uma única vez', async () => {
    vi.useFakeTimers();
    try {
      const refreshed = firstValueFrom(auth.refresh());
      httpTesting.expectOne('/api/auth/refresh').flush(
        { title: 'Renovação em andamento', detail: 'Tente novamente.' },
        { status: 409, statusText: 'Conflict' },
      );
      await vi.advanceTimersByTimeAsync(REFRESH_RETRY_DELAY_MS);
      httpTesting.expectOne('/api/auth/refresh').flush(fakeAuthResponse('token-da-outra-aba'));

      await expect(refreshed).resolves.toMatchObject({ accessToken: 'token-da-outra-aba' });
      expect(auth.getAccessToken()).toBe('token-da-outra-aba');
    } finally {
      vi.useRealTimers();
    }
  });

  it('refresh com 401 não é repetido', async () => {
    const refreshed = firstValueFrom(auth.refresh());
    httpTesting.expectOne('/api/auth/refresh').flush(null, { status: 401, statusText: 'Unauthorized' });
    await expect(refreshed).rejects.toBeTruthy();
    httpTesting.expectNone('/api/auth/refresh');
  });

  it('restoreSession sem cookie válido termina sem sessão', async () => {
    const restore = auth.restoreSession();
    httpTesting.expectOne('/api/auth/refresh').flush(null, { status: 401, statusText: 'Unauthorized' });
    await restore;

    expect(auth.isAuthenticated()).toBe(false);
  });

  it('switchOrganization atualiza a organização ativa', async () => {
    const clinic = { id: 'org-b', name: 'Clínica Teste', type: 'Clinic' as const, roles: ['Psychologist' as const] };
    const switched = firstValueFrom(auth.switchOrganization('org-b'));
    const call = httpTesting.expectOne('/api/organizations/switch');
    expect(call.request.body).toEqual({ organizationId: 'org-b' });
    call.flush(fakeAuthResponse('token-b', fakeSession({ activeOrganization: clinic })));
    await switched;

    expect(auth.activeOrganization()?.id).toBe('org-b');
  });

  it('logout revoga na API, limpa a sessão e volta ao login', async () => {
    const navigate = vi.spyOn(TestBed.inject(Router), 'navigateByUrl').mockResolvedValue(true);
    const login = firstValueFrom(auth.login({ email: 'teste@demo.psicosaas.test', password: 'x' }));
    httpTesting.expectOne('/api/auth/login').flush(fakeAuthResponse());
    await login;

    const logout = auth.logout();
    httpTesting.expectOne('/api/auth/logout').flush(null, { status: 204, statusText: 'No Content' });
    await logout;

    expect(auth.isAuthenticated()).toBe(false);
    expect(auth.getAccessToken()).toBeNull();
    expect(navigate).toHaveBeenCalledWith('/login');
  });
});
