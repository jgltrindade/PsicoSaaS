import { BreakpointObserver } from '@angular/cdk/layout';
import { computed, signal } from '@angular/core';
import { TestBed } from '@angular/core/testing';
import { provideRouter } from '@angular/router';
import { of } from 'rxjs';

import { OrganizationRole, Session } from '../auth/auth.models';
import { AuthService } from '../auth/auth.service';
import { SIDENAV_COLLAPSED_KEY, ShellComponent } from './shell.component';

describe('ShellComponent', () => {
  const session: Session = {
    user: { id: 'u-1', fullName: 'Carla Mendes', email: 'carla@exemplo.test' },
    activeOrganization: { id: 'o-1', name: 'Clínica Teste', type: 'Clinic', roles: ['Owner', 'ClinicAdmin'] },
    organizations: [{ id: 'o-1', name: 'Clínica Teste', type: 'Clinic', roles: ['Owner', 'ClinicAdmin'] }],
  };

  beforeEach(() => localStorage.removeItem(SIDENAV_COLLAPSED_KEY));
  afterEach(() => localStorage.removeItem(SIDENAV_COLLAPSED_KEY));

  async function render(handset = false) {
    const state = signal<Session | null>(session);
    const auth = {
      session: state.asReadonly(),
      activeOrganization: computed(() => state()?.activeOrganization ?? null),
      hasAnyRole: (...roles: OrganizationRole[]) => roles.some((r) => session.activeOrganization.roles.includes(r)),
      switchOrganization: () => of(session),
      logout: () => Promise.resolve(),
    };

    await TestBed.configureTestingModule({
      imports: [ShellComponent],
      providers: [
        provideRouter([]),
        { provide: AuthService, useValue: auth },
        { provide: BreakpointObserver, useValue: { observe: () => of({ matches: handset, breakpoints: {} }) } },
      ],
    }).compileComponents();

    const fixture = TestBed.createComponent(ShellComponent);
    fixture.detectChanges();
    await fixture.whenStable();
    const element = fixture.nativeElement as HTMLElement;
    return { fixture, element, sidenav: () => element.querySelector<HTMLElement>('.shell__sidenav')! };
  }

  it('no desktop, recolhe e expande a barra lateral mantendo os rótulos acessíveis', async () => {
    const { fixture, element, sidenav } = await render();
    const toggle = element.querySelector<HTMLButtonElement>('[data-testid="toggle-sidenav"]')!;

    expect(sidenav().classList).not.toContain('shell__sidenav--collapsed');
    expect(toggle.getAttribute('aria-expanded')).toBe('true');
    expect(toggle.getAttribute('aria-label')).toBe('Recolher menu');

    toggle.click();
    fixture.detectChanges();

    expect(sidenav().classList).toContain('shell__sidenav--collapsed');
    expect(toggle.getAttribute('aria-expanded')).toBe('false');
    expect(toggle.getAttribute('aria-label')).toBe('Expandir menu');
    expect(localStorage.getItem(SIDENAV_COLLAPSED_KEY)).toBe('true');
    // Recolhida, cada link continua com o nome visível para leitores de tela (rótulo apenas oculto visualmente).
    const links = Array.from(element.querySelectorAll<HTMLAnchorElement>('a[mat-list-item]'));
    expect(links.map((a) => a.textContent?.trim())).toEqual(
      expect.arrayContaining([expect.stringContaining('Início'), expect.stringContaining('Configurações')]),
    );

    toggle.click();
    fixture.detectChanges();
    expect(sidenav().classList).not.toContain('shell__sidenav--collapsed');
    expect(localStorage.getItem(SIDENAV_COLLAPSED_KEY)).toBe('false');
  });

  it('restaura a preferência de barra recolhida salva no navegador', async () => {
    localStorage.setItem(SIDENAV_COLLAPSED_KEY, 'true');
    const { sidenav } = await render();

    expect(sidenav().classList).toContain('shell__sidenav--collapsed');
  });

  it('no celular, usa o menu sobreposto e não oferece o modo recolhido', async () => {
    localStorage.setItem(SIDENAV_COLLAPSED_KEY, 'true');
    const { element, sidenav } = await render(true);

    expect(element.querySelector('button[aria-label="Abrir menu"]')).not.toBeNull();
    expect(element.querySelector('[data-testid="toggle-sidenav"]')).toBeNull();
    expect(sidenav().classList).not.toContain('shell__sidenav--collapsed');
  });
});
