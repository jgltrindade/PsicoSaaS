# Arquitetura do PsicoSaaS

Visão geral de como o sistema está organizado. As justificativas de cada escolha estão em
[architecture-decisions.md](architecture-decisions.md); a referência de endpoints, em [api.md](api.md);
os controles de segurança, em [seguranca-local.md](seguranca-local.md).

## Visão geral

```mermaid
flowchart LR
  subgraph Navegador
    SPA["Angular 22 + Material<br/>(signals, zoneless)"]
  end
  subgraph "Windows local"
    NG["ng serve :4200<br/>proxy /api"]
    API["ASP.NET Core Web API .NET 10<br/>https://localhost:7109"]
    DB[("MySQL 8.4<br/>psicosaas")]
    KEYS[["%LOCALAPPDATA%/PsicoSaaS/DataProtection-Keys<br/>key ring (DPAPI)"]]
    AUDIO[["%LOCALAPPDATA%/PsicoSaaS/EncryptedAudio<br/>*.bin cifrados"]]
    OUTBOX[["%LOCALAPPDATA%/PsicoSaaS/DevOutbox<br/>e-mails simulados"]]
  end
  WA["WhatsApp<br/>(link wa.me manual ou<br/>Cloud API opcional)"]

  SPA -- "HTTP /api (Bearer + cookie HttpOnly)" --> NG --> API
  API -- "EF Core 10" --> DB
  API --> KEYS
  API --> AUDIO
  API --> OUTBOX
  API -. "somente modo MetaCloud" .-> WA
  SPA -. "link wa.me aberto pelo usuário" .-> WA
```

## Camadas do backend

| Projeto | Responsabilidade | Depende de |
|---|---|---|
| `PsicoSaaS.Domain` | Entidades, enums, invariantes (ex.: transições de status da consulta, saldo da cobrança) e exceções de domínio | — |
| `PsicoSaaS.Application` | Contratos (DTOs, requests com validação), interfaces de serviços, `ITenantContext`, `IClinicalDataProtector`, regras de acesso (`AccessRules`) | Domain |
| `PsicoSaaS.Infrastructure` | EF Core/MySQL (`AppDbContext`, configurações, migrations), Identity, tokens, serviços de aplicação, Data Protection, armazenamento de áudio, gateways de WhatsApp, entrega de redefinição de senha, seed | Application |
| `PsicoSaaS.Api` | Controllers, autenticação JWT, políticas de autorização, rate limiting, mapeamento de exceções para Problem Details, OpenAPI | Infrastructure |

Os serviços concretos ficam na Infrastructure por usarem o `AppDbContext` diretamente (sem repositórios
genéricos); as regras de permissão reutilizáveis ficam em `AccessRules` (Application) e são aplicadas tanto
nas políticas da API quanto dentro dos serviços.

## Ciclo de uma requisição autenticada

1. O Angular envia `Authorization: Bearer <access token>` (token só em memória).
2. `JwtBearer` valida assinatura e expiração; em `OnTokenValidated`, o `TenantResolver` confirma no banco
   que a associação (`mbr_id`) está ativa para o usuário e a organização (`org_id`) e carrega os papéis.
3. O `TenantContext` (scoped) passa a valer para o `AppDbContext`: filtros globais limitam toda leitura à
   organização ativa e o `SaveChanges` recusa escrita fora dela.
4. Políticas (`[Authorize(Policy = ...)]`) checam papéis; o serviço aplica regras finas (vínculo do
   psicólogo, autor do rascunho, consulta do próprio psicólogo).
5. Exceções de domínio viram Problem Details (`ApiExceptionHandler`): 403, 404, 409, 422 com `code`.
6. Se o access token expira, o interceptor do Angular chama `/api/auth/refresh` uma única vez (single-flight),
   usando o cookie `HttpOnly`, e repete a requisição.

## Módulos

