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

## Fase 3 — Agenda ✅

Verificação prévia (16/11/2026): git limpo, MySQL `MySQL84` em execução, 2 migrations aplicadas sem mudanças
pendentes, User Secrets presentes, 88/88 testes backend e 42/42 frontend — nenhum impedimento.

- ✅ Domínio `Appointment`: UTC + `EndsAtUtc` persistido, duração 15–240 min, preço `DECIMAL(12,2)` (retrato
  do valor), modalidade Presencial/Online, status `Scheduled/Confirmed/Completed/Cancelled/NoShow` com transições
  validadas (concluir/falta só após o início; encerradas não são editadas; cancelamento exige motivo).
- ✅ Migration `AddAppointments`: AK `(OrganizationId, Id)` (para cobranças/registros), FKs compostas para paciente e
  para a associação `(OrganizationId, UserId)` do profissional, índices por profissional/paciente/horário.
- ✅ Regras: paciente ativo e **vinculado** ao psicólogo; sem sobreposição (agendada/confirmada/concluída ocupam o
  horário) com bloqueio `SELECT … FOR UPDATE` da associação do profissional (ADR-011).
- ✅ Acesso: Owner/ClinicAdmin/Receptionist gerenciam toda a agenda; Financial lê; Psychologist vê e altera só as
  próprias consultas.
- ✅ Endpoints `GET/POST /api/appointments`, `GET/PUT /api/appointments/{id}`, `POST .../confirm|cancel|complete|no-show`,
  `GET /api/patients/{id}/appointments` (histórico paginado).
- ✅ Seed: consultas fictícias em torno da data atual (fuso de São Paulo) nas duas organizações.
- ✅ Angular: agenda dia/semana/mês (grade própria, consultas simultâneas lado a lado), filtro por psicólogo, criação
  ao clicar no horário, diálogo de detalhes com ações de status, formulário com busca de paciente e apenas psicólogos
  vinculados; histórico e "Agendar consulta" no detalhe do paciente. Fuso America/Sao_Paulo via `Intl`, sem bibliotecas.
- ✅ Corrigido durante a validação: `toObservable()` fora do contexto de injeção na agenda (NG0203) — teste de página
  adicionado; títulos com capitalização indevida ("De Novembro").
- ✅ Validado no navegador (proprietária da clínica): semana com consultas nos horários corretos, conflito bloqueado com
  mensagem, agendamento a partir do horário clicado, cancelamento com motivo, visão mensal e histórico do paciente.

**Resultados verificados em 16/11/2026:**

| Comando | Resultado |
|---|---|
| `dotnet build PsicoSaaS.sln` | OK — 0 avisos, 0 erros |
| `dotnet ef database update` | Migration `AddAppointments` aplicada |
| `dotnet test` | 107/107 aprovados (inclui concorrência: 6 requisições simultâneas → 1 consulta) |
| `npm run build` | OK |
| `npm run test:ci` | 65/65 aprovados |


## Fase 4 — Registros clínicos e áudio ✅

- ✅ Domínio: `ClinicalRecord` (rascunho → finalizado, imutável depois), `ClinicalRecordAddendum` (conteúdo e
  justificativa protegidos), `AudioRecording` (metadados + chave lógica; exclusão lógica).
- ✅ Migration `AddClinicalRecordsAndAudio`: FKs compostas para paciente, consulta (opcional) e associação do autor;
  no máximo um registro por consulta; conteúdo em `longtext` com payload do Data Protection.
- ✅ `ClinicalRecordService`: acesso só para Psychologist com vínculo ativo (403 para outros papéis, 404 sem vínculo ou
  de outro tenant); rascunho só do autor; registro/áudio só pelo psicólogo da consulta; auditoria sem conteúdo.
- ✅ `LocalEncryptedAudioStorage` (`App_Data/EncryptedAudio/{GUID}.bin`, escrita atômica) e `AudioFileValidator`
  (MIME + extensão + assinatura; 25 MB). `DisabledTranscriptionService` como ponto de extensão.
