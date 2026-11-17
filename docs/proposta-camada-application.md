# Proposta: casos de uso na camada Application (achado M6)

> Status: **opção B aprovada; piloto (fases 0 e 1) e fase 2 concluídos em 17/11/2026** — ver seções 7 e 8. As demais fases
> seguem um módulo por vez, após reavaliação das estimativas.

## 1. Diagnóstico (17/11/2026)

| Camada | Hoje | Dependências |
|---|---|---|
| `Domain` | Entidades, invariantes (consulta, cobrança, prontuário, convite) | nenhuma |
| `Application` | Contratos/DTOs com validação, interfaces de serviço, `AccessRules`, abstrações (`ITenantContext`, `IAuditLogger`, `IClinicalDataProtector`, `IEmailDelivery`, `ISecurityEventRecorder`, `IClientContext`) | só Domain — **sem EF Core** (verificado por `ArchitectureTests`) |
| `Infrastructure` | **Todos os casos de uso** (12 serviços, ~2.900 linhas) + EF Core, Identity, Data Protection, arquivos, WhatsApp, e-mail | EF Core, MySQL, Identity |
| `Api` | Controllers, autenticação HTTP, políticas, middleware | Application + Infrastructure |

Acoplamento dos serviços de caso de uso ao EF Core/Identity (contagem no código):

| Serviço | Linhas | Usos de `db.` | Transações | `IgnoreQueryFilters` | SQL/`ExecuteUpdate` | `UserManager` |
|---|---|---|---|---|---|---|
| AuthService | 480 | 24 | 3 | 1 | 1 | 7 |
| AppointmentService | 389 | 20 | 2 | 0 | 1 (`FOR UPDATE`) | 0 |
| ClinicalRecordService | 371 | 24 | 0 | 0 | 0 | 0 |
| FinanceService | 327 | 21 | 0 | 0 | 0 | 0 |
| PatientService | 301 | 15 | 0 | 0 | 0 | 0 |
| TeamService | 272 | 17 | 0 | 0 | 0 | 1 |
| WhatsAppService | 198 | 14 | 0 | 0 | 0 | 0 |
| InvitationAcceptanceService | 160 | 6 | 1 | 1 | 0 | 3 |
| AuditQueryService | 157 | 7 | 0 | 4 | 0 | 0 |
| PasswordResetService | 134 | 2 | 0 | 0 | 0 | 6 |
| OrganizationUnitService | 70 | 6 | 0 | 0 | 0 | 0 |
| DashboardService | 64 | 2 | 0 | 0 | 0 | 0 |

**Consequências:**

- Orquestração e regras de aplicação (permissões finas, consistência agenda × financeiro, rotação de sessão)
  só são testáveis com MySQL: 233 testes de backend, a maioria de integração (~1 min de execução).
- Trocar de provedor, de mecanismo de lock ou de consulta exige mexer em regra de negócio.
- Diverge da especificação (§6.2: "Application — casos de uso, DTOs, validação, interfaces de serviços").

## 2. Opções avaliadas

| Opção | Descrição | Avaliação |
|---|---|---|
| A. `IApplicationDbContext` em Application | Interface expondo `DbSet<T>` | Rápida, mas Application passaria a depender de EF Core — **não atende ao objetivo** |
| **B. Repositórios por agregado + serviços de consulta** | Escrita por repositórios/unidade de trabalho; leituras (projeções com joins) em query services que devolvem DTOs | Atende ao objetivo, mantém projeções eficientes, incremental. **Recomendada** |
| C. Manter como está | — | Mantém os custos acima |

MediatR/CQRS completo **não** é proposto (a especificação pede para evitá-los sem necessidade demonstrada).

## 3. Desenho alvo (opção B)

```text
Application/<Módulo>/
  <Módulo>UseCases.cs        casos de uso (orquestração, AccessRules, auditoria, regras entre agregados)
  I<Agregado>Repository.cs   Get/Add/… do agregado (sem IQueryable)
  I<Módulo>Queries.cs        leituras que devolvem DTOs (listas, detalhes, paginação)
Application/Abstractions/
  IUnitOfWork                SaveChanges + ExecuteInTransactionAsync(...)
  IScheduleLock              serializa a agenda do profissional (hoje SELECT … FOR UPDATE)
  IIdentityAccounts          criar conta, verificar/alterar senha, tokens do Identity (adapta UserManager)
  ISessionStore              claim atômico e revogação de refresh tokens (hoje ExecuteUpdate)
Infrastructure/<Módulo>/
  Ef<Agregado>Repository, Ef<Módulo>Queries, MySqlScheduleLock, IdentityAccounts, EfSessionStore
```