| Módulo | Backend | Frontend (`src/app/features`) |
|---|---|---|
| Autenticação | `AuthService`, `TokenService`, `PasswordResetService` | `auth/` (login, cadastro, esqueci/redefinir senha) |
| Organizações e unidades | `OrganizationSettingsUseCases` e `OrganizationUnitUseCases` (Application) + `EfWhatsAppStore`/`EfOrganizationUnitStore` | `settings/` (dados, instruções de pagamento, unidades) |
| Equipe e convites | `TeamService`, `InvitationAcceptanceService` | `team/`, `auth/accept-invitation` |
| Pacientes | `PatientService`, `PatientVisibility` | `patients/` |
| Agenda | `AppointmentService` (bloqueio de sobreposição com `SELECT … FOR UPDATE`; exceção configurável via `ISchedulingPolicy`) | `agenda/` (dia, semana, mês) |
| Prontuário e áudio | `ClinicalRecordService`, `LocalEncryptedAudioStorage` | `clinical/` (atendimento) |
| Financeiro | `FinanceUseCases` (Application) + `EfFinanceStore` | `finance/` |
| WhatsApp | `WhatsAppUseCases` (Application) + `EfWhatsAppStore`; gateways `DemoWhatsAppGateway`, `MetaWhatsAppCloudGateway` | `finance/` (lembrete e histórico) |
| Painel | `DashboardService` (agrega os serviços acima) | `dashboard/` |
| Conta e sessões | `AuthService` (sessões, troca de senha) | `account/` |
| Auditoria | `SecurityEventRecorder`, `AuditQueryService` | `audit/` |

## Modelo de dados (resumo)

```mermaid
erDiagram
  Organization ||--o{ OrganizationMembership : "membros"
  OrganizationMembership ||--o{ OrganizationMembershipRole : "papéis"
  Organization ||--o{ OrganizationUnit : "unidades"
  Organization ||--o{ OrganizationInvitation : "convites"
  Organization ||--o{ Patient : ""
  Patient ||--o{ PatientProfessionalAssignment : "vínculos"
  Patient ||--o{ Appointment : ""
  OrganizationUnit |o--o{ Appointment : "opcional"
  Appointment ||--o| ClinicalRecord : "no máx. 1"
  ClinicalRecord ||--o{ ClinicalRecordAddendum : ""
  Appointment ||--o{ AudioRecording : ""
  Appointment ||--o{ Charge : "1 ativa"
  Charge ||--o{ Payment : ""
  Charge ||--o{ WhatsAppMessage : ""
```

- Toda entidade de negócio tem `OrganizationId` (`ITenantOwned`); referências entre elas usam FKs compostas
  `(OrganizationId, Id)`.
- IDs `Guid` v7; datas em UTC (`datetime(6)`); datas de calendário em `date`; dinheiro em `decimal(12,2)`.
- Conteúdo clínico (`ContentProtected`, `ReasonProtected`) é texto já cifrado; áudio só tem metadados no banco.
- Usuários (`AspNetUsers`), refresh tokens e auditoria completam o esquema.

## Frontend

- Componentes standalone, signals e detecção de mudanças **zoneless**; formulários reativos.
- `core/`: autenticação (serviço, guards `authGuard`/`guestGuard`/`roleGuard`, interceptor com refresh
  single-flight), tratamento de erros de API, layout (menu por papel, link "pular para o conteúdo",
  `aria-current` no item ativo) e utilitários de fuso `America/Sao_Paulo` (via `Intl`).
- Rotas carregadas sob demanda (`loadComponent`); o menu só mostra o que o papel pode usar, e as rotas
  protegidas repetem a verificação com `roleGuard` (a API continua sendo a autoridade).
- Locale `pt-BR` e moeda BRL; testes com Vitest.

## Evolução proposta

A maior parte dos casos de uso ainda vive na Infrastructure, acoplada ao EF Core. A migração para Application
(repositórios + serviços de consulta + `IUnitOfWork`) foi aprovada: **Unidades** (piloto), **Financeiro**,
**WhatsApp** e **Configurações** já estão migrados; plano, impactos e resultados de cada fase em
[proposta-camada-application.md](proposta-camada-application.md) (ADR-027).

## Testes

- **Unitários:** domínio (consulta, cobrança, prontuário), regras de acesso, formatos brasileiros,
  proteção de dados (round-trip, adulteração, DPAPI no key ring), validação de áudio, composição de mensagens,
  gateways de WhatsApp com `HttpMessageHandler` falso, caixa de saída de redefinição de senha.
- **Integração:** API real em memória (`WebApplicationFactory`) contra MySQL `psicosaas_test` recriado a cada
  execução: autenticação, isolamento, pacientes, equipe, agenda, prontuário/áudio, financeiro, WhatsApp,
  unidades, painel, redefinição de senha e o **roteiro de aceite** do MVP (`AcceptanceFlowTests`).
- **Frontend:** specs de páginas, diálogos, serviços e utilitários de fuso (Vitest).