- ✅ Endpoints `/api/patients/{id}/clinical-records`, `/api/clinical-records/{id}` (+ `finalize`, `addenda`),
  `/api/appointments/{id}/clinical-record`, `/api/appointments/{id}/audio`, `/api/audio/{id}` (GET com Range, DELETE);
  `Cache-Control: no-store`.
- ✅ Angular: tela `/atendimentos/:appointmentId` (editor com confirmação de finalização e adendos; painel de áudio com
  consentimento obrigatório, MediaRecorder, envio de arquivo e reprodução via Blob autenticado), card "Prontuário" no
  paciente (só psicólogo vinculado) e "Abrir atendimento" na agenda.
- ✅ Validado no navegador: proprietária sem card de prontuário e sem acesso a `/atendimentos`; psicólogo salvou
  rascunho (no MySQL: `CfDJ8…`, sem texto claro), finalizou, registrou adendo, enviou áudio após consentimento
  (botões desabilitados antes), ouviu o áudio (1 s decodificado de URL `blob:`); arquivo em disco começa com o
  cabeçalho do Data Protection, sem `RIFF/WAVE`, e é ignorado pelo Git. API sem erros no log.

**Resultados verificados em 16/11/2026:**

| Comando | Resultado |
|---|---|
| `dotnet build PsicoSaaS.sln` | OK — 0 avisos, 0 erros |
| `dotnet ef database update` | Migration `AddClinicalRecordsAndAudio` aplicada; sem mudanças de modelo pendentes |
| `dotnet test` | 128/128 aprovados (criptografia, DPAPI, RBAC clínico, isolamento, adulteração, auditoria) |
| `npm run build` | OK |
| `npm run test:ci` | 79/79 aprovados |


## Fase 5 — Financeiro ✅

- ✅ Domínio `Charge`/`Payment`: valores `DECIMAL(12,2)`, pagamentos parciais/integrais sem ultrapassar o saldo,
  cancelamento só sem pagamentos, estorno simulado; `Overdue` derivado do vencimento (Brasília).
- ✅ Migration `AddChargesAndPayments` com FKs compostas para consulta, paciente e associação de quem lançou.
- ✅ `FinanceService` + endpoints `/api/charges` (lista com filtros, detalhe, criação, `payments`, `cancel`, `refund`),
  `/api/finance/summary` e `/api/finance/billable-appointments`; política `FinanceAccess` (Owner, ClinicAdmin, Financial).
- ✅ Concorrência otimista (`PaidAmount`/`Status`) → 409 em conflito; seed com cobranças fictícias.
- ✅ Angular: tela Financeiro (resumo mensal, filtros, tabela paginada, "Nova cobrança"), detalhe da cobrança
  (lançamento de pagamento com saldo sugerido, cancelamento/estorno com motivo) e card Financeiro no paciente.
- ✅ Corrigido: `[Range]` de decimais dependente da cultura pt-BR (500 ao criar cobrança); consultas faturáveis com
  período maior que a janela de 62 dias da agenda (422 no diálogo, encontrado no navegador).
- ✅ Validado no navegador: psicólogo sem menu/rota financeira; financeiro vê resumo e cobrança vencida do seed,
  pagamento acima do saldo bloqueado, quitação (Paga), nova cobrança pela lista de consultas faturáveis (exclui
  cancelada e já cobrada), pagamento parcial (Parcialmente paga) e card no paciente sem acesso clínico.

**Resultados verificados em 16/11/2026:**

| Comando | Resultado |
|---|---|
| `dotnet build PsicoSaaS.sln` | OK — 0 avisos, 0 erros |
| `dotnet ef database update` | Migration `AddChargesAndPayments` aplicada; sem mudanças de modelo pendentes |
| `dotnet test` | 146/146 aprovados (inclui 5 pagamentos simultâneos → 1 lançamento) |
| `npm run build` | OK, sem avisos |
| `npm run test:ci` | 87/87 aprovados |


## Fase 6 — WhatsApp ✅

- ✅ `IWhatsAppGateway`: `DemoWhatsAppGateway` (padrão, sem rede, `Simulated` + link `wa.me`) e
  `MetaWhatsAppCloudGateway` (API oficial, template aprovado), ativado só com `WhatsApp__Provider=MetaCloud` e
  credenciais completas em variáveis de ambiente/User Secrets.
