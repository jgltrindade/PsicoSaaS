import { TestBed } from '@angular/core/testing';
import { Router, provideRouter } from '@angular/router';
import { of, throwError } from 'rxjs';

import { ApiError } from '../../core/http/api-error';
import { ForgotPasswordPage } from './forgot-password/forgot-password.page';
import { PasswordResetService } from './password-reset.service';
import { ResetPasswordPage } from './reset-password/reset-password.page';

describe('Recuperação de senha', () => {
  const requestReset = vi.fn();
  const resetPassword = vi.fn();

  beforeEach(() => {
    requestReset.mockReset();
    resetPassword.mockReset();
  });

  function configure(): void {
    TestBed.configureTestingModule({
      providers: [provideRouter([]), { provide: PasswordResetService, useValue: { requestReset, resetPassword } }],
    });
  }

  function type(element: HTMLElement, selector: string, value: string): void {
    const input = element.querySelector<HTMLInputElement>(selector)!;
    input.value = value;
    input.dispatchEvent(new Event('input'));
  }

  it('ForgotPasswordPage mostra a mesma confirmação neutra após enviar', async () => {
    requestReset.mockReturnValue(of(undefined));
    configure();
    const fixture = TestBed.createComponent(ForgotPasswordPage);
    fixture.detectChanges();
    const element = fixture.nativeElement as HTMLElement;

    type(element, 'input[type="email"]', ' ana@demo.psicosaas.test ');
    element.querySelector<HTMLButtonElement>('button[type="submit"]')!.click();
    fixture.detectChanges();

    expect(requestReset).toHaveBeenCalledWith('ana@demo.psicosaas.test');
    expect(element.querySelector('[data-testid="forgot-sent"]')?.textContent).toContain('Se houver uma conta');
  });

  async function renderReset(uid?: string, token?: string) {
    configure();
    const fixture = TestBed.createComponent(ResetPasswordPage);
    if (uid) fixture.componentRef.setInput('uid', uid);
    if (token) fixture.componentRef.setInput('token', token);
    fixture.detectChanges();
    await fixture.whenStable();
    return { fixture, element: fixture.nativeElement as HTMLElement };
  }

  it('ResetPasswordPage sem uid/token avisa que o link está incompleto', async () => {
    const { element } = await renderReset();
    expect(element.querySelector('[data-testid="reset-invalid-link"]')).not.toBeNull();
    expect(element.querySelector('form')).toBeNull();
  });

  it('ResetPasswordPage valida a política e a confirmação antes de enviar', async () => {
    const { fixture, element } = await renderReset('u-1', 'tok');
    type(element, 'input[formcontrolname="password"]', 'curta');
    type(element, 'input[formcontrolname="confirmation"]', 'outra');
    element.querySelector<HTMLButtonElement>('button[type="submit"]')!.click();
    fixture.detectChanges();

    expect(resetPassword).not.toHaveBeenCalled();
    expect(element.textContent).toContain('Use 10+ caracteres');
  });

  it('ResetPasswordPage envia a nova senha e volta ao login com aviso', async () => {
    resetPassword.mockReturnValue(of(undefined));
    const { fixture, element } = await renderReset('u-1', 'tok');
    const navigate = vi.spyOn(TestBed.inject(Router), 'navigate').mockResolvedValue(true);

    type(element, 'input[formcontrolname="password"]', 'NovaSenha2027');
    type(element, 'input[formcontrolname="confirmation"]', 'NovaSenha2027');
    element.querySelector<HTMLButtonElement>('button[type="submit"]')!.click();
    fixture.detectChanges();

    expect(resetPassword).toHaveBeenCalledWith('u-1', 'tok', 'NovaSenha2027');
    expect(navigate).toHaveBeenCalledWith(['/login'], { queryParams: { reset: '1' } });
  });

  it('ResetPasswordPage mostra o erro de link expirado vindo da API', async () => {
    resetPassword.mockReturnValue(throwError(() => new ApiError(422, 'Regra', 'Link de redefinição inválido ou expirado. Solicite um novo.')));
    const { fixture, element } = await renderReset('u-1', 'tok');

    type(element, 'input[formcontrolname="password"]', 'NovaSenha2027');
    type(element, 'input[formcontrolname="confirmation"]', 'NovaSenha2027');
    element.querySelector<HTMLButtonElement>('button[type="submit"]')!.click();
    fixture.detectChanges();

    expect(element.querySelector('[data-testid="reset-error"]')?.textContent).toContain('expirado');
  });
});
