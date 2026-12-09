import { BreakpointObserver } from '@angular/cdk/layout';
import { computed, signal } from '@angular/core';
import { TestBed } from '@angular/core/testing';
import { provideRouter } from '@angular/router';
import { of } from 'rxjs';

import { OrganizationRole, Session } from '../auth/auth.models';
import { AuthService } from '../auth/auth.service';
import { ShellComponent } from './shell.component';

describe('ShellComponent', () => {
  const session: Session = {
    user: { id: 'u-1', fullName: 'Carla Souza Mendes', email: 'carla@exemplo.test' },
    activeOrganization: { id: 'o-1', name: 'Clínica Teste', type: 'Clinic', roles: ['Owner', 'ClinicAdmin'] },
    organizations: [{ id: 'o-1', name: 'Clínica Teste', type: 'Clinic', roles: ['Owner', 'ClinicAdmin'] }],
  };

  async function render(handset = false, roles: OrganizationRole[] = session.activeOrganization.roles) {
    const state = signal<Session | null>(session);
    const auth = {
      session: state.asReadonly(),
      activeOrganization: computed(() => state()?.activeOrganization ?? null),
      hasAnyRole: (...wanted: OrganizationRole[]) => wanted.some((r) => roles.includes(r)),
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
    const nav = () => element.querySelector<HTMLElement>('#menu-principal')!;
    const labels = () => Array.from(nav().querySelectorAll('a')).map((a) => a.textContent?.trim());
    return { fixture, element, nav, labels };
  }

  it('no desktop, mostra a organização, as iniciais e todos os links do papel na barra', async () => {
    const { element, nav, labels } = await render();

    expect(nav().hidden).toBe(false);
    expect(element.querySelector('button[aria-label="Abrir menu"]')).toBeNull();
    expect(labels()).toEqual(['Início', 'Agenda', 'Pacientes', 'Financeiro', 'Equipe', 'Configurações', 'Auditoria']);
    expect(element.querySelector('[data-testid="active-organization"]')?.textContent?.trim()).toBe('Clínica Teste');
    expect(element.querySelector('.shell__avatar')?.textContent?.trim()).toBe('CM');
  });

  it('esconde da barra os links que o papel não pode abrir', async () => {
    const { labels } = await render(false, ['Psychologist']);

    expect(labels()).toEqual(['Início', 'Agenda', 'Pacientes']);
  });

  it('no celular, os links ficam num painel aberto pelo botão de menu', async () => {
    const { fixture, element, nav } = await render(true);
    const toggle = element.querySelector<HTMLButtonElement>('button[aria-controls="menu-principal"]')!;

    expect(toggle.getAttribute('aria-label')).toBe('Abrir menu');
    expect(toggle.getAttribute('aria-expanded')).toBe('false');
    expect(nav().hidden).toBe(true);

    toggle.click();
    fixture.detectChanges();

    expect(toggle.getAttribute('aria-label')).toBe('Fechar menu');
    expect(toggle.getAttribute('aria-expanded')).toBe('true');
    expect(nav().hidden).toBe(false);

    nav().querySelector<HTMLAnchorElement>('a')!.click();
    fixture.detectChanges();
    expect(nav().hidden).toBe(true);
  });
});