- ✅ `ChargeMessageComposer`: mensagem só com campos administrativos (sem descrição livre nem dados clínicos).
- ✅ `WhatsAppMessage` + migration `AddWhatsAppMessagesAndPaymentInstructions` (histórico com destinatário, data,
  tipo, modo, situação, id do provedor) e `Organization.PaymentInstructions`.
- ✅ Endpoints `POST /api/charges/{id}/send-whatsapp`, `GET /api/whatsapp/messages`,
  `GET/PUT /api/organizations/current/settings`.
- ✅ Angular: lembrete no detalhe da cobrança (situação explícita e link para envio manual), histórico de mensagens e
  tela de Configurações (nome, instruções de pagamento, modo do WhatsApp em uso).
- ✅ Validado no navegador: financeiro gerou lembrete `Simulada` com saldo atual e instruções fictícias, link `wa.me`
  codificado (nova aba, `noopener`), histórico listado; financeiro sem acesso a Configurações; proprietária vê o modo
  Demo e edita as instruções. API sem erros.

**Resultados verificados em 16/11/2026:**

| Comando | Resultado |
|---|---|
| `dotnet build PsicoSaaS.sln` | OK — 0 avisos, 0 erros |
| `dotnet ef database update` | Migration `AddWhatsAppMessagesAndPaymentInstructions` aplicada |
| `dotnet test` | 158/158 aprovados (gateway Meta testado com handler HTTP falso, sem rede) |
| `npm run build` | OK, sem avisos |
| `npm run test:ci` | 92/92 aprovados |

## Fase 7 — Finalização ✅

- ✅ Unidades de atendimento: `OrganizationUnit` + migration `AddOrganizationUnits` (nome único por organização,
  FK composta opcional em `Appointments`), `GET/POST/PUT /api/units` (gestão por Owner/ClinicAdmin), validação de
  unidade ativa ao agendar (remarcação pode manter unidade desativada), `unitId`/`unitName` na consulta, seed com
  duas unidades fictícias (ADR-016).
- ✅ Painel por papel: `GET /api/dashboard/summary` reaproveitando as regras da agenda e do financeiro; contagem de
  rascunhos só para o psicólogo, sem conteúdo clínico (ADR-015).
- ✅ Recuperação de senha simulada: `forgot-password` (sempre 202) e `reset-password` (token do Identity, 60 min,
  uso único, revoga todas as sessões, desbloqueia a conta), caixa de saída local só em Development, rate limit e
  token fora de respostas/logs (ADR-017).
- ✅ Roteiro de aceite automatizado (`AcceptanceFlowTests`: CA-02 a CA-05 e CA-07 a CA-10; CA-06 coberto pelos
  testes de DPAPI; CA-01 pelo README).
- ✅ Angular: painel por papel, unidades em Configurações, seleção de unidade no agendamento e no detalhe, telas
  "Esqueci minha senha" e "Definir nova senha", aviso no login após redefinição.
- ✅ Acessibilidade básica: link "Pular para o conteúdo", `aria-current="page"` no menu, rótulos e `role="alert"`.
- ✅ Documentação: `docs/arquitetura.md`, `docs/api.md`, `docs/seguranca-local.md`, README completo, ADR-015 a 017.
- ✅ Validado no navegador: painel da proprietária com financeiro do mês; unidades listadas, criada e desativada;
  agendamento com unidade (só ativas no seletor) exibida no detalhe; fluxo completo de redefinição de senha com
  conta descartável (link lido da caixa de saída, reuso do link → 422, senha antiga → 401, nova senha entra);
  log da API sem token. Link "pular para o conteúdo" move o foco para `<main>` sem alterar a URL.

**Resultados verificados em 17/11/2026:**

| Comando | Resultado |
|---|---|
| `dotnet build PsicoSaaS.sln` | OK — 0 avisos, 0 erros |
| `dotnet ef database update` | Migration `AddOrganizationUnits` aplicada |
| `dotnet test` | 168/168 aprovados |
| `npm run build` | OK, sem avisos — bundle inicial 328 kB |
| `npm run test:ci` | 102/102 aprovados |

