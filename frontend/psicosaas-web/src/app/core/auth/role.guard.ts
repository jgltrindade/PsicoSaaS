import { inject } from '@angular/core';
import { CanActivateFn, Router } from '@angular/router';

import { OrganizationRole } from './auth.models';
import { AuthService } from './auth.service';

/**
 * Permite a navegação apenas para quem tem ao menos um dos papéis na organização ativa.
 * Conveniência de UX: a API aplica a mesma regra e é a fonte final da autorização.
 */
export function roleGuard(...roles: OrganizationRole[]): CanActivateFn {
  return () => (inject(AuthService).hasAnyRole(...roles) ? true : inject(Router).createUrlTree(['/']));
}
