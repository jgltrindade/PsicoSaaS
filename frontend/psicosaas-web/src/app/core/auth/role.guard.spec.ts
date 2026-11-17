import { TestBed } from '@angular/core/testing';
import { ActivatedRouteSnapshot, provideRouter, RouterStateSnapshot, UrlTree } from '@angular/router';

import { OrganizationRole } from './auth.models';
import { AuthService } from './auth.service';
import { roleGuard } from './role.guard';

describe('roleGuard', () => {
  function run(currentRoles: OrganizationRole[], ...allowed: OrganizationRole[]) {
    TestBed.configureTestingModule({
      providers: [
        provideRouter([]),
        { provide: AuthService, useValue: { hasAnyRole: (...roles: OrganizationRole[]) => roles.some((r) => currentRoles.includes(r)) } },
      ],
    });
    return TestBed.runInInjectionContext(() =>
      roleGuard(...allowed)({} as ActivatedRouteSnapshot, { url: '/equipe' } as RouterStateSnapshot),
    );
  }

  it('permite quem tem um dos papéis exigidos', () => {
    expect(run(['ClinicAdmin'], 'Owner', 'ClinicAdmin')).toBe(true);
  });

  it('redireciona para o início quem não tem o papel', () => {
    const result = run(['Receptionist', 'Financial'], 'Owner', 'ClinicAdmin');
    expect(result).toBeInstanceOf(UrlTree);
    expect((result as UrlTree).toString()).toBe('/');
  });
});