## Pós-MVP — Correções da auditoria técnica (17/11/2026)

A auditoria classificou 2 achados como **alta** criticidade; ambos foram corrigidos:

- ✅ **A1 — Exposição entre organizações ao adicionar membro:** convites com aceite (`OrganizationInvitation`,
  migration `AddOrganizationInvitations`), resposta idêntica para contas novas/existentes, aceite com a própria
  senha ou criação de conta, link de uso único, cancelamento e reenvio; tela de aceite `/convite` e lista de
  convites em Equipe (ADR-018).
- ✅ **A2 — Risco de perda definitiva de dados clínicos:** dados locais em `%LOCALAPPDATA%\PsicoSaaS` (fora do
  repositório), key ring em pasta própria, migração automática dos locais antigos, verificação
  `--verify-protected-data` e scripts de backup/restauração com ensaio validado (ADR-019).
- Entrega de e-mails unificada (`IEmailDelivery`, `Email:*`), corrigindo também a montagem de links com subcaminho.

**Resultados verificados em 17/11/2026:**

| Comando | Resultado |
|---|---|
| `dotnet build PsicoSaaS.sln` | OK — 0 avisos, 0 erros |
| `dotnet ef database update` | Migration `AddOrganizationInvitations` aplicada |
| `dotnet test` | 182/182 aprovados |
| `npm run build` | OK, sem avisos |
| `npm run test:ci` | 108/108 aprovados |
| `--verify-protected-data` (dados de desenvolvimento migrados) | OK — 1 registro, 1 adendo, 1 áudio |
| Ensaio backup → restauração (banco de testes + pasta temporária) | OK; backup adulterado recusado; key ring errado detectado |

## Pós-MVP — Segunda rodada da auditoria (17/11/2026)

- ✅ **M4 — Consistência financeira:** cancelamento cancela a cobrança pendente (ou é recusado com pagamento), falta
  mantém a cobrança, remarcação ajusta vencimento/valor padrão sem pagamento e bloqueia troca de preço com pagamento,
  lembrete recusado para consulta cancelada, reconciliação de dados antigos (ADR-020).
- ✅ **M5 — Integridade e concorrência:** índice único por coluna gerada (migration `EnforceChargeConsistency`),
  rotação atômica do refresh token com 409 e repetição automática no Angular, testes de concorrência (ADR-021).
- ✅ **M1 — Revogação de sessões:** claim `sid` conferida a cada requisição (ADR-022).
- ✅ **M2 — Proteção da autenticação:** mensagem e tempo uniformes, bloqueio por origem + conta, cadastro com limite e
  mensagem genérica (ADR-023).
- Também: tela da cobrança marca o motivo da situação; aviso no cancelamento da consulta; correção em
  `Get-MySqlScalar` (consulta sem linhas).

**Resultados verificados em 17/11/2026:**

| Comando | Resultado |
|---|---|
| `dotnet build PsicoSaaS.sln` | OK — 0 avisos, 0 erros |
| `dotnet ef database update` | Migration `EnforceChargeConsistency` aplicada (índice único confirmado no MySQL) |
| `dotnet test` | 206/206 aprovados; classes novas repetidas 3× sem falha |
| `npm run build` | OK, sem avisos |
| `npm run test:ci` | 112/112 aprovados |

## Pós-MVP — Terceira rodada da auditoria (17/11/2026)

- ✅ **M3 — Cabeçalhos HTTP:** middleware na API (CSP, `nosniff`, `DENY`, `no-referrer`, Permissions-Policy, COOP/CORP,
  `no-store`, sem `Server`) e cabeçalhos no `ng serve`; script `check-security-headers.ps1` (ADR-024).
- ✅ **M8 — Sessões:** limite absoluto de 30 dias + inatividade de 7, lista/encerramento de sessões, encerrar as outras,
  troca de senha com encerramento de todas as sessões; tela "Minha conta" (ADR-025).
