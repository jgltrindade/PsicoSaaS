/**
 * Ilustrações de fundo do login (originais, em public/images/login/{cena}.svg). A cada acesso à página uma
 * cena é sorteada; só a sorteada é baixada. Ao incluir uma cena, acrescente-a também em $login-scenes
 * (auth-page.scss).
 */
export const LOGIN_SCENES = [
  'consultorio',
  'escuta',
  'jardim',
  'infantil',
  'grupo',
  'recepcao',
  'noite',
  'escritorio',
] as const;

export type LoginScene = (typeof LOGIN_SCENES)[number];

/** Sorteia uma cena; `random` (0 ≤ x < 1) é injetável para testes. */
export function pickLoginScene(random: () => number = Math.random): LoginScene {
  const index = Math.floor(random() * LOGIN_SCENES.length);
  return LOGIN_SCENES[Math.min(Math.max(index, 0), LOGIN_SCENES.length - 1)];
}
