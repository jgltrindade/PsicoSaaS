import { LOGIN_SCENES, pickLoginScene } from './login-scenes';

describe('pickLoginScene', () => {
  it('tem 8 cenas distintas', () => {
    expect(LOGIN_SCENES.length).toBe(8);
    expect(new Set(LOGIN_SCENES).size).toBe(LOGIN_SCENES.length);
  });

  it('mapeia o sorteio para a cena correspondente, inclusive nos extremos', () => {
    expect(pickLoginScene(() => 0)).toBe('consultorio');
    expect(pickLoginScene(() => 0.999999)).toBe('escritorio');
    expect(pickLoginScene(() => 1)).toBe('escritorio'); // defensivo: fora do intervalo esperado
    expect(pickLoginScene(() => -0.5)).toBe('consultorio');
  });

  it('todas as cenas podem ser sorteadas', () => {
    const drawn = new Set(LOGIN_SCENES.map((_, i) => pickLoginScene(() => (i + 0.5) / LOGIN_SCENES.length)));
    expect([...drawn]).toEqual([...LOGIN_SCENES]);
  });

  it('usa Math.random por padrão', () => {
    const spy = vi.spyOn(Math, 'random').mockReturnValue(0.3);
    expect(pickLoginScene()).toBe(LOGIN_SCENES[2]);
    spy.mockRestore();
  });
});
