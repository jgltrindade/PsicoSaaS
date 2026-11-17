import { signal } from '@angular/core';
import { TestBed } from '@angular/core/testing';
import { MatSnackBar } from '@angular/material/snack-bar';
import { of, throwError } from 'rxjs';

import { AuthService } from '../../core/auth/auth.service';
import { ApiError } from '../../core/http/api-error';
import { AccountPage } from './account.page';
import { SessionsService, UserSession } from './sessions.service';

describe('AccountPage', () => {
  const sessions: UserSession[] = [
    {
      id: 's-1',
      device: 'Chrome no Windows',
      ipAddress: '203.0.113.x',
      organizationId: 'o-1',
      organizationName: 'Clínica Teste',
      startedAtUtc: '2030-01-07T12:00:00Z',
      lastActivityAtUtc: '2030-01-07T13:00:00Z',
      idleExpiresAtUtc: '2030-01-14T13:00:00Z',
      absoluteExpiresAtUtc: '2030-02-06T12:00:00Z',
      isCurrent: true,
    },
    {
      id: 's-2',
      device: 'Firefox no Android',
      ipAddress: '198.51.100.x',
      organizationId: 'o-1',
      organizationName: 'Clínica Teste',
      startedAtUtc: '2030-01-05T12:00:00Z',
      lastActivityAtUtc: '2030-01-06T12:00:00Z',
      idleExpiresAtUtc: '2030-01-13T12:00:00Z',
      absoluteExpiresAtUtc: '2030-02-04T12:00:00Z',
      isCurrent: false,
    },
  ];
  const service = { list: vi.fn(), revoke: vi.fn(), revokeOthers: vi.fn() };
  const auth = { session: signal({ user: { fullName: 'Ana Ribeiro', email: 'ana@demo.test' } }), changePassword: vi.fn(), logout: vi.fn() };

  beforeEach(() => {
    Object.values(service).forEach((fn) => fn.mockReset());
    auth.changePassword.mockReset();
    auth.logout.mockReset();
    service.list.mockReturnValue(of(sessions));
  });

  async function render() {
    TestBed.configureTestingModule({
      imports: [AccountPage],
      providers: [
        { provide: SessionsService, useValue: service },
        { provide: AuthService, useValue: auth },
        { provide: MatSnackBar, useValue: { open: vi.fn() } },
      ],
    });
    const fixture = TestBed.createComponent(AccountPage);
    fixture.detectChanges();
    await fixture.whenStable();
    return { fixture, element: fixture.nativeElement as HTMLElement };
  }

  function type(element: HTMLElement, name: string, value: string): void {
    const input = element.querySelector<HTMLInputElement>(`input[formcontrolname="${name}"]`)!;
    input.value = value;
    input.dispatchEvent(new Event('input'));
  }

  it('lista as sessões, marca a atual e encerra outra', async () => {
    service.revoke.mockReturnValue(of(undefined));
    const { element } = await render();

    const items = element.querySelectorAll('[data-testid="session-item"]');
    expect(items.length).toBe(2);
    expect(items[0].textContent).toContain('Esta sessão');
    expect(items[1].textContent).toContain('198.51.100.x');

    element.querySelector<HTMLButtonElement>('button[aria-label="Encerrar sessão Firefox no Android"]')!.click();
    expect(service.revoke).toHaveBeenCalledWith('s-2');
    expect(service.list).toHaveBeenCalledTimes(2);
  });

  it('sair pela sessão atual faz logout; "encerrar todas as outras" chama a API', async () => {
    service.revokeOthers.mockReturnValue(of({ revoked: 1 }));
    const { element } = await render();

    element.querySelector<HTMLButtonElement>('button[aria-label="Encerrar sessão Chrome no Windows"]')!.click();
    expect(auth.logout).toHaveBeenCalled();

    element.querySelector<HTMLButtonElement>('[data-testid="revoke-others"]')!.click();
    expect(service.revokeOthers).toHaveBeenCalled();
  });

  it('troca a senha validando política e confirmação', async () => {
    auth.changePassword.mockReturnValue(of({}));
    const { fixture, element } = await render();

    type(element, 'currentPassword', 'SenhaAtual2026');
    type(element, 'newPassword', 'curta');
    type(element, 'confirmation', 'curta');
    element.querySelector<HTMLButtonElement>('button[type="submit"]')!.click();
    expect(auth.changePassword).not.toHaveBeenCalled();

    type(element, 'newPassword', 'SenhaNova2027');
    type(element, 'confirmation', 'SenhaNova2027');
    element.querySelector<HTMLButtonElement>('button[type="submit"]')!.click();
    fixture.detectChanges();
    expect(auth.changePassword).toHaveBeenCalledWith('SenhaAtual2026', 'SenhaNova2027');
  });

  it('mostra o erro de senha atual incorreta', async () => {
    auth.changePassword.mockReturnValue(throwError(() => new ApiError(422, 'Regra', 'Senha atual incorreta.')));
    const { fixture, element } = await render();

    type(element, 'currentPassword', 'Errada12345');
    type(element, 'newPassword', 'SenhaNova2027');
    type(element, 'confirmation', 'SenhaNova2027');
    element.querySelector<HTMLButtonElement>('button[type="submit"]')!.click();
    fixture.detectChanges();

    expect(element.querySelector('[data-testid="password-error"]')?.textContent).toContain('Senha atual incorreta');
  });
});
