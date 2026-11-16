import { AuthResponse, Session } from './auth.models';

/** Dados fictícios usados apenas em testes unitários. */
export function fakeSession(overrides: Partial<Session> = {}): Session {
  const organization = {
    id: 'org-a',
    name: 'Consultório Teste',
    type: 'Individual' as const,
    roles: ['Owner' as const, 'Psychologist' as const],
  };

  return {
    user: { id: 'user-1', fullName: 'Pessoa Teste', email: 'teste@demo.psicosaas.test' },
    activeOrganization: organization,
    organizations: [organization],
    ...overrides,
  };
}

export function fakeAuthResponse(accessToken = 'access-token-1', session = fakeSession()): AuthResponse {
  return { accessToken, accessTokenExpiresAtUtc: '2030-01-01T00:00:00Z', session };
}