- ✅ **M10 — Auditoria:** `SecurityEvents` + recorder isolado, 403/acessos indevidos registrados, consulta unificada com
  permissões e filtros, tela "Auditoria" (ADR-026). Migration `AddSessionManagementAndSecurityEvents`.
- 📝 **M6 — Arquitetura:** diagnóstico, opções e plano de migração em `docs/proposta-camada-application.md` (ADR-027);
  testes de arquitetura protegendo as fronteiras atuais.
- ✅ **M6 — Piloto (fases 0 e 1, aprovado):** casos de uso de Unidades em Application (`OrganizationUnitUseCases`) com
  portas `IOrganizationUnitRepository`/`IOrganizationUnitQueries`/`IUnitOfWork` e implementações EF na Infrastructure;
  8 testes unitários sem banco; `dotnet test` 246/246. Próxima fase sugerida: Financeiro + WhatsApp.
- ✅ **M6 — Fase 2 (aprovada):** Financeiro, WhatsApp e Configurações em Application (`FinanceUseCases`,
  `WhatsAppUseCases`, `OrganizationSettingsUseCases`) com stores EF (`EfFinanceStore`, `EfWhatsAppStore`);
  `EfUnitOfWork` traduz concorrência/índice único; `BusinessCalendar` movido para Application; 15 testes unitários
  novos + regras de arquitetura; `dotnet test` 264/264, frontend 118/118. Próxima fase sugerida: Agenda.
- ✅ **Conferência do MVP com a especificação (17/11/2026):** dois itens ausentes implementados (ADR-028) —
  sobreposição de consultas permitida só por configuração do servidor (`Scheduling:AllowOverlappingAppointments`,
  padrão desligado, exibida em Configurações) e `IPaymentGateway` como ponto de extensão sem implementação (teste de
  arquitetura impede confirmação bancária simulada). `dotnet test` 268/268, frontend 119/119.
- ✅ **Lembretes de WhatsApp repetidos (17/11/2026):** mesmo texto para a mesma cobrança é recusado por 24 h
  (`whatsapp.reminder-duplicated`); lembretes não enviados pelo sistema podem ser descartados
  (`POST /api/whatsapp/messages/{id}/discard`, status `Discarded`, mantidos no histórico). Sem migration.
  `dotnet test` 275/275, frontend 136/136.
- ✅ **Página do paciente e mapa mental (07/12/2026):** dados pessoais e contato num só card, prontuário em destaque
  (último registro, rascunhos e áudios) e abas Mapa mental, Consultas, Financeiro e Observações. Mapa mental com
  notas, tema central, áudios, imagens e trechos de registros, conexões, zoom, salvamento automático e modo ampliado
  em tela cheia com o prontuário ao lado (arrastar ou "Adicionar"). Documento e imagens criptografados, acesso só
  de psicólogo vinculado, versão para concorrência (ADR-029). Migration `AddPatientMindMaps`.
  `dotnet test` 302/302, frontend 153/153.
- ✅ **Nova página inicial (07/12/2026):** proposta 6 dos mock-ups — faixa de 7 dias com contagem de consultas,
  atendimentos do dia em cards de paciente, próximo atendimento em destaque com resumo do prontuário (só para o
  próprio psicólogo), busca rápida de pacientes (`/pacientes?busca=`), pacientes sem retorno, "Precisam de atenção"
  e financeiro do mês discreto no fim. `GET /api/dashboard/day` e campos novos em `/summary` (ADR-030); a página
  recarrega ao trocar de organização. Sem migration. `dotnet test` 305/305, frontend 158/158.
- ✅ **Atendimento em etapas (07/12/2026):** proposta 4 dos mock-ups — Preparar, Sessão, Registro e Concluir, com
  relógio da sessão, "Para lembrar" com o que ficou da sessão anterior, salvamento automático e checklist de
  conclusão (finalizar registro, concluir consulta, marcar retorno). Novo campo criptografado "Para a próxima
  sessão" no registro, imutável após a finalização, e `GET /api/appointments/{id}/clinical-context` (ADR-031).
  Migration `AddClinicalRecordNextSessionNotes`. `dotnet test` 306/306, frontend 170/170.
