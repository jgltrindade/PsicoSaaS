import { provideHttpClient } from '@angular/common/http';
import { HttpTestingController, provideHttpClientTesting } from '@angular/common/http/testing';
import { TestBed } from '@angular/core/testing';
import { ActivatedRouteSnapshot, provideRouter, RouterStateSnapshot, UrlTree } from '@angular/router';
import { firstValueFrom } from 'rxjs';

import { fakeAuthResponse } from './auth-test-data';
import { authGuard, guestGuard, safeReturnUrl } from './auth.guards';
import { AuthService } from './auth.service';

describe('auth guards', () => {
  const route = {} as ActivatedRouteSnapshot;
  const state = { url: '/pacientes' } as RouterStateSnapshot;

  beforeEach(() => {
    TestBed.configureTestingModule({
      providers: [provideRouter([]), provideHttpClient(), provideHttpClientTesting()],
    });
  });

  async function signIn(): Promise<void> {
    const auth = TestBed.inject(AuthService);
    const login = firstValueFrom(auth.login({ email: 'teste@demo.psicosaas.test', password: 'x' }));
    TestBed.inject(HttpTestingController).expectOne('/api/auth/login').flush(fakeAuthResponse());
    await login;
  }

  it('authGuard redireciona para o login preservando a rota de retorno', () => {
    const result = TestBed.runInInjectionContext(() => authGuard(route, state));

    expect(result).toBeInstanceOf(UrlTree);
    expect((result as UrlTree).toString()).toBe('/login?returnUrl=%2Fpacientes');
  });

  it('authGuard permite a navegação com sessão ativa', async () => {
    await signIn();
    expect(TestBed.runInInjectionContext(() => authGuard(route, state))).toBe(true);
  });

  it('guestGuard envia usuário autenticado para a página inicial', async () => {
    await signIn();
    const result = TestBed.runInInjectionContext(() => guestGuard(route, state));
    expect((result as UrlTree).toString()).toBe('/');
  });

  it('safeReturnUrl aceita apenas caminhos internos', () => {
    expect(safeReturnUrl('/agenda')).toBe('/agenda');
    expect(safeReturnUrl('//site-externo.test')).toBe('/');
    expect(safeReturnUrl('https://site-externo.test')).toBe('/');
    expect(safeReturnUrl(undefined)).toBe('/');
  });
});
