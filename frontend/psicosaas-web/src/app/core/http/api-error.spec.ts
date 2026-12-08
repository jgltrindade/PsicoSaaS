import { HttpErrorResponse } from '@angular/common/http';

import { ApiError, toApiError } from './api-error';

describe('toApiError', () => {
  it('usa o detail do Problem Details retornado pela API', () => {
    const error = toApiError(
      new HttpErrorResponse({ status: 401, error: { title: 'Não autenticado', detail: 'E-mail ou senha inválidos.' } }),
    );

    expect(error).toBeInstanceOf(ApiError);
    expect(error.status).toBe(401);
    expect(error.userMessage).toBe('E-mail ou senha inválidos.');
  });

  it('expõe erros de validação com chaves em camelCase', () => {
    const error = toApiError(
      new HttpErrorResponse({
        status: 400,
        error: { title: 'Dados inválidos.', detail: 'Revise os campos informados.', errors: { Email: ['Informe um e-mail válido.'] } },
      }),
    );

    expect(error.fieldErrors).toEqual({ email: ['Informe um e-mail válido.'] });
    expect(error.userMessage).toBe('Informe um e-mail válido.');
  });

  it('preserva o código da regra de negócio enviado na extensão code', () => {
    const error = toApiError(
      new HttpErrorResponse({ status: 422, error: { title: 'Regra', detail: 'Lembrete repetido.', code: 'whatsapp.reminder-duplicated' } }),
    );

    expect(error.code).toBe('whatsapp.reminder-duplicated');
    expect(toApiError(new HttpErrorResponse({ status: 404, error: { detail: 'Não encontrado.' } })).code).toBeNull();
  });

  it('traduz falha de conexão e excesso de tentativas', () => {
    expect(toApiError(new HttpErrorResponse({ status: 0 })).userMessage).toContain('Não foi possível conectar');
    expect(toApiError(new HttpErrorResponse({ status: 429, error: 'Too Many Requests' })).userMessage).toContain(
      'Muitas tentativas',
    );
  });
});
