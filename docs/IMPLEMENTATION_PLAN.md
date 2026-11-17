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

## Fase 1 — Fundação, autenticação, multi-tenancy e proteção local ✅

Pré-requisito: MySQL 8.4 instalado e banco/usuário criados (ver README).

- ✅ 1a. `AppDbContext` (Identity + domínio) no MySQL; `Organization`, `OrganizationMembership`,
  `OrganizationMembershipRole` (papéis múltiplos por associação), `AuditLog`, `RefreshToken`.
- ✅ 1a. ASP.NET Core Identity (`IdentityUserContext<ApplicationUser, Guid>`), mensagens em pt-BR,
  bloqueio após 5 tentativas.
- ✅ 1a. JWT (15 min, só em memória no Angular) + refresh token em cookie HttpOnly/Secure/SameSite=Strict,
  hash SHA-256 no banco, rotação, detecção de reuso (revoga a cadeia) e revogação no logout.
- ✅ 1a. Endpoints `register-organization`, `login`, `refresh`, `logout`, `me`; `GET /organizations`,
  `GET /organizations/current`, `POST /organizations/switch`. Rate limiting nos endpoints de auth.
- ✅ 1a. Migration `InitialIdentityAndTenancy` (chaves alternativas `(OrganizationId, Id)` e
  `(OrganizationId, UserId)`; FK composta dos papéis) e seed de Development com dados fictícios.
- ✅ 1b. `ITenantContext` scoped resolvido no `OnTokenValidated` do JWT, revalidando a associação no
  banco a cada requisição; papéis carregados do banco (não do token).
- ✅ 1b. Filtro global nomeado `Tenant` em toda entidade `ITenantOwned`; validação em `SaveChanges`
  (inclusão, alteração e exclusão só na organização ativa).
- ✅ 1b. Data Protection com DPAPI; `IClinicalDataProtector` (`ClinicalText.v1`, `AudioFile.v1`).
- ✅ 1b. Auditoria de metadados (`organization.registered`, `auth.login`, `organization.switched`).
- ✅ 1b. Problem Details com mensagens em pt-BR; violação de tenant responde 404.
- ✅ 1b. Angular: login, cadastro de organização, `AuthService` (signals), interceptors de auth/refresh
  (single-flight) e de erros, `authGuard`/`guestGuard`, layout com troca de organização e logout.
- ✅ Testes unitários: criptografia (round-trip, adulteração, purposes e key ring distintos), domínio, tokens.
- ✅ Testes de integração escritos: fluxo de auth (cadastro, login, lockout, rotação/reuso, logout) e
  isolamento (listagem, troca, token forjado, associação desativada, filtros e bloqueio de escrita).
- ✅ MySQL 8.4.9: bancos `psicosaas`/`psicosaas_test` e usuário `psicosaas_app` criados; migration aplicada.
- ✅ Fluxo validado no navegador (Angular via proxy → API → MySQL): login com usuário demo, sessão
  restaurada após reload pelo cookie HttpOnly (sem `document.cookie`, `localStorage` ou
  `sessionStorage`), troca para a clínica (papéis mudam para Psychologist), logout e bloqueio após reload.

**Resultados verificados em 16/11/2026:**

| Comando | Resultado |
|---|---|
| `dotnet build PsicoSaaS.sln` | OK — 0 avisos, 0 erros |
| `dotnet ef database update` | Migration `InitialIdentityAndTenancy` aplicada |
| `dotnet test` | 42/42 aprovados (23 unitários/pipeline + 19 de integração com MySQL) |
| `npm run build` | OK |
| `npm run test:ci` | 20/20 aprovados |

## Fase 2 — Pacientes e equipe ✅

- ✅ Domínio: `Patient` (dados administrativos; CPF e telefone normalizados e validados), 
  `PatientProfessionalAssignment` (vínculo com histórico/reativação), `OrganizationMembership.SetRoles`.
- ✅ Migration `AddPatientsAndAssignments`: chave alternativa `(OrganizationId, Id)` em pacientes, FK composta
  do vínculo para o paciente e para a associação `(OrganizationId, UserId)` do profissional, CPF único por organização.
- ✅ Matriz de acesso central (`AccessRules`, ver ADR-009) + políticas por papel na API.
- ✅ `GET/POST /api/patients`, `GET/PUT /api/patients/{id}`, `POST/DELETE /api/patients/{id}/assignments`,
  com busca (nome/telefone), filtro de situação e paginação (máx. 100).
- ✅ `GET/POST /api/team/members`, `PUT .../roles`, `POST .../activate|deactivate`, `GET /api/team/professionals`;
  convite simulado (ADR-010); última pessoa proprietária protegida; só Owner concede/retira Owner.
- ✅ Respostas 401/403/404 sem corpo agora saem como Problem Details em pt-BR.
- ✅ Seed de Development com pacientes fictícios (sem CPF) nas duas organizações.
- ✅ Angular: lista com busca/filtro/paginação, cadastro/edição (formulário reativo reutilizável), detalhe com
  vínculos, tela de equipe com diálogo de membro/papéis, `roleGuard` e menu filtrado por papel.
- ✅ Corrigido: leitura de `DateOnly` no provedor Oracle (conversor, ver ADR-001).
- ✅ Validado no navegador: recepção lista/cadastra (CPF inválido bloqueado), vincula psicólogo; `/equipe` bloqueada
  para recepção; psicólogo vê só os 3 pacientes vinculados; proprietária vê a equipe e adiciona membro.

**Resultados verificados em 16/11/2026:**

| Comando | Resultado |
|---|---|
| `dotnet build PsicoSaaS.sln` | OK — 0 avisos, 0 erros |
| `dotnet ef database update` | Migration `AddPatientsAndAssignments` aplicada |
| `dotnet test` | 88/88 aprovados (inclui RBAC, isolamento entre tenants e FK composta no banco) |
| `npm run build` | OK |
| `npm run test:ci` | 42/42 aprovados |

**Próxima tarefa:** Fase 3 — consultas (status, cancelar/concluir), bloqueio de sobreposição por profissional,
FKs compostas para paciente/profissional, visões de dia/semana/mês e formulário de consulta.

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
