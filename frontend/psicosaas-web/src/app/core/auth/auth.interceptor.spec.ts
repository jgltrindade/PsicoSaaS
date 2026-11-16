import { HttpClient, provideHttpClient, withInterceptors } from '@angular/common/http';
import { HttpTestingController, provideHttpClientTesting } from '@angular/common/http/testing';
import { TestBed } from '@angular/core/testing';
import { provideRouter, Router } from '@angular/router';
import { firstValueFrom } from 'rxjs';

import { fakeAuthResponse } from './auth-test-data';
import { authInterceptor } from './auth.interceptor';
import { AuthService } from './auth.service';

describe('authInterceptor', () => {
  let http: HttpClient;
  let httpTesting: HttpTestingController;
  let auth: AuthService;

  beforeEach(() => {
    TestBed.configureTestingModule({
      providers: [
        provideRouter([]),
        provideHttpClient(withInterceptors([authInterceptor])),
        provideHttpClientTesting(),
      ],
    });

    http = TestBed.inject(HttpClient);
    httpTesting = TestBed.inject(HttpTestingController);
    auth = TestBed.inject(AuthService);
  });

  afterEach(() => httpTesting.verify());

  async function signIn(token: string): Promise<void> {
    const login = firstValueFrom(auth.login({ email: 'teste@demo.psicosaas.test', password: 'x' }));
    httpTesting.expectOne('/api/auth/login').flush(fakeAuthResponse(token));
    await login;
  }

  it('anexa o access token às chamadas da API', async () => {
    await signIn('token-123');

    const request = firstValueFrom(http.get('/api/organizations'));
    const call = httpTesting.expectOne('/api/organizations');
    expect(call.request.headers.get('Authorization')).toBe('Bearer token-123');
    call.flush([]);
    await request;
  });

  it('não envia o token para URLs fora da API', () => {
    void firstValueFrom(http.get('https://example.test/recurso'));
    const call = httpTesting.expectOne('https://example.test/recurso');
    expect(call.request.headers.has('Authorization')).toBe(false);
    call.flush({});
  });

  it('renova a sessão ao receber 401 e repete a requisição com o novo token', async () => {
    await signIn('token-expirado');

    const request = firstValueFrom(http.get<string[]>('/api/organizations'));
    httpTesting.expectOne('/api/organizations').flush(null, { status: 401, statusText: 'Unauthorized' });

    const refresh = httpTesting.expectOne('/api/auth/refresh');
    expect(refresh.request.method).toBe('POST');
    refresh.flush(fakeAuthResponse('token-novo'));

    const retry = httpTesting.expectOne('/api/organizations');
    expect(retry.request.headers.get('Authorization')).toBe('Bearer token-novo');
    retry.flush(['ok']);

    await expect(request).resolves.toEqual(['ok']);
    expect(auth.getAccessToken()).toBe('token-novo');
  });

  it('encerra a sessão local quando a renovação falha', async () => {
    await signIn('token-expirado');
    const navigate = vi.spyOn(TestBed.inject(Router), 'navigate').mockResolvedValue(true);

    const request = firstValueFrom(http.get('/api/organizations'));
    httpTesting.expectOne('/api/organizations').flush(null, { status: 401, statusText: 'Unauthorized' });
    httpTesting.expectOne('/api/auth/refresh').flush(null, { status: 401, statusText: 'Unauthorized' });

    await expect(request).rejects.toBeTruthy();
    expect(auth.isAuthenticated()).toBe(false);
    expect(navigate).toHaveBeenCalledWith(['/login'], { queryParams: { expired: 1 } });
  });
});