- O filtro de tenant e a validação em `SaveChanges` continuam na Infrastructure (são garantias de dados,
  não regras de caso de uso). Leituras que ignoram o filtro (auth, convites, auditoria) ficam isoladas em
  métodos de query service com nome explícito (ex.: `FindPendingInvitationByTokenHash`).
- As interfaces públicas de hoje (`IAppointmentService` etc.) são mantidas como fachada durante a migração:
  controllers e testes de integração não mudam.

## 4. Impactos

| Área | Impacto |
|---|---|
| API/contratos HTTP | Nenhum (controllers continuam chamando as mesmas interfaces) |
| Banco/migrations | Nenhum |
| Código | ~2.900 linhas movidas/reescritas; ~25 interfaces novas; DI reorganizada por módulo |
| Testes | Integração atuais permanecem como rede de segurança; novos testes unitários de casos de uso com fakes em memória (rápidos, sem MySQL) |
| Riscos | Concorrência (locks, claim atômico, tokens de concorrência) e transações; desempenho se projeções virarem carregamento de agregados. Mitigação: manter leituras em query services com projeção e migrar um módulo por vez |
| Esforço estimado | 6 a 9 dias de trabalho no total (tabela abaixo) |

## 5. Plano de migração (incremental, um módulo por PR)

| Fase | Escopo | Por quê nesta ordem | Esforço |
|---|---|---|---|
| 0 | `IUnitOfWork`, `IScheduleLock`, `IIdentityAccounts`, `ISessionStore`; regra de arquitetura ampliada (Infrastructure só implementa) | Fundação | 0,5 d |
| 1 | **Piloto: Unidades** (CRUD pequeno) | Valida o padrão com risco mínimo | 0,5 d |
| 2 | Financeiro + WhatsApp | Regras ricas, sem locks; maior ganho em testes unitários | 1–1,5 d |
| 3 | Agenda (inclui consistência com cobranças e `IScheduleLock`) | Depende do Financeiro migrado | 1–1,5 d |
| 4 | Pacientes, Equipe, Convites | Regras de acesso e vínculos | 1–1,5 d |
| 5 | Prontuário e áudio | Sensível: migrar com testes de acesso clínico já verdes | 1 d |
| 6 | Autenticação e sessões | Mais acoplado a Identity/tokens; por último | 1–1,5 d |
| 7 | Painel e Auditoria (query services) | Só leitura | 0,5 d |

Critérios de pronto de cada fase: casos de uso do módulo em Application sem referência a EF/Identity
(teste de arquitetura), testes unitários novos para as regras do módulo, todos os testes de integração
verdes e nenhuma mudança no contrato HTTP.

## 6. Decisão

Opção B aprovada, começando pelo piloto (fases 0 e 1). As fases seguintes dependem de nova aprovação após a
reavaliação abaixo.

## 7. Resultado do piloto (Unidades)

**O que mudou**

| Antes | Depois |
|---|---|
| `Infrastructure/Organizations/OrganizationUnitService` (regras + EF Core) | `Application/Organizations/OrganizationUnitUseCases` (regras, sem EF) |
| — | Portas em Application: `IOrganizationUnitRepository` (escrita), `IOrganizationUnitQueries` (leitura em DTO), `IUnitOfWork` |
| — | Infrastructure: `EfOrganizationUnitStore` (implementa as duas portas) e `EfUnitOfWork` |

- Contrato HTTP, banco e `UnitsController` inalterados; a fachada `IOrganizationUnitService` continua a mesma.
- Fase 0 enxuta: só `IUnitOfWork` foi criado agora. `IScheduleLock`, `IIdentityAccounts` e `ISessionStore` entram
  junto com os módulos que os usam (Agenda e Autenticação), para não criar abstrações sem consumidor.
- Registro de DI continua em `Infrastructure.AddInfrastructure` (evita um pacote novo em Application); mover para um
  `AddApplication()` próprio fica para quando houver mais módulos migrados.

**Testes**

- `OrganizationUnitUseCasesTests`: 8 testes unitários com portas em memória (permissão por papel, nome duplicado sem
  diferenciar maiúsculas, renomear a si mesma, não encontrada, criação inativa, auditoria, uma única gravação) —
  ~1,3 s, sem MySQL.
- `UnitsTests` (integração) inalterados e verdes: o comportamento ponta a ponta não mudou.
- `ArchitectureTests` ampliados: módulos migrados só têm implementação em Application; casos de uso recebem apenas
  interfaces (e `TimeProvider`); Domain/Application continuam sem EF/ASP.NET/Identity/Infrastructure.
- Navegador: Configurações → criar, recusar duplicada e desativar unidade; seletor da agenda só com ativas; auditoria
  registra `organization.unit-created/updated`.

**Reavaliação para as próximas fases**

- O padrão (portas + store EF único por módulo + `IUnitOfWork`) funcionou sem atrito para CRUD; o custo real do piloto
  ficou dentro do estimado (0,5 d + 0,5 d).
