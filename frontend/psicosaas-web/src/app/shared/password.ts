/** Mesma política de senha da API (ASP.NET Core Identity): 10+ caracteres, maiúscula, minúscula e número. */
export const PASSWORD_PATTERN = /^(?=.*[a-z])(?=.*[A-Z])(?=.*\d).{10,}$/;