- ✅ **Nova página da cobrança (07/12/2026):** proposta 1b dos mock-ups — saldo em destaque com barra do recebido,
  pagamento rápido (forma em botões, valor sugerido e quanto vai restar), histórico em linha do tempo (criação,
  pagamentos com o saldo restante, vencimento e lembretes), área de estorno com motivo e confirmação (ou de
  cancelamento, antes do primeiro pagamento) e card com as cobranças do paciente e o total em aberto (ADR-032).
  Descartar lembrete e excluir gravação de áudio passam a confirmar na própria tela (a janela nativa `confirm()`
  é bloqueada em alguns navegadores embutidos), e o lembrete repetido destaca o lembrete existente; `ApiError`
  passa a expor o `code` do Problem Details. Só frontend, sem mudança na API. `dotnet test` 306/306, frontend 184/184.
- ✅ **Nova página do financeiro (07/12/2026):** proposta 1b dos mock-ups — "A receber" com faixas de atraso que
  filtram a lista, recebido por forma de pagamento, faturado, gráfico de 6 meses, "Para cobrar hoje" com lembrete
  em um clique e cobranças em Lista ou Quadro, com botão "Abrir" em cada item (ADR-033). Filtros novos em
  `/api/charges`, faixas no resumo e `GET /api/finance/monthly` e `/api/finance/payments`. Sem migration.
  `dotnet test` 311/311, frontend 201/201.
- ✅ **Nova lista de pacientes (08/12/2026):** proposta 1b dos mock-ups. A página traz:
  - quadros de resumo e filtros rápidos que aplicam o mesmo filtro;
  - filtros por psicólogo (inclusive "Sem psicólogo") e ordenação;
  - lista com última e próxima consulta e financeiro, este só para papéis financeiros;
  - cards com a próxima consulta em destaque, ritmo e as ações "Agendar", "Vincular psicólogo" ou
    "Editar dados", mais WhatsApp (ADR-034).

  Filtros novos e `GET /api/patients/summary`. Os campos de consulta seguem a visibilidade da agenda. Sem migration.
  `dotnet test` 320/320, frontend 213/213.
- ✅ **Massa de demonstração (08/12/2026):** comando `--seed-demo-data`, só em Development, separado do seed
  pequeno (ADR-035).
  - **Volume:** 10 organizações fictícias (4 consultórios, 3 clínicas pequenas, 2 médias e 1 maior), com 39
    usuários (24 psicólogos), 553 pacientes, cerca de 1.850 consultas, 810 registros clínicos criptografados,
    1.130 cobranças, 890 pagamentos e 27 convites.
  - **Regras:** a geração usa o domínio e aplica as regras dos serviços.
  - **Gravação:** determinística, idempotente e com uma transação por organização.
  - **Remoção:** `--reset-demo-data` pede confirmação digitada e só remove a demonstração.

  Sem migration e sem mudança no frontend. `dotnet test` 335/335, frontend 213/213.
- ✅ **Seletor de dia da página inicial (08/12/2026):** variação 3A dos mock-ups. Os dias viram pílulas ("Ter 9")
  com a quantidade de consultas num contador; o dia escolhido fica preenchido e hoje, contornado. Período
  ("8 – 14 dez"), setas e o botão "Hoje" ficam ao lado do título. No celular as pílulas rolam de lado em vez de
  quebrar em duas linhas. Só frontend; orçamento de estilo por componente passou para 8 kB (aviso) e 9 kB (erro).
  Frontend 214/214.

**Resultados verificados em 17/11/2026:** ver o relatório da rodada (builds sem avisos, 237 testes de backend,
118 de frontend, script de cabeçalhos OK).

Pendentes da auditoria: M7, M9, os achados de criticidade baixa e as fases 3–7 do M6 (após nova aprovação).

**Pendências conhecidas (fora do MVP):** e-mail real, MFA, retenção formal de prontuários, backup automatizado,
equalização de tempo em `forgot-password`, auditoria formal de acessibilidade (WCAG) e transcrição de áudio.
