# Plano de implementação — PsicoSaaS

Legenda: ✅ concluído · 🔄 em andamento · ⏳ pendente

Cada fase termina com build e testes executados, este arquivo atualizado e a lista do que está
pronto e do que continua pendente. Decisões técnicas em [architecture-decisions.md](architecture-decisions.md).

## Fase 0 — Inspeção e estrutura ✅

- ✅ Inspeção do repositório (apenas `docs/` e `prompts/`) e do ambiente local.
- ✅ Verificação de compatibilidade de versões (ADR-001 a ADR-004).
- ✅ `global.json` (SDK 10.0.404, runner MTP), `Directory.Build.props`, `Directory.Packages.props` (CPM).
- ✅ Solution `PsicoSaaS.sln` com `Domain`, `Application`, `Infrastructure`, `Api` e `Tests`.
- ✅ Pacotes EF Core 10.0.15 + `MySql.EntityFrameworkCore` 10.0.12 + Identity EF restaurados e compilados.
- ✅ API mínima: Problem Details, OpenAPI + Swagger UI (Development), health check em `/api/health`.
- ✅ Ferramenta local `dotnet-ef` 10.0.15.
- ✅ Teste de integração inicial (`HealthEndpointTests`) com `WebApplicationFactory`.
- ✅ Angular 22.2 + Material 22.2, locale `pt-BR`, moeda BRL, proxy `/api` → API, Vitest.
- ✅ `.gitignore`, `.gitattributes`, `.editorconfig`, `.env.example`, README inicial.

**Resultados verificados em 16/11/2026:**

| Comando | Resultado |
|---|---|
| `dotnet restore` | OK, sem avisos |
| `dotnet build PsicoSaaS.sln` | OK — 0 avisos, 0 erros (`TreatWarningsAsErrors` ativo) |
| `dotnet test` | 1/1 aprovado |
| `npm run build` | OK — bundle inicial 243 kB |
| `npm run test:ci` | 2/2 aprovados |

## Fase 1 — Fundação, autenticação, multi-tenancy e proteção local ⏳

Pré-requisito: MySQL 8.4 instalado e banco/usuário criados (ver README).

- ⏳ 1a. `AppDbContext` no MySQL; `Organization`, `OrganizationMembership`, `OrganizationMembershipRole`.
- ⏳ 1a. ASP.NET Core Identity; JWT + refresh token em cookie HttpOnly (rotação/revogação).
- ⏳ 1a. Endpoints `register-organization`, `login`, `refresh`, `logout`, `me`; `organizations` e `switch`.
- ⏳ 1a. Migration inicial nomeada e seed de Development (dados fictícios, duas organizações).
- ⏳ 1b. `ITenantContext` scoped; query filters nomeados; interceptor de escrita de `OrganizationId`.
- ⏳ 1b. Data Protection com DPAPI; `IClinicalDataProtector` (`ClinicalText.v1`, `AudioFile.v1`).
- ⏳ 1b. Auditoria básica (`AuditLog`) sem conteúdo clínico.
- ⏳ 1b. Angular: tela de login, `AuthService`, interceptors (auth/refresh e erros), guards, layout.
- ⏳ Testes: round-trip texto/bytes, adulteração, isolamento inicial entre tenants, fluxo de auth.

## Fase 2 — Pacientes e equipe ⏳

- ⏳ CRUD de pacientes com busca e paginação; vínculo paciente ↔ psicólogo.
- ⏳ Gestão de membros e papéis; telas de pacientes e equipe.
- ⏳ Testes de RBAC e de isolamento para pacientes.

## Fase 3 — Agenda ⏳

- ⏳ Consultas, status, cancelar/concluir, bloqueio de sobreposição por profissional.
- ⏳ Visões de dia/semana/mês e formulário de consulta.
- ⏳ Testes de sobreposição e de referências entre organizações.

## Fase 4 — Registros clínicos e áudio ⏳

- ⏳ Registro textual criptografado: rascunho, finalização, adendo.
- ⏳ Upload e gravação (MediaRecorder); bytes protegidos em `App_Data/EncryptedAudio`.
- ⏳ Reprodução autorizada; `ITranscriptionService` sem implementação externa.

## Fase 5 — Financeiro ⏳

- ⏳ Cobranças (sem duplicidade por consulta), pagamentos parciais, status derivados, resumo financeiro.

## Fase 6 — WhatsApp ⏳

- ⏳ `IWhatsAppGateway` Demo (`Simulated` + link `wa.me`); adaptador Meta Cloud opcional e desativado.

## Fase 7 — Finalização ⏳

- ⏳ Dashboard por papel, recuperação de senha simulada, acessibilidade, testes de regressão.
- ⏳ README completo; `arquitetura.md`, `api.md`, `seguranca-local.md`.
