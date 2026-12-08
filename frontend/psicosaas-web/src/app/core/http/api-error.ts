import { HttpErrorResponse } from '@angular/common/http';

/** Erro normalizado a partir de Problem Details (RFC 9457) retornado pela API. */
export class ApiError extends Error {
  constructor(
    readonly status: number,
    readonly title: string,
    readonly detail: string,
    readonly fieldErrors: Readonly<Record<string, readonly string[]>> = {},
    /** Código estável da regra de negócio (extensão "code" do Problem Details), quando houver. */
    readonly code: string | null = null,
  ) {
    super(detail);
    this.name = 'ApiError';
  }

  /** Mensagem principal para exibição ao usuário. */
  get userMessage(): string {
    const firstFieldError = Object.values(this.fieldErrors).flat()[0];
    return firstFieldError && this.status === 400 ? firstFieldError : this.detail;
  }
}

interface ProblemDetailsBody {
  title?: string;
  detail?: string;
  errors?: Record<string, string[]>;
  code?: string;
}

const GENERIC_MESSAGES: Record<number, string> = {
  0: 'Não foi possível conectar ao servidor. Verifique se a API está em execução.',
  401: 'Sua sessão expirou. Entre novamente.',
  403: 'Você não tem permissão para realizar esta operação.',
  404: 'Recurso não encontrado.',
  429: 'Muitas tentativas em pouco tempo. Aguarde um instante e tente novamente.',
};

const DEFAULT_MESSAGE = 'Ocorreu um erro inesperado. Tente novamente.';

export function toApiError(error: unknown): ApiError {
  if (error instanceof ApiError) {
    return error;
  }

  if (error instanceof HttpErrorResponse) {
    const body = isProblemDetails(error.error) ? error.error : {};
    const fallback = GENERIC_MESSAGES[error.status] ?? DEFAULT_MESSAGE;
    // Para 429 e falhas de rede, a mensagem local é mais útil do que a do servidor.
    const detail = error.status === 0 || error.status === 429 ? fallback : (body.detail ?? fallback);
    return new ApiError(error.status, body.title ?? 'Erro', detail, normalizeFieldErrors(body.errors), body.code ?? null);
  }

  return new ApiError(-1, 'Erro', DEFAULT_MESSAGE);
}

function isProblemDetails(value: unknown): value is ProblemDetailsBody {
  return typeof value === 'object' && value !== null;
}

/** A API usa nomes em PascalCase nas chaves de validação; o formulário usa camelCase. */
function normalizeFieldErrors(errors: Record<string, string[]> | undefined): Record<string, string[]> {
  if (!errors) {
    return {};
  }

  return Object.fromEntries(
    Object.entries(errors).map(([key, messages]) => [key.charAt(0).toLowerCase() + key.slice(1), messages]),
  );
}