- Pontos de atenção confirmados para as fases 3 e 6: transações explícitas e operações atômicas (`FOR UPDATE`,
  `ExecuteUpdate`) precisam de portas próprias com testes de concorrência mantidos na integração.
- Próximo passo recomendado: **fase 2 (Financeiro + WhatsApp)**, maior ganho em testes unitários sem locks.

## 8. Resultado da fase 2 (Financeiro, WhatsApp e Configurações)

Aprovada e concluída em 17/11/2026. As configurações da organização entraram junto porque compartilham o gateway de
WhatsApp (modo em uso) e as instruções de pagamento usadas no lembrete.

**O que mudou**

| Antes (Infrastructure, EF Core) | Depois (Application, sem EF) | Portas | Implementação EF |
|---|---|---|---|
| `FinanceService` | `FinanceUseCases` | `IChargeRepository` (escrita), `IFinanceQueries` (projeções, consultas faturáveis) | `EfFinanceStore` |
| `WhatsAppService` | `WhatsAppUseCases` | `IWhatsAppMessageRepository`, `IWhatsAppQueries` (inclui `ChargeReminderSource`) | `EfWhatsAppStore` |
| `OrganizationSettingsService` | `OrganizationSettingsUseCases` | `IOrganizationSettingsStore` | `EfWhatsAppStore` |

- **Erros de persistência sem EF:** `EfUnitOfWork` traduz `DbUpdateConcurrencyException` em
  `ConcurrencyConflictException` e a violação de índice único do MySQL (erro 1062) em
  `UniqueConstraintViolationException(nomeDoÍndice)`. Os nomes ficam em `UniqueConstraints` (Application) e são
  usados também nas configurações do EF, então o modelo não mudou (`has-pending-model-changes`: sem alterações).
  O caso de uso converte a violação de `UX_Charges_OrganizationId_ActiveAppointmentId` em `charge.duplicated`
  (mesma resposta 422 de antes); outras violações seguem como 409 no `ApiExceptionHandler`.
- `BusinessCalendar` (fuso de São Paulo) foi para `Application/Common`, pois as regras de vencimento e "hoje" dependem
  dele.
- Regras preservadas: cobrança só para consulta válida e não cancelada, uma cobrança ativa por consulta (pré-checagem +
  índice único), pagamento não pode ser futuro, cancelamento/estorno pelo domínio, resumo limitado a 366 dias,
  consultas faturáveis limitadas a 180 dias e buscadas em janelas de 62 dias da agenda; lembrete só para cobrança em
  aberto com saldo e consulta não cancelada, gravado **antes** do envio (trilha mesmo se o provedor falhar).
- Contrato HTTP, controllers e banco inalterados; as fachadas `IFinanceService`, `IWhatsAppService` e
  `IOrganizationSettingsService` continuam as mesmas.

**Testes**

- `FinanceUseCasesTests` (9) e `WhatsAppUseCasesTests` (6), com portas em memória (`UseCaseFakes`: tenant, auditoria,
  unidade de trabalho que conta gravações ou simula erro, relógio fixo): papéis sem acesso, padrões da cobrança no
  calendário de São Paulo, duplicidade por pré-checagem e por índice (e não mascarar outros índices), conflito de
  concorrência propagado, pagamento futuro/parcial/total, cancelamento e estorno, resumo padrão e limites, janelas da
  agenda com deduplicação/ordenação, lembrete recusado sem gerar mensagem, gravação antes do envio, status do
  provedor, configurações (leitura por qualquer papel, edição só Owner/ClinicAdmin).
- `ArchitectureTests`: os três serviços entraram em `MigratedModules` (implementação só em Application).
- Integração (financeiro, consistência de cobranças, concorrência, WhatsApp, configurações) inalterada e verde:
  `dotnet test` 264/264; frontend 118/118.
- Navegador: listar cobranças e resumo, consultas faturáveis, criar cobrança (valor/vencimento/descrição padrão),
  pagamento parcial, lembrete em modo Demo com link wa.me, Configurações; auditoria registrou `charge.created`,
  `charge.payment-registered` e `whatsapp.charge-reminder`.

**Reavaliação**

- O padrão escalou bem para um módulo com regras ricas; o maior ajuste foi tirar do caso de uso a dependência de
  `DbUpdateException`, resolvida na unidade de trabalho.
- `FinanceUseCases` ainda usa `IAppointmentService` (fachada da Agenda, não migrada) para listar consultas
  faturáveis; a fase 3 deve manter essa interface estável.
- Próximo passo recomendado: **fase 3 (Agenda)**, que exige `IScheduleLock` para o `SELECT … FOR UPDATE` e mantém os
  testes de concorrência na integração.
