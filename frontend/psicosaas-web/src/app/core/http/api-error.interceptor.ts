import { HttpInterceptorFn } from '@angular/common/http';
import { catchError, throwError } from 'rxjs';

import { toApiError } from './api-error';

/**
 * Converte qualquer erro HTTP em {@link ApiError}, para que componentes exibam mensagens
 * padronizadas. Não registra corpo de requisição/resposta no console (pode conter dados sensíveis).
 */
export const apiErrorInterceptor: HttpInterceptorFn = (req, next) =>
  next(req).pipe(catchError((error: unknown) => throwError(() => toApiError(error))));
