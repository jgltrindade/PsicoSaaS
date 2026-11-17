import { TestBed } from '@angular/core/testing';
import { provideRouter, Router } from '@angular/router';
import { of, throwError } from 'rxjs';

import { fakeSession } from '../../../core/auth/auth-test-data';
import { AuthService } from '../../../core/auth/auth.service';
import { ApiError } from '../../../core/http/api-error';
import { LOGIN_SCENES } from './login-scenes';
import { LoginPage } from './login.page';

describe('LoginPage', () => {
  const login = vi.fn();

  beforeEach(async () => {
    login.mockReset();
    await TestBed.configureTestingModule({
      imports: [LoginPage],
      providers: [provideRouter([]), { provide: AuthService, useValue: { login } }],
    }).compileComponents();
  });

  function render() {
    const fixture = TestBed.createComponent(LoginPage);
    fixture.detectChanges();
    const element = fixture.nativeElement as HTMLElement;
    return { fixture, element };
  }

  function fill(element: HTMLElement, email: string, password: string): void {
    const emailInput = element.querySelector<HTMLInputElement>('input[type="email"]')!;
    const passwordInput = element.querySelector<HTMLInputElement>('input[autocomplete="current-password"]')!;
    emailInput.value = email;
    emailInput.dispatchEvent(new Event('input'));
    passwordInput.value = password;
    passwordInput.dispatchEvent(new Event('input'));
  }

  it('sorteia uma ilustração de fundo a cada acesso à página', () => {
    const random = vi.spyOn(Math, 'random').mockReturnValueOnce(0.1).mockReturnValueOnce(0.95);

    const first = render().element.querySelector('[data-testid="login-page"]');
    const second = render().element.querySelector('[data-testid="login-page"]');

    expect(first?.getAttribute('data-scene')).toBe(LOGIN_SCENES[0]);
    expect(second?.getAttribute('data-scene')).toBe(LOGIN_SCENES[7]);
    expect(first?.classList).toContain('auth-page--illustrated');
    random.mockRestore();
  });

  it('não chama a API com formulário inválido e exibe mensagens de validação', async () => {
    const { fixture, element } = render();

    element.querySelector<HTMLButtonElement>('button[type="submit"]')!.click();
    await fixture.whenStable();

    expect(login).not.toHaveBeenCalled();
    expect(element.textContent).toContain('Informe o e-mail.');
    expect(element.textContent).toContain('Informe a senha.');
  });

  it('envia as credenciais e navega para a página inicial', async () => {
    login.mockReturnValue(of(fakeSession()));
    const navigate = vi.spyOn(TestBed.inject(Router), 'navigateByUrl').mockResolvedValue(true);
    const { fixture, element } = render();

    fill(element, 'teste@demo.psicosaas.test', 'Senha12345');
    element.querySelector<HTMLButtonElement>('button[type="submit"]')!.click();
    await fixture.whenStable();

    expect(login).toHaveBeenCalledWith({ email: 'teste@demo.psicosaas.test', password: 'Senha12345' });
    expect(navigate).toHaveBeenCalledWith('/');
  });

  it('exibe a mensagem de erro da API em região acessível', async () => {
    login.mockReturnValue(throwError(() => new ApiError(401, 'Não autenticado', 'E-mail ou senha inválidos.')));
    const { fixture, element } = render();

    fill(element, 'teste@demo.psicosaas.test', 'senha-errada');
    element.querySelector<HTMLButtonElement>('button[type="submit"]')!.click();
    await fixture.whenStable();
    fixture.detectChanges();

    const alert = element.querySelector('[role="alert"][data-testid="login-error"]');
    expect(alert?.textContent).toContain('E-mail ou senha inválidos.');
  });
});
