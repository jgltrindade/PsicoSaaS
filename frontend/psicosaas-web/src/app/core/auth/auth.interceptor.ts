import { HttpErrorResponse, HttpInterceptorFn, HttpRequest } from '@angular/common/http';
import { inject } from '@angular/core';
import { catchError, switchMap, throwError } from 'rxjs';

import { AuthService, SKIP_AUTH_REFRESH } from './auth.service';

/**
 * Anexa o access token às chamadas da API e, ao receber 401, renova a sessão uma única vez
 * e repete a requisição. Se a renovação falhar, encerra a sessão local.
 */
export const authInterceptor: HttpInterceptorFn = (req, next) => {
  if (!isApiRequest(req)) {
    return next(req);
  }

  const auth = inject(AuthService);
  const token = auth.getAccessToken();
  const outgoing = token ? withBearer(req, token) : req;

  if (req.context.get(SKIP_AUTH_REFRESH)) {
    return next(outgoing);
  }

  return next(outgoing).pipe(
    catchError((error: unknown) => {
      if (!(error instanceof HttpErrorResponse) || error.status !== 401 || !token) {
        return throwError(() => error);
      }

      return auth.refresh().pipe(
        catchError(() => {
          auth.handleSessionExpired();
          return throwError(() => error);
        }),
        switchMap((response) => next(withBearer(req, response.accessToken))),
      );
    }),
  );
};

function isApiRequest(req: HttpRequest<unknown>): boolean {
  return req.url.startsWith('/api/');
}

function withBearer(req: HttpRequest<unknown>, token: string): HttpRequest<unknown> {
  return req.clone({ setHeaders: { Authorization: `Bearer ${token}` } });
}
