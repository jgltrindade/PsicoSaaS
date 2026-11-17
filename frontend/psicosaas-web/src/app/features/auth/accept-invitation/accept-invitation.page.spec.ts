import { provideHttpClient } from '@angular/common/http';
import { HttpTestingController, provideHttpClientTesting } from '@angular/common/http/testing';
import { signal } from '@angular/core';
import { TestBed } from '@angular/core/testing';
import { Router, provideRouter } from '@angular/router';
import { of, throwError } from 'rxjs';

import { AuthService } from '../../../core/auth/auth.service';
import { ApiError } from '../../../core/http/api-error';
import { AcceptInvitationPage, InvitationPreview } from './accept-invitation.page';

describe('AcceptInvitationPage', () => {
  const acceptInvitation = vi.fn();
  const session = signal<{ user: { email: string } } | null>(null);

  const preview: InvitationPreview = {
    organizationName: 'Clínica Bem-Estar (Demo)',
    organizationType: 'Clinic',
    email: 'convidada@demo.psicosaas.test',
    fullName: 'Nome Sugerido',
    roles: ['Psychologist'],
    expiresAtUtc: '2030-01-14T12:00:00Z',
    accountExists: false,
  };

  beforeEach(() => {
    acceptInvitation.mockReset();
    session.set(null);
  });

  async function render(token: string | undefined, response?: InvitationPreview | ApiError) {
    TestBed.configureTestingModule({
      providers: [
        provideRouter([]),
        provideHttpClient(),
        provideHttpClientTesting(),
        { provide: AuthService, useValue: { acceptInvitation, session } },
      ],
    });
    const fixture = TestBed.createComponent(AcceptInvitationPage);
    if (token) fixture.componentRef.setInput('token', token);
    fixture.detectChanges();

    const http = TestBed.inject(HttpTestingController);
    if (token && response) {
      const request = http.expectOne('/api/invitations/preview');
      expect(request.request.body).toEqual({ token });
      if (response instanceof ApiError) {
        request.flush({ detail: response.userMessage, status: 422 }, { status: 422, statusText: 'Unprocessable' });
      } else {
        request.flush(response);
      }
    }
    fixture.detectChanges();
    await fixture.whenStable();
    return { fixture, element: fixture.nativeElement as HTMLElement, http };
  }

  function type(element: HTMLElement, selector: string, value: string): void {
    const input = element.querySelector<HTMLInputElement>(selector)!;
    input.value = value;
    input.dispatchEvent(new Event('input'));
  }

  it('sem token, mostra link incompleto e não chama a API', async () => {
    const { element, http } = await render(undefined);
    expect(element.querySelector('[data-testid="invitation-invalid"]')?.textContent).toContain('incompleto');
    http.verify();
  });

  it('conta nova: escolhe nome e senha e entra na organização', async () => {
    acceptInvitation.mockReturnValue(of({}));
    const { fixture, element } = await render('token-abcdefghijklmnopqrstuvwxyz', preview);
    const navigate = vi.spyOn(TestBed.inject(Router), 'navigateByUrl').mockResolvedValue(true);

    expect(element.querySelector('[data-testid="invitation-summary"]')?.textContent).toContain('Clínica Bem-Estar (Demo)');
    expect(element.querySelector<HTMLInputElement>('input[formcontrolname="fullName"]')?.value).toBe('Nome Sugerido');

    type(element, 'input[formcontrolname="password"]', 'curta');
    element.querySelector<HTMLButtonElement>('button[type="submit"]')!.click();
    fixture.detectChanges();
    expect(acceptInvitation).not.toHaveBeenCalled();

    type(element, 'input[formcontrolname="password"]', 'SenhaNova2027');
    type(element, 'input[formcontrolname="confirmation"]', 'SenhaNova2027');
    element.querySelector<HTMLButtonElement>('button[type="submit"]')!.click();
    fixture.detectChanges();

    expect(acceptInvitation).toHaveBeenCalledWith({
      token: 'token-abcdefghijklmnopqrstuvwxyz',
      password: 'SenhaNova2027',
      fullName: 'Nome Sugerido',
    });
    expect(navigate).toHaveBeenCalledWith('/');
  });

  it('conta existente: pede só a senha atual e mostra erro de senha incorreta', async () => {
    acceptInvitation.mockReturnValue(throwError(() => new ApiError(422, 'Regra', 'Senha incorreta. Use a senha que você já utiliza no PsicoSaaS.')));
    session.set({ user: { email: 'outra.pessoa@demo.psicosaas.test' } });
    const { fixture, element } = await render('token-abcdefghijklmnopqrstuvwxyz', { ...preview, accountExists: true });

    expect(element.querySelector('input[formcontrolname="fullName"]')).toBeNull();
    expect(element.querySelector('input[formcontrolname="confirmation"]')).toBeNull();
    expect(element.textContent).toContain('Você está conectado(a) como outra.pessoa@demo.psicosaas.test');

    type(element, 'input[formcontrolname="password"]', 'qualquer');
    element.querySelector<HTMLButtonElement>('button[type="submit"]')!.click();
    fixture.detectChanges();

    expect(acceptInvitation).toHaveBeenCalledWith({ token: 'token-abcdefghijklmnopqrstuvwxyz', password: 'qualquer', fullName: null });
    expect(element.querySelector('[data-testid="invitation-error"]')?.textContent).toContain('Senha incorreta');
  });

  it('convite inválido ou expirado mostra a mensagem da API', async () => {
    const { element } = await render('token-abcdefghijklmnopqrstuvwxyz', new ApiError(422, 'Regra', 'Convite inválido ou expirado.'));
    expect(element.querySelector('[data-testid="invitation-invalid"]')).not.toBeNull();
    expect(element.querySelector('form')).toBeNull();
  });
});
