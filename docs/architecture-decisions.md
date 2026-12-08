# Registro de decisões de arquitetura (ADR)

Decisões técnicas do PsicoSaaS, com contexto e consequências. A fonte de verdade funcional é
`docs/PsicoSaaS_Especificacao_Funcional_Tecnica.docx`; este arquivo registra as escolhas de
implementação e como divergências entre a especificação e o prompt foram resolvidas.

---

## ADR-001 — Provedor EF Core/MySQL: `MySql.EntityFrameworkCore` (Oracle)

- **Status:** aceita (16/11/2026)
- **Contexto:** a especificação exige EF Core 10 e MySQL 8.4 e proíbe Pomelo 9.x com EF Core 10.
- **Verificação (NuGet, 16/11/2026):**
  - `MySql.EntityFrameworkCore` **10.0.12** (`10.0.12+MySQL26.10.0`) — grupo `net10.0` depende de
    `Microsoft.EntityFrameworkCore` 10.0.12 e `MySql.Data` 26.10.0. Versão estável.
  - `Pomelo.EntityFrameworkCore.MySql` — última estável é 9.0.0 (EF Core 9). **Não utilizado.**
- **Decisão:** usar `MySql.EntityFrameworkCore` 10.0.12 com EF Core 10.0.15 (última correção da
  linha 10.0). A diferença é apenas de *patch* dentro da mesma versão principal; `dotnet restore`
  e `dotnet build` foram executados sem avisos (ver `IMPLEMENTATION_PLAN.md`, Fase 0).
- **Consequências:** o provedor da Oracle tem particularidades conhecidas (mapeamento de `Guid` como
  `char(36)`, suporte limitado a `DateTimeOffset`, algumas traduções LINQ). Mitigação: usar apenas
  `DateTime` em UTC, testes de integração contra MySQL real e registrar contornos aqui.
- **Contornos aplicados:**
  - `DateOnly` (Fase 2): o provedor grava em coluna `date`, mas o leitor do `MySql.Data` devolve
    `DateTime` e a materialização falha (`InvalidCastException`). Solução: conversor global
    `DateOnly ↔ DateTime` mantendo `HasColumnType("date")` (`AppDbContext.ConfigureConventions`).
    Detectado pelo teste de integração de cadastro de paciente.

## ADR-002 — Versões fixadas e Central Package Management

- **Status:** aceita
- **Decisão:** todas as versões NuGet ficam em `Directory.Packages.props` com
  `CentralPackageTransitivePinningEnabled`. O SDK é fixado em `global.json` (10.0.404,
  `rollForward: latestFeature`). Pacotes ASP.NET Core/EF Core ficam na linha **10.0.x** mesmo com
  a linha 11.0 publicada, porque a especificação determina .NET 10 LTS.
- **Ferramenta `dotnet-ef`:** instalada como ferramenta local (`dotnet-tools.json`, 10.0.15);
  usar `dotnet tool restore` após clonar.

## ADR-003 — Testes backend: xUnit v3 sobre Microsoft.Testing.Platform

- **Status:** aceita
- **Decisão:** `xunit.v3` 4.0.3, que roda sobre Microsoft.Testing.Platform (MTP v2). O modo MTP do
  `dotnet test` é ativado em `global.json` (`"test": { "runner": "Microsoft.Testing.Platform" }`),
  dispensando `Microsoft.NET.Test.Sdk` e `xunit.runner.visualstudio`.
- **Banco nos testes de integração:** Docker não está disponível no ambiente-alvo, portanto não há
  Testcontainers. Testes de integração com banco usam o MySQL local em `psicosaas_test`, apagado e
  recriado pelas migrations a cada execução (a fixture recusa nomes que não terminem em `_test`).
  Sem `ConnectionStrings:TestConnection`, os testes marcados com `[MySqlFact]` são ignorados com
  motivo explícito. Testes de domínio e criptografia não dependem de banco.
- **Data Protection nos testes:** `EphemeralDataProtectionProvider`, para não depender do key ring
  DPAPI da máquina.

## ADR-004 — Frontend: Angular 22 com Vitest e detecção de mudanças zoneless

- **Status:** aceita
- **Verificação (npm, 16/11/2026):** `@angular/core` 22.2.6, `@angular/cli` 22.2.7,
  `@angular/material`/`@angular/cdk` 22.2.7, TypeScript ~6.0. Requisito de Node:
  `^22.22.3 || ^24.15.0 || >=26.0.0` — ambiente local com Node 26.13.1 LTS (compatível).
- **Decisão:** projeto gerado pelo CLI 22 com os padrões atuais: standalone components, sem
  `zone.js` (zoneless), Vitest como runner de testes (a "ferramenta padrão do Angular" citada na
  especificação; Karma está descontinuado), SCSS e Material 3.
- **Desenvolvimento:** `ng serve` usa `proxy.conf.json` para encaminhar `/api` a
  `https://localhost:7109`. Frontend e API ficam na mesma origem para o navegador, o que dispensa
  CORS em desenvolvimento e permite cookie de refresh `SameSite=Strict` (ver ADR-006).

## ADR-005 — Divergências entre especificação e prompt

| Tema | Especificação | Prompt | Decisão |
|---|---|---|---|
| Papel do criador da organização | "Owner ou Psychologist-Owner" | Uma `Role` por membership | Membership com **conjunto de papéis** (`OrganizationMembershipRole`). Individual: Owner + Psychologist. Clinic: Owner (+ Psychologist opcional). |
| Purpose do Data Protection para áudio | `PsicoSaaS.Audio.v1` | `PsicoSaaS.AudioFile.v1` | `PsicoSaaS.AudioFile.v1` |
| Pasta de áudio | `/storage` | `App_Data/EncryptedAudio` | `%LOCALAPPDATA%\PsicoSaaS\EncryptedAudio`, fora do repositório (ADR-019; até a Fase 7, `App_Data/EncryptedAudio`) |
| Visões da agenda | diária/semanal/mensal | semanal/mensal | Dia, semana e mês |
| `Appointment.Type` | Modalidade Presencial/Online | `Type` | `Modality` (`InPerson`/`Online`) |
| Campos do paciente | + contato de emergência e observações administrativas | não citados | Incluídos, com aviso de que não são campos clínicos |
| Recuperação de senha | simulada/local | não citada | Fase 7: link exibido apenas em Development, sem token em logs |
| Documentos | `especificacao.md`, `arquitetura.md`, `api.md`, `seguranca-local.md` | `IMPLEMENTATION_PLAN.md`, `architecture-decisions.md` | Ambos os conjuntos, conforme as fases avançam |

## ADR-006 — Autenticação para SPA

- **Status:** aceita (implementada na Fase 1)
- ASP.NET Core Identity (`IdentityUserContext<ApplicationUser, Guid>`, sem tabelas de roles globais:
  papéis são por organização). `Stores.MaxLengthForKeys = 128` porque o MySQL não indexa `TEXT`.
- Access token JWT HS256 de 15 min com `sub`, `org_id`, `mbr_id`; mantido **apenas em memória** no
  Angular. Papéis **não** vão no token: são carregados do banco a cada requisição, para que mudanças
  de permissão e desativação de associação tenham efeito imediato.
- Refresh token aleatório (512 bits) em cookie `HttpOnly`, `Secure`, `SameSite=Strict`, `Path=/api`
  (o caminho cobre também `POST /api/organizations/switch`). No banco, apenas o hash SHA-256.
  Rotação a cada uso; reuso de token já rotacionado revoga a cadeia (`FamilyId`); logout revoga a cadeia.
- CSRF: o cookie só é aceito por `refresh`, `logout` e `switch`; `SameSite=Strict` impede envio
  cross-site e `switch` ainda exige o Bearer token. Não há CORS em desenvolvimento (proxy do `ng serve`).
- Chave de assinatura (`Jwt:SigningKey`, Base64, ≥ 256 bits) em User Secrets; a API não inicia sem ela.
- Rate limiting por IP em `login`, `register-organization` e `refresh` (revisado nas ADR-022/023: sessão no token,
  rotação atômica e proteção de login).

## ADR-008 — Isolamento multi-tenant

- **Status:** aceita (implementada na Fase 1)
- `ITenantContext` scoped, preenchido somente no `OnTokenValidated` do JWT (após validar no banco que
  a associação do token está ativa e pertence ao usuário e à organização) ou explicitamente pelo
  cadastro de organização e pelo seed.
- Filtro global **nomeado** (`Tenant`, recurso do EF Core 10) aplicado a toda entidade `ITenantOwned`.
  Sem tenant resolvido, o filtro compara com `Guid.Empty` e nada é retornado (falha segura).
- `SaveChanges` valida inclusões, alterações e exclusões de entidades `ITenantOwned` contra a
  organização ativa e lança `TenantIsolationException` (resposta 404) em caso de violação.
- `IgnoreQueryFilters([TenantFilter])` só é usado em autenticação/resolução de tenant e no seed,
  sempre restrito explicitamente ao usuário autenticado.
- Chaves alternativas `(OrganizationId, Id)` e `(OrganizationId, UserId)` em `OrganizationMemberships`
  permitem FKs compostas nas próximas entidades (ex.: consulta → profissional da mesma organização).

## ADR-009 — Organização dos serviços e matriz de acesso a pacientes

- **Status:** aceita (Fase 2)
- Serviços de caso de uso (`PatientService`, `TeamService`, `AuthService`) ficam em
  `PsicoSaaS.Infrastructure` e usam o `AppDbContext` diretamente, sem repositórios genéricos. Contratos,
  DTOs, validação e regras de autorização (`AccessRules`) ficam em `PsicoSaaS.Application`. Evita uma
  camada de abstração sobre o EF sem uso real, mantendo as regras testáveis isoladamente.
- Duas camadas de autorização: políticas por papel nos controllers (`Policies`) e regras dependentes
  do recurso nos serviços (fonte final). Membros com vários papéis recebem a união das permissões.

| Papel | Ver pacientes | Cadastrar | Editar | Gerenciar vínculos | Equipe |
|---|---|---|---|---|---|
| Owner | todos | ✅ | ✅ | ✅ | ✅ (inclusive papel Owner) |
| ClinicAdmin | todos | ✅ | ✅ | ✅ | ✅ (exceto papel Owner) |
| Receptionist | todos | ✅ | ✅ | ✅ | ❌ |
| Financial | todos (leitura) | ❌ | ❌ | ❌ | ❌ |
| Psychologist | só vinculados | ✅ (vinculado automaticamente) | só vinculados | ❌ | ❌ |

- Paciente fora do escopo do usuário responde **404** (não revela existência); papel insuficiente
  sobre recurso visível responde **403**.
- O vínculo paciente ↔ psicólogo referencia `OrganizationMembership(OrganizationId, UserId)` por FK
  composta: o banco rejeita vínculo com profissional de outra organização mesmo que o serviço falhe.

## ADR-010 — Convite simulado de membros

- **Status:** substituída pela ADR-018 (17/11/2026)
- Não há envio de e-mail no protótipo. Ao adicionar um membro: se o e-mail não tem conta, ela é criada
  com a senha inicial informada pelo gestor (política do Identity aplicada); se já tem, a pessoa é
  associada à organização sem alterar a senha.
- **Limitação:** o gestor consegue inferir se um e-mail já possui conta no sistema (a senha inicial é
  ignorada e o nome exibido é o já cadastrado). Aceitável para o protótipo local; em produção, o fluxo
  deve ser um convite por e-mail com token, idêntico para contas novas e existentes.
- Desativar uma associação invalida imediatamente o access token (o tenant é revalidado a cada
  requisição) e o refresh; o login passa a responder 403 se não houver outra organização ativa.

## ADR-011 — Agenda: concorrência, regras e fuso horário

- **Status:** aceita (Fase 3)
- **Sobreposição:** o MySQL não tem *exclusion constraint*. Criar/reagendar roda em transação `READ COMMITTED`
  que primeiro bloqueia a linha da associação do profissional (`SELECT … FROM OrganizationMemberships … FOR UPDATE`)
  e só então verifica conflitos. Requisições simultâneas para o mesmo profissional ficam serializadas; o teste de
  integração dispara 6 requisições em paralelo e exige exatamente 1 sucesso. Ao trocar de profissional, as duas
  agendas são bloqueadas em ordem estável (evita *deadlock*).
- **Status que ocupam horário:** agendada, confirmada e concluída. Cancelada e falta liberam o horário.
- **Vínculo obrigatório:** só se agenda com psicólogo vinculado ao paciente. O acesso clínico (Fase 4) depende do
  vínculo, então o agendamento não o cria implicitamente — a recepção vincula explicitamente.
- **Visibilidade:** papéis administrativos e financeiro veem toda a agenda; psicólogo vê só as próprias consultas.
  Consulta fora do escopo responde 404.
- **Fuso:** a API recebe `DateTimeOffset` com deslocamento explícito e responde em UTC. O frontend converte para
  America/Sao_Paulo com `Intl.DateTimeFormat` (offset calculado por instante, inclusive para o horário de verão
  histórico), sem biblioteca de datas. Datas de calendário trafegam como `yyyy-MM-dd` e nunca passam por `Date` local.
- **Escopo adiado:** `OrganizationUnit`/`UnitId` (unidades da clínica) entra na Fase 7 com a tela de Configurações;
  sem tela de gestão de unidades, o campo não teria uso.

## ADR-012 — Prontuário e áudio: criptografia, acesso e retenção

- **Status:** aceita (Fase 4)
- **Criptografia:** `IClinicalDataProtector` (Data Protection; chaves protegidas por DPAPI no perfil do
  usuário Windows). Purposes `PsicoSaaS.ClinicalText.v1` (texto do registro, conteúdo **e justificativa** dos
  adendos — a justificativa pode mencionar informação clínica) e `PsicoSaaS.AudioFile.v1` (bytes do áudio).
  O domínio só recebe conteúdo já protegido. Falha de descriptografia vira `ProtectedContentUnreadableException`
  → 500 com mensagem genérica, sem conteúdo parcial; o log registra só o purpose.
- **Áudio em disco** (pasta movida pela ADR-019): `LocalEncryptedAudioStorage` grava em `App_Data/EncryptedAudio` (configurável em
  `AudioStorage:RootPath`, fora do wwwroot e ignorado pelo Git) com nome `{GUID}.bin`; escrita atômica
  (arquivo temporário + rename). O banco guarda só metadados (tipo, tamanho, duração, consentimento) e a chave
  lógica; o nome original do arquivo não é guardado. Validação por MIME type + extensão + assinatura
  (WebM, OGG, MP3, M4A/MP4, WAV) e limite de 25 MB (`AudioStorage:MaxSizeBytes`).
- **Reprodução:** somente `GET /api/audio/{id}` autenticado e autorizado, com `Cache-Control: no-store` e suporte a
  Range. Como o elemento `<audio>` não envia o Bearer token, o Angular baixa o Blob e usa URL `blob:` temporária,
  revogada ao trocar/sair.
- **Acesso clínico:** política `ClinicalAccess` (papel Psychologist; demais papéis → 403) + verificação no serviço
  de vínculo ativo com o paciente (sem vínculo ou outro tenant → 404). Rascunho: visível/editável só pelo autor.
  Finalizado: legível por psicólogos vinculados; imutável; adendos só do autor. Registro e áudio de uma consulta só
  pelo psicólogo da consulta. No máximo um registro por consulta (índice único).
- **Auditoria:** criação, edição, finalização, adendo, leitura de registro, upload, reprodução e exclusão de áudio,
  sempre sem conteúdo.
- **Retenção (protótipo):** registros clínicos não são excluídos. O autor pode excluir um áudio: o arquivo
  criptografado é apagado e os metadados ficam marcados como excluídos (trilha preservada). Política formal de
  retenção (prazos do CFP) fica para evolução futura.
- **Transcrição:** `ITranscriptionService` registrado como `DisabledTranscriptionService`; nenhum dado sai do
  ambiente local.
- **Testes:** usam `EphemeralDataProtectionProvider` e pasta temporária para áudio (o key ring real não é tocado);
  um teste unitário separado comprova que as chaves ficam cifradas por DPAPI no XML.

## ADR-013 — Financeiro: cobranças, pagamentos manuais e status derivados

- **Status:** aceita (Fase 5)
- **Modelo:** `Charge` (vinculada a uma consulta e ao paciente por FKs compostas) com vários `Payment`.
  Valores em `DECIMAL(12,2)`. Pagamento é **lançamento manual** por usuário autorizado; não há integração
  bancária nem confirmação automática.
- **Status:** gravados `Pending`, `PartiallyPaid`, `Paid`, `Cancelled`, `Refunded`. `Overdue` é **derivado** na
  leitura (em aberto e vencimento anterior a hoje no fuso de Brasília), inclusive no filtro da listagem — não
  depende de job agendado e nunca fica desatualizado.
- **Regras:** consulta cancelada não gera cobrança (RN-07); uma cobrança ativa por consulta — para gerar outra é
  preciso cancelar a existente (ação explícita, RN-11); pagamento > 0 e ≤ saldo (RN-08); data do pagamento não
  futura; cancelamento só sem pagamentos; com pagamentos, estorno (registro manual, sai dos valores recebidos).
- **Concorrência:** `PaidAmount` e `Status` são *concurrency tokens* (concorrência otimista). Lançamentos
  simultâneos na mesma cobrança: o segundo recebe 409 e não ultrapassa o saldo (teste com 5 requisições paralelas).
- **Acesso:** política `FinanceAccess` (Owner, ClinicAdmin, Financial). Recepção e psicólogos sem papel
  administrativo não acessam o financeiro; o financeiro não acessa conteúdo clínico.
- **Resumo:** recebido no período (por forma de pagamento, excluindo estornos), faturado no período (vencimento),
  saldo em aberto e vencido (totais atuais).
- **Correções durante a fase:** `[Range(typeof(decimal), "0.01", …)]` interpretava os limites com a cultura da
  máquina (pt-BR) e lançava exceção — os atributos agora usam `ParseLimitsInInvariantCulture`; o endpoint de
  consultas faturáveis divide períodos maiores em janelas de até 62 dias (limite da agenda), com teto de 180 dias.

## ADR-014 — WhatsApp: modo Demo, adaptador Meta Cloud e conteúdo restrito

- **Status:** aceita (Fase 6)
- **Gateway substituível:** `IWhatsAppGateway`. Padrão `DemoWhatsAppGateway` — nenhuma chamada de rede; a mensagem
  é registrada como `Simulated` e a interface oferece o link `https://wa.me/{55DDDnúmero}?text={mensagem codificada}`
  para o usuário abrir e enviar manualmente. `MetaWhatsAppCloudGateway` (WhatsApp Cloud API oficial, mensagem de
  modelo aprovado) só é registrado com `WhatsApp__Provider=MetaCloud` **e** todas as credenciais
  (`BaseUrl`, `ApiVersion`, `PhoneNumberId`, `AccessToken`, `TemplateName`); com configuração incompleta, permanece
  Demo. A versão da Graph API não é fixada no código. Token apenas em variável de ambiente/User Secrets.
- **Status visível (RN-12):** `Simulated` (Demo), `Submitted` (aceita pela API — não significa entregue/lida) ou
  `Failed`. A tela de Configurações mostra o modo em uso.
- **Sem lembretes repetidos (17/11/2026):** um lembrete com o mesmo texto da mesma cobrança não é gerado de novo em
  24 h se o anterior foi simulado ou enviado (`whatsapp.reminder-duplicated`); mudou saldo/vencimento/instruções,
  o anterior falhou ou foi descartado → permitido. Lembretes que o sistema não enviou (`Simulated`/`Failed`) podem
  ser **descartados** (`Discarded`, auditoria `whatsapp.reminder-discarded`): saem da cobrança, continuam no
  histórico e perdem o link `wa.me`. Mensagem `Submitted` já chegou ao paciente e não é descartável. A checagem não
  usa trava: dois cliques simultâneos ainda poderiam gerar dois registros (o botão fica desabilitado durante o envio).
- **Conteúdo:** montado pelo `ChargeMessageComposer` a partir de campos estruturados — primeiro nome, nome da
  organização, data da consulta, saldo atual, vencimento e instruções de pagamento da organização. A descrição livre
  da cobrança **não** entra (poderia conter informação clínica digitada por engano). Nenhum dado clínico é acessado.
- **Registro:** `WhatsAppMessage` gravado antes da chamada ao provedor (trilha mesmo em falha) e atualizado com o
  resultado; histórico com destinatário, data, tipo, modo, situação e identificador do provedor. Auditoria sem texto.
- **Regras:** só cobranças em aberto com saldo; acesso pela política `FinanceAccess`.
- **Instruções de pagamento:** novo campo `Organization.PaymentInstructions` (até 300 caracteres), editável por Owner
  e ClinicAdmin em Configurações (`GET/PUT /api/organizations/current/settings`).
- **Não utilizados:** automação do WhatsApp Web, Selenium, scraping ou APIs não oficiais.
- **Testes:** o adaptador Meta é testado com `HttpMessageHandler` falso (URL, cabeçalho Bearer, corpo do template,
  sucesso, recusa e indisponibilidade), sem rede; a integração roda em Demo.

## ADR-015 — Painel inicial por papel

- **Status:** aceita (17/11/2026)
- **Decisão:** um único endpoint `GET /api/dashboard/summary` agrega dados **reutilizando os serviços** de cada módulo
  (`IAppointmentService.ListAsync` para a agenda do dia e dos próximos 7 dias, `IFinanceService.GetSummaryAsync` para
  o mês). Assim o painel herda as mesmas regras de visibilidade, sem consultas paralelas que poderiam divergir.
- **Recorte por papel:** blocos não permitidos voltam `null` e não são calculados — financeiro só para
  Owner/ClinicAdmin/Financial; pacientes ativos para quem vê pacientes (psicólogo: só os vinculados); rascunhos de
  prontuário só para o psicólogo, **apenas a contagem** dos próprios rascunhos (nenhum conteúdo clínico).
- **Consequência:** algumas consultas extras por carregamento do painel, aceitáveis no volume de um consultório.

## ADR-016 — Unidades de atendimento

- **Status:** aceita (17/11/2026)
- **Decisão:** `OrganizationUnit` (nome único por organização, endereço opcional, ativa/inativa) e
  `Appointment.UnitId` opcional com FK composta `(OrganizationId, UnitId)`, como as demais referências.
- **Regras:** leitura por todos os membros (para agendar); gestão por Owner/ClinicAdmin. Unidades **não são
  excluídas**, só desativadas: consultas antigas mantêm a referência. Uma consulta nova não pode usar unidade
  inativa ou de outra organização (`appointment.unit-invalid`), mas uma remarcação pode manter a unidade atual
  mesmo que tenha sido desativada.

## ADR-017 — Recuperação de senha simulada

- **Status:** aceita (17/11/2026)
- **Contexto:** o MVP não tem provedor de e-mail, mas o fluxo de "esqueci minha senha" precisa ser demonstrável
  sem expor o token.
- **Decisão:** token do próprio Identity (`DataProtectorTokenProvider`, protegido pelas chaves DPAPI da aplicação),
  validade configurável (`PasswordReset:TokenLifespanMinutes`, padrão 60) e uso único — a redefinição troca o
  security stamp. A entrega passa por `IPasswordResetDelivery`:
  - `DevOutbox` (somente em Development, mesmo se configurado em outro ambiente): grava a mensagem como `.txt`
    em `%LOCALAPPDATA%\PsicoSaaS\DevOutbox` (ADR-019; originalmente `App_Data/DevOutbox`);
  - `None` (padrão): nada é entregue e um aviso é registrado.
- **Segurança:** `forgot-password` responde sempre 202, exista ou não a conta; o token nunca aparece na resposta
  nem em logs (só o nome do arquivo e o id do usuário); ambos os endpoints usam o rate limit de autenticação; a
  redefinição revoga **todos** os refresh tokens do usuário e libera um eventual bloqueio por tentativas.
- **Limitação conhecida:** o tempo de resposta para e-mails existentes e inexistentes não é equalizado (a geração do
  token e a gravação do arquivo só ocorrem no primeiro caso). Aceitável para execução local; em produção, a entrega
  deveria ser assíncrona (fila).

## ADR-018 — Convites de membros com aceite (substitui a ADR-010)

- **Status:** aceita (17/11/2026) — correção do achado A1 da auditoria técnica.
- **Problema:** "adicionar membro" associava imediatamente qualquer conta existente pelo e-mail, sem consentimento,
  e devolvia o nome cadastrado: um gestor de uma organização descobria se um e-mail tinha conta e o nome da pessoa
  em outra organização.
- **Decisão:** `POST /api/team/members` foi removido. O gestor cria um `OrganizationInvitation` (e-mail, nome
  digitado, papéis, validade de 7 dias) e a resposta/mensagem é idêntica para contas novas e existentes. A pessoa
  aceita pelo link (`/convite?token=...`):
  - conta existente: confirma a **própria senha** (falhas contam para o bloqueio, gravadas fora da transação);
  - conta nova: escolhe nome e senha.
  A associação só é criada no aceite, e a sessão começa na organização convidante.
- **Segurança:** token de 256 bits só como hash SHA-256 (índice único), uso único (`AcceptedAtUtc`/`RevokedAtUtc`
  como tokens de concorrência), reenviar invalida o anterior, endpoints anônimos com rate limit e token no corpo
  (nunca na URL). A busca do convite ignora o filtro de tenant, restrita ao hash do token.
- **Consequência:** cadastro de equipe deixa de definir senha inicial; fluxos de teste usam o mesmo caminho
  (`ClinicScenario` convida e aceita).

## ADR-019 — Dados locais fora do repositório, backup e verificação

- **Status:** aceita (17/11/2026) — correção do achado A2 da auditoria técnica.
- **Problema:** áudios e caixa de saída ficavam em `src/PsicoSaaS.Api/App_Data` (um `git clean -fdx` os apagava) e o
  key ring na pasta padrão do ASP.NET, compartilhada com outros apps; não havia backup testado. Sem as chaves, os
  prontuários e áudios ficam ilegíveis para sempre.
- **Decisão:**
  - `LocalDataPaths`: raiz `%LOCALAPPDATA%\PsicoSaaS` (`LocalData:RootPath`, só caminhos absolutos) com
    `DataProtection-Keys`, `EncryptedAudio` e `DevOutbox`; `PersistKeysToFileSystem` + `ProtectKeysWithDpapi`.
  - `LegacyLocalDataMigrator` na inicialização (antes do primeiro uso do Data Protection): **copia** as chaves da
    pasta antiga só se a nova estiver vazia e **move** áudios/mensagens sem sobrescrever; idempotente.
  - `--verify-protected-data` (`ProtectedDataVerifier`): abre todo o conteúdo protegido de todas as organizações e
    reporta só contagens. Ferramenta de linha de comando, sem endpoint HTTP.
  - `scripts/backup-local-data.ps1` e `scripts/restore-local-data.ps1` (manifesto com SHA-256, permissões só do
    usuário, credencial do MySQL por arquivo de opções temporário, restauração não destrutiva e verificação final).
- **Limitação:** backups dependem da DPAPI do usuário Windows; portabilidade entre máquinas exigiria proteger o key
  ring com certificado.

## ADR-020 — Consistência entre agenda e financeiro

- **Status:** aceita (17/11/2026) — achado M4 da auditoria.
- **Problema:** cancelar, remarcar ou mudar o preço de uma consulta não afetava a cobrança: uma sessão cancelada
  continuava "Pendente" e podia receber lembrete; a cobrança vencia antes da nova data; o valor divergia.
- **Decisões** (aplicadas pelo `AppointmentService` na mesma gravação da consulta, com auditoria):
  - **Cancelar:** cobrança pendente e sem pagamento é cancelada com motivo (`Charge.CancelledWithAppointmentReason`;
    o registro nunca é apagado). Com pagamento ativo, o cancelamento é **recusado** (`appointment.charge-paid`): o
    dinheiro só se move por ação explícita do financeiro (estorno). Política de cobrar cancelamento tardio: registrar
    como falta.
  - **Falta:** cobrança mantida e lembrete permitido; quem não cobra falta cancela a cobrança manualmente.
  - **Remarcar:** sem pagamento, o vencimento acompanha a nova data **se** era a data da sessão (e a descrição padrão
    é atualizada); o valor acompanha o novo preço **se** era o preço anterior — valores/vencimentos ajustados à mão são
    preservados. Preço zero cancela a cobrança. Com pagamento, a troca de preço é recusada
    (`appointment.price-locked`); a de data é permitida e não mexe na cobrança.
  - **Lembrete:** recusado se a consulta está cancelada (`whatsapp.appointment-cancelled`), mesmo para dados antigos.
  - **Dados antigos:** a migration `EnforceChargeConsistency` cancela cobranças pendentes e sem pagamento de
    consultas já canceladas, com motivo próprio.
- **Concorrência:** um pagamento gravado entre a leitura e a alteração da cobrança faz a gravação falhar (`PaidAmount`
  e `Status` são tokens de concorrência) → 409.

## ADR-021 — Garantias no banco e renovação atômica

- **Status:** aceita (17/11/2026) — achado M5.
- **Uma cobrança ativa por consulta:** coluna gerada `ActiveAppointmentId` (= `AppointmentId` enquanto a cobrança não
  está cancelada; senão `NULL`) com índice único `UX_Charges_OrganizationId_ActiveAppointmentId`. O provedor criou a
  coluna como VIRTUAL; o InnoDB indexa colunas virtuais, e a garantia vale também para gravações fora da aplicação.
  A violação (MySQL 1062) vira `charge.duplicated`.
- **Refresh token:** a rotação reivindica o token com `ExecuteUpdate … WHERE RevokedAtUtc IS NULL` dentro de uma
  transação; só quem afetou 1 linha emite o novo token. As demais recebem 409 `auth.refresh-in-progress` sem apagar
  o cookie, e o Angular repete uma vez (outra aba já gravou o cookie novo). Reapresentar um token rotacionado há menos
  de 30 s é tratado como corrida, não como roubo; depois disso, revoga a família (reuso).
- **Testes:** requisições paralelas reais (cobranças, pagamentos, refresh), inserção direta no banco recusada pelo índice
  e teste de mutação: sem o claim atômico, 8 renovações simultâneas venceram (o teste falha).

## ADR-022 — Access token vinculado à sessão

- **Status:** aceita (17/11/2026) — achado M1.
- **Decisão:** o JWT leva `sid` (FamilyId do refresh token). O `TenantResolver` exige, a cada requisição, um refresh
  token ativo daquela família para o mesmo usuário e organização. Assim logout (revoga a família), redefinição de senha
  (revoga todas), reuso detectado e troca de organização invalidam o access token imediatamente. A rotação mantém a
  família ativa (o token anterior da mesma sessão segue válido até expirar).
- **Custo:** uma consulta indexada por `FamilyId` a cada requisição autenticada.
- **Compatibilidade:** tokens antigos (sem `sid`) são recusados; o Angular renova pelo cookie e segue.

## ADR-023 — Proteção do login contra enumeração e bloqueio por terceiros

- **Status:** aceita (17/11/2026) — achado M2.
- **Decisões:** `PasswordAttemptGuard` (login e aceite de convite):
  - mesma mensagem (`AuthService.InvalidCredentialsMessage`) e mesmo custo para e-mail inexistente (verificação contra
    hash fictício), senha errada e bloqueio;
  - bloqueio em janela fixa de 15 min: 5 falhas por origem (e-mail + IP) bloqueiam só a origem; 20 falhas somadas
    bloqueiam a conta (ataque distribuído, exige ≥ 4 origens). O contador do Identity deixou de ser incrementado (ele
    bloqueava a conta para todos após 5 erros de qualquer origem); um bloqueio já gravado continua respeitado;
  - redefinição de senha libera a conta; login bem-sucedido zera a origem.
  - cadastro: mensagem genérica para e-mail já usado e limite próprio (5/10 min por IP).
- **Limitações:** contadores em memória (instância única, zeram ao reiniciar); localmente todas as requisições vêm do
  mesmo IP, então a separação por origem só tem efeito real com clientes em máquinas diferentes; o cadastro ainda
  permite inferir contas sem verificação de e-mail.

## ADR-024 — Cabeçalhos de segurança HTTP

- **Status:** aceita (17/11/2026) — achado M3.
- **API** (`SecurityHeaders`, aplicado em `OnStarting` para valer também em erros e páginas de status):
  `X-Content-Type-Options: nosniff`, `X-Frame-Options: DENY`, CSP `default-src 'none'; frame-ancestors 'none';
  base-uri 'none'; form-action 'none'` (a API só devolve JSON e áudio), `Referrer-Policy: no-referrer`,
  `Permissions-Policy` restritiva, COOP/CORP `same-origin` e `Cache-Control: no-store` em `/api`. O Swagger UI
  (só em Development) recebe CSP própria, ainda sem frames. `Server: Kestrel` desligado (`AddServerHeader = false`).
- **Frontend** (`ng serve`, `angular.json → serve.options.headers`): `script-src 'self'` (nenhum script inline),
  `style-src 'self' 'unsafe-inline' https://fonts.googleapis.com` (estilos de componentes do Angular/Material),
  `font-src https://fonts.gstatic.com`, `media-src/img-src blob:` (áudio), `connect-src 'self' ws://localhost:4200`
  (recarga do dev server), `frame-ancestors 'none'`, `object-src 'none'`; mais `nosniff`, `DENY`,
  `Referrer-Policy: no-referrer` (protege tokens de convite/redefinição na URL) e `Permissions-Policy` com microfone
  só para o próprio site.
- **Validação:** `SecurityHeadersTests` (API, inclusive 400/401/403/404) e `scripts/check-security-headers.ps1`
  (API e frontend em execução, inclusive ausência de `Server`); navegador sem violações de CSP (login, painel,
  atendimento com áudio, auditoria).
- **Limitações:** `'unsafe-inline'` em estilos (nonce exigiria servidor gerando HTML por requisição); fontes do Google
  ainda externas (achado baixo B1); um modo de produção servindo o build com os mesmos cabeçalhos fica para o M9.

## ADR-025 — Gerenciamento de sessões

- **Status:** aceita (17/11/2026) — achado M8.
- **Expiração:** inatividade de 7 dias (renovada a cada uso) **e** limite absoluto de 30 dias a partir do login
  (`Jwt:SessionAbsoluteDays`). O limite é copiado em cada rotação e nenhum token passa dele; trocar de organização herda
  o limite da sessão atual. Sessões antigas receberam início = criação do token e limite de 30 dias (migration
  `AddSessionManagementAndSecurityEvents`).
- **Dados da sessão:** navegador (User-Agent, exibido como "Chrome no Windows") e IP **mascarado** (192.168.0.x).
- **Endpoints:** `GET /api/auth/sessions`, `DELETE /api/auth/sessions/{id}` (só do próprio usuário; a atual também
  apaga o cookie), `POST /api/auth/sessions/revoke-others`.
- **Troca de senha:** `POST /api/auth/change-password` exige a senha atual com o mesmo limitador do login, recusa
  senha igual, encerra **todas** as sessões (inclusive a atual) e devolve uma sessão nova para o navegador que trocou.
  Graças ao `sid` (ADR-022), os access tokens antigos param na hora.
- **Tela:** "Minha conta" (menu do usuário).

## ADR-026 — Auditoria administrativa e de segurança

- **Status:** aceita (17/11/2026) — achado M10.
- **Modelo:** nova tabela `SecurityEvents` (não tenant-owned, organização opcional) para falhas/bloqueios de login,
  logout, reuso de token, redefinição (pedido, falha, conclusão), troca de senha, encerramento de sessões, falha ao
  aceitar convite, acesso negado (403 de política, via `IAuthorizationMiddlewareResultHandler`, e de regra de recurso) e
  tentativa de gravar fora da organização. As operações administrativas continuam em `AuditLogs` (equipe, convites,
  pacientes, agenda, financeiro, prontuário sem conteúdo, login, troca de senha).
- **Gravação:** `ISecurityEventRecorder` grava em escopo/`DbContext` próprio — o evento persiste mesmo quando a
  requisição falha e não arrasta alterações pendentes; falha ao gravar só gera log técnico.
- **Minimização:** nunca senha, token, link com token ou conteúdo clínico (há teste varrendo os registros); IP mascarado;
  detalhes curtos e técnicos ("GET /api/charges — papel sem permissão").
- **Consulta:** `GET /api/audit/events` e `/api/audit/filters` (política `AuditView` = Owner/ClinicAdmin), unindo as
  duas fontes, restrita às organizações que a pessoa **administra** (calculadas no servidor; pedir outra → 403).
  Eventos sem organização aparecem para os administradores das organizações de que o usuário do evento é membro;
  tentativas com e-mail inexistente ficam só no banco. Filtros: período (padrão 30 dias, máximo 1 ano),
  organização, usuário, categoria e tipo; paginação.
- **Tela:** "Auditoria" (menu, Owner/ClinicAdmin).
- **Limitações:** sem retenção/expurgo automático, sem exportação e sem imutabilidade criptográfica (registros podem ser
  alterados por quem tem acesso ao banco).

## ADR-027 — Separação Application × Infrastructure

- **Status:** aceita (opção B), em migração — piloto e fase 2 concluídos (17/11/2026) — achado M6. Detalhes em [proposta-camada-application.md](proposta-camada-application.md).
- **Diagnóstico:** Domain e Application não dependem de EF Core (agora garantido por `ArchitectureTests`), mas todos os
  casos de uso estão em serviços da Infrastructure que usam `AppDbContext`/`UserManager` diretamente.
- **Recomendação:** repositórios por agregado + serviços de consulta (projeções) + `IUnitOfWork`/`IScheduleLock`/
  `IIdentityAccounts`/`ISessionStore`, migrando um módulo por vez (piloto: Unidades), sem mudar contratos HTTP nem banco.
- **Piloto aprovado e concluído (17/11/2026):** Unidades migradas — `OrganizationUnitUseCases` em Application com
  `IOrganizationUnitRepository`, `IOrganizationUnitQueries` e `IUnitOfWork`; implementações EF em Infrastructure;
  testes unitários sem banco e regras de arquitetura para módulos migrados.
- **Fase 2 concluída (17/11/2026):** Financeiro, WhatsApp e Configurações migrados (`FinanceUseCases`,
  `WhatsAppUseCases`, `OrganizationSettingsUseCases`; stores `EfFinanceStore`/`EfWhatsAppStore`). `EfUnitOfWork`
  traduz concorrência e índice único em exceções de Application (`ConcurrencyConflictException`,
  `UniqueConstraintViolationException` com nomes em `UniqueConstraints`), sem mudar o modelo nem o contrato HTTP.
  Fases 3–7 dependem de nova aprovação.

## ADR-028 — Sobreposição configurável na agenda e `IPaymentGateway`

- **Status:** aceita (17/11/2026) — itens da especificação (§4.3 e §10.2) que estavam ausentes na conferência do MVP.
- **Sobreposição:** a especificação pede impedir sobreposição "exceto quando explicitamente permitido por
  configuração". Optou-se por uma opção do servidor, `Scheduling:AllowOverlappingAppointments` (padrão `false`),
  lida por `ISchedulingPolicy` (Application) e implementada com `IOptions` na Infrastructure. Vale para toda a
  instalação, como o modo do WhatsApp; uma regra por organização exigiria migration, tela de edição e auditoria
  sem demanda concreta no protótipo. Ligada, só a checagem de conflito é ignorada: o bloqueio da agenda
  (`SELECT … FOR UPDATE`), vínculo paciente–psicólogo, paciente ativo e unidade continuam valendo.
  `GET /api/organizations/current/settings` expõe `allowsOverlappingAppointments` (somente leitura) e a tela
  Configurações mostra a regra em uso.
- **`IPaymentGateway`:** interface em Application (`CreatePaymentLinkAsync`) como ponto de extensão, **sem
  implementação**. Pagamentos continuam manuais; um teste de arquitetura falha se alguma classe implementar a
  interface, para que nenhuma confirmação bancária simulada entre sem a integração real (webhook assinado e
  idempotente, referência do provedor na auditoria, lançamento manual mantido).

## ADR-029 — Mapa mental do paciente

- **Status:** aceita (07/12/2026) — nova área na página do paciente (proposta 1 dos mock-ups, com modo ampliado da proposta 3).
- **Escopo:** quadro simples, no estilo de um canvas: blocos de nota, tema central, áudio, imagem e trecho de
  registro, com conexões entre eles. Um mapa por paciente, compartilhado pelos psicólogos vinculados.
- **Acesso:** mesma regra do prontuário — política `ClinicalAccess` (papel Psicólogo, senão 403) e vínculo ativo com o
  paciente (senão 404, sem revelar a existência). Quem não tem o papel Psicólogo (administração, recepção,
  financeiro) não vê o mapa nem a aba.
- **Armazenamento:** o documento inteiro (blocos e conexões) é um JSON criptografado com o mesmo propósito do texto
  clínico (`PsicoSaaS.ClinicalText.v1`) em `PatientMindMaps.ContentProtected`. Não há colunas por bloco: o mapa é
  sempre lido e salvo inteiro, e nenhum texto clínico fica em claro no banco. Imagens (PNG, JPEG ou WebP, conferidos
  pelos bytes iniciais; até 5 MB) ficam em `MindMapImages`, criptografadas com um propósito próprio
  (`PsicoSaaS.ClinicalAttachment.v1`). Áudios e registros **não são copiados**: o bloco guarda só o id, validado
  contra os áudios não excluídos e os registros finalizados do mesmo paciente; o trecho citado faz parte do JSON
  criptografado.
- **Concorrência:** `Version` é token de concorrência. O cliente envia a versão que leu; versão diferente → 409 e a
  tela recarrega a versão do servidor. O salvamento é automático (1 s após a última alteração).
- **Limites:** 200 blocos, 400 conexões, título até 120 e texto até 2.000 caracteres, cores de uma lista fechada,
  ids `[A-Za-z0-9_-]{1,40}`, sem conexões duplicadas (em qualquer sentido) nem apontando para blocos inexistentes.
- **Auditoria:** `clinical.mindmap.viewed`, `clinical.mindmap.updated` (só contagens), `clinical.mindmap.image-uploaded`
  e `clinical.mindmap.image-viewed`. Ouvir um áudio pelo mapa usa o endpoint de áudio de sempre, já auditado.
- **Arquitetura:** segue o ADR-027 desde o início — `MindMapUseCases` em Application com `IMindMapRepository`,
  `IMindMapQueries`, `IPatientClinicalAccess` e `IUnitOfWork`; `EfMindMapStore` em Infrastructure.
- **Alternativas descartadas:** tabelas normalizadas por bloco/conexão (mais migrations e consultas, e cada texto
  precisaria ser criptografado separadamente, sem ganho para um mapa que é sempre carregado inteiro); imagens no
  disco como os áudios (o limite de 5 MB e o volume esperado permitem manter tudo no banco e no backup do MySQL).

## ADR-030 — Página inicial centrada em atendimentos e pacientes

- **Status:** aceita (07/12/2026) — proposta 6 dos mock-ups (complementa o ADR-015).
- **Decisão:** a página inicial passa a mostrar **um dia escolhido** numa faixa de 7 dias, com os atendimentos em
  cards de paciente e o próximo atendimento em destaque; pacientes e pendências ficam ao lado e o financeiro do mês,
  discreto, no fim. Novo endpoint `GET /api/dashboard/day`; `/summary` ganha `patientsWithoutReturn` e `attention`
  (campos novos, contrato compatível).
- **Mesmas regras de visibilidade:** consultas e contagens da semana vêm de `IAppointmentService.ListAsync`; pacientes,
  de `PatientVisibility`. Situação do registro, contagens de registros e de áudios e data do último registro só
  aparecem quando a consulta é **do próprio psicólogo** (`CanAccessClinical`). Nenhum texto clínico sai do endpoint.
  Pendências de rascunho só para o psicólogo; financeiro continua só para papéis financeiros.
- **Limites:** datas a até 366 dias de hoje (senão 422 `dashboard.date-range`); a faixa tem sempre 7 dias a partir de
  `weekStart`; até 6 pacientes em "Precisam de atenção" (rascunho, falta sem nova consulta, 30 dias sem consulta).
- **Frontend:** a página recarrega ao trocar de organização (a rota `/` reaproveita o componente) e cancela a
  requisição anterior a cada nova carga, para nunca exibir dados de outra organização ou de outro dia. O nome do
  psicólogo só aparece em clínicas, para quem não é apenas psicólogo.
- **Seletor de dia (08/12/2026, variação 3A dos mock-ups):** pílulas com o dia e um contador de consultas; período,
  setas e "Hoje" ao lado do título. "Hoje" mantém a faixa atual se ela contém hoje; senão a faixa volta a começar
  hoje, como ao abrir a página. No celular as pílulas rolam de lado.
- **Arquitetura:** o painel continua em Infrastructure com `AppDbContext` (fora das fases já migradas do ADR-027).

## ADR-031 — Atendimento em etapas e campo "Para a próxima sessão"

- **Status:** aceita (07/12/2026) — proposta 4 dos mock-ups da página de atendimento.
- **Decisão:** a página de atendimento é dividida em quatro etapas — **Preparar** (o que retomar), **Sessão** (áudio e
  anotações rápidas), **Registro** (evolução clínica) e **Concluir** (finalizar registro, concluir consulta e marcar
  retorno). A etapa inicial depende da consulta e do registro: finalizado → Concluir; consulta encerrada → Registro;
  durante o horário → Sessão; antes do início → Preparar (ou Sessão, se já houver rascunho).
- **Campo próprio:** `ClinicalRecord.NextSessionNotesProtected` (opcional, até 2.000 caracteres) guarda o que retomar
  na próxima sessão. É criptografado como o texto do registro (`PsicoSaaS.ClinicalText.v1`), segue as mesmas regras de
  rascunho (só o autor edita) e fica **imutável após a finalização**; correções vão para adendos. Migration
  `AddClinicalRecordNextSessionNotes`.
- **"Para lembrar":** `GET /api/appointments/{id}/clinical-context` devolve o número da sessão (consultas concluídas
  com o mesmo profissional + 1), a próxima consulta marcada e o último registro **finalizado** do paciente antes
  desta consulta. Rascunhos nunca aparecem. Mesmo acesso do prontuário (psicólogo vinculado); quando há texto, a
  leitura é auditada como `clinical.record.next-session-viewed`, sem conteúdo.
- **Frontend:** um único editor e um único painel de áudio ficam montados e mudam de área no grid a cada etapa, então
  trocar de etapa não perde texto nem interrompe uma gravação. Salvamento automático 2,5 s após a última alteração
  (e ao sair da página); o texto digitado durante um salvamento não é sobrescrito pela resposta. Finalizar salva
  antes as alterações pendentes.
- **Alternativas descartadas:** extrair "Para lembrar" do fim do texto do registro (frágil e misturaria o que é
  evolução com o que é lembrete); um campo editável depois de finalizado (quebraria a imutabilidade do prontuário).

## ADR-032 — Página da cobrança com histórico, estorno e conta do paciente

- **Status:** aceita (07/12/2026) — proposta 1b dos mock-ups da tela de cobrança.
- **Decisão:** a página da cobrança mostra primeiro quanto falta receber (barra do recebido) e o lançamento rápido do
  pagamento, com o saldo sugerido e o quanto vai restar. Embaixo, um histórico em linha do tempo; ao lado, as
  cobranças do paciente com o total em aberto e o lembrete por WhatsApp. Cancelar e estornar saem do menu de
  "Outras ações" para áreas próprias.
- **Sem mudança na API:** o histórico é montado no navegador (`buildChargeTimeline`) a partir da cobrança (criação,
  vencimento, pagamentos) e dos lembretes que o componente de WhatsApp já carrega; o saldo após cada pagamento e o
  saldo no vencimento são calculados pelos pagamentos. As cobranças do paciente vêm de `GET /api/charges?patientId=`
  (até 100, mais recentes primeiro); o card mostra 5 e sempre inclui a atual.
- **Estorno:** continua valendo para a cobrança inteira, com motivo obrigatório (3–500 caracteres). A área mostra o
  valor estornado e o efeito, e só envia depois de uma confirmação explícita (checagem da tela). Antes do primeiro
  pagamento, a mesma área oferece o cancelamento.
- **Confirmações na própria tela:** descartar lembrete e excluir gravação de áudio pedem confirmação dentro do
  próprio cartão ("Voltar" / ação), sem `confirm()` nativo, que alguns navegadores embutidos respondem como
  cancelado sem mostrar nada. Quando a API recusa um lembrete repetido (`whatsapp.reminder-duplicated`, lido do
  `code` do Problem Details via `ApiError.code`), a tela destaca e rola até o lembrete ativo que bloqueia o novo.
- **Limitações conhecidas:** a data do estorno ou cancelamento não aparece no histórico (a cobrança não guarda esse
  instante no contrato atual); pagamentos têm só a data, então a hora usada para ordenar é a do lançamento quando foi
  no mesmo dia.

## ADR-033 — Página do financeiro com faixas de atraso, histórico e quadro

- **Status:** aceita (07/12/2026) — proposta 1b dos mock-ups do financeiro, com o "A receber" da proposta 3 e o
  quadro da proposta 4 como visualização alternativa.
- **Decisão:** o painel do mês mostra o saldo a receber dividido em faixas (a vencer, 1–7, 8–30 e mais de 30 dias de
  atraso), que também filtram a lista; ao lado, recebido por forma de pagamento e faturado. Abaixo, o gráfico de
  6 meses (o mês corrente marcado como parcial, com a média dos meses fechados) e "Para cobrar hoje", com as
  vencidas da mais antiga para a mais recente e lembrete por WhatsApp em um clique. As cobranças têm duas
  visualizações, Lista e Quadro (vencidas, até 7 dias, depois e pagamentos do mês); a escolha fica no
  `localStorage` do navegador.
- **Abrir a cobrança:** cada linha e cada cartão têm um botão "Abrir"; o nome do paciente deixa de ser link.
- **API:** filtros novos na lista de cobranças (`open`, `professionalUserId`, `search`, `sort`),
  `openPatients` e `aging` no resumo, e os endpoints `GET /api/finance/monthly` e `GET /api/finance/payments`.
  As faixas são calculadas pelo vencimento em relação a hoje (São Paulo); o resumo continua considerando todas as
  cobranças em aberto, não só as do mês. Sem migration.
- **Lembrete pela lista:** no modo Demo, o aviso oferece "Abrir no WhatsApp" (link `wa.me`); lembrete repetido
  (`whatsapp.reminder-duplicated`) oferece abrir a cobrança, onde o lembrete existente fica destacado (ADR-032).
- **Limitações conhecidas:** cada coluna do quadro traz até 30 cartões e soma os valores carregados; "Para cobrar
  hoje" carrega até 50 vencidas. O histórico agrega no servidor por mês em memória, adequado ao volume de um
  consultório ou clínica pequena.

## ADR-034 — Lista de pacientes com resumo, filtros rápidos e acompanhamento

- **Status:** aceita (08/12/2026) — proposta 1b dos mock-ups de pacientes: a lista da proposta 1 com a
  visualização em cards e os filtros rápidos da proposta 2. Os quadros de resumo e os filtros rápidos ficam juntos
  e aplicam o mesmo filtro.
- **Decisão:** o topo mostra quadros clicáveis:
  - Ativos;
  - Consulta nos próximos 7 dias;
  - Sem retorno marcado;
  - Com cobrança vencida (só papéis financeiros);
  - Novos em 30 dias.

  Abaixo ficam os filtros rápidos com contagem, a busca, o seletor de psicólogo (com "Sem psicólogo"), a
  ordenação (nome, próxima consulta ou última consulta) e Lista/Cards. A escolha de visualização continua no
  `localStorage`.
- **Lista:** colunas Paciente (com "Novo"), Psicólogo, Última consulta (com a falta ou desmarcação, ou há quantos
  dias, quando não há retorno), Próxima consulta, Financeiro (só papéis financeiros) e Situação, com o botão
  "Abrir".
- **Cards:** a próxima consulta ou o motivo de atenção aparece em destaque, com etiquetas de ritmo, "Novo" e saldo.
  A ação ao lado de "Abrir" depende da situação:
  - "Agendar": abre o agendamento com o paciente já escolhido;
  - "Vincular psicólogo": quando não há psicólogo;
  - "Editar dados": quando o paciente está inativo.

  O WhatsApp abre a conversa (`wa.me`) sem mensagem pronta e sem dado clínico.
- **Regras:**
  - "Sem retorno": paciente ativo, com psicólogo e sem consulta agendada ou confirmada no futuro.
  - "Próximos 7 dias": de hoje até hoje + 6, no fuso de São Paulo.
  - "Novo": cadastrado nos últimos 30 dias.
  - O ritmo (semanal, quinzenal, mensal) é uma estimativa: a mediana dos intervalos entre as últimas sessões
    realizadas (no mínimo 3).
- **Visibilidade:**
  - Os campos de consulta seguem a agenda: o psicólogo só vê as próprias consultas, mesmo de paciente que divide
    com outro profissional.
  - Saldo, quadro e filtro de cobrança vencida são só para Owner, ClinicAdmin e Financial; para os demais papéis,
    o filtro `Overdue` responde 403.
- **API:** `filter`, `sort` e `unassigned` em `GET /api/patients`, campos novos no item e
  `GET /api/patients/summary`. Os dados são calculados em consultas agrupadas por página. Sem migration.

## ADR-035 — Massa de demonstração com 10 organizações (seed determinístico por comando)

- **Status:** aceita (08/12/2026).
- **Contexto:** o seed pequeno (duas organizações, quatro pacientes) não exercita listas, filtros, indicadores
  financeiros nem o isolamento entre muitos tenants. O portfólio e os testes funcionais precisam de uma base maior
  e variada, sem dados reais e sem contornar as regras do domínio.
- **Decisão:** um comando explícito, só em Development, separado do seed que roda na subida da API:
  - `dotnet run --project src/PsicoSaaS.Api -- --seed-demo-data` cria a massa;
  - `--reset-demo-data` a remove, depois que a frase `APAGAR DADOS DEMO` é digitada.

  O seed pequeno continua igual, e a API não sobe nesses modos.
- **Catálogo fixo** (`Seeding/Demo/DemoCatalog.cs`). São 10 organizações com "(Demo)" no nome:
  - 4 consultórios autônomos;
  - 3 clínicas pequenas, com 2 a 3 psicólogos;
  - 2 clínicas médias, com 4 a 5 psicólogos;
  - 1 clínica maior, com 6 psicólogos.

  Ao todo são 39 usuários, 24 deles psicólogos; dois atendem em duas organizações. Os papéis cobrem Owner,
  ClinicAdmin, Psychologist, Receptionist e Financial, com as mesmas combinações que o cadastro e os convites
  permitem. Cada membro tem uma grade (dias, horário, duração e valor). Os e-mails dos membros ficam em
  `@demo.psicosaas.test`; os dos pacientes e convidados, em `example.com`/`example.test`.
- **Geração** (`DemoDataGenerator`):
  - **Entidades:** construtores e métodos do domínio (`Confirm`, `Complete`, `MarkNoShow`, `Cancel`,
    `Reschedule`, `RegisterPayment`, `Refund`, `Finalize`, `AddAddendum`, `Accept`, `Revoke`), sem SQL.
  - **Regras dos serviços aplicadas e testadas:**
    - consulta em aberto só para paciente ativo e com vínculo ativo;
    - profissional com papel Psychologist;
    - sem sobreposição na agenda do profissional, inclusive entre organizações, nem na do paciente;
    - cobrança nunca para consulta cancelada (salvo a cancelada ou estornada junto com ela) e no máximo uma
      ativa por consulta;
    - pagamento dentro do saldo e sem data futura, lançado por um papel financeiro;
    - registro clínico só do psicólogo da consulta realizada, no máximo um por consulta.
  - **Pacientes:**
    - têm perfis de acompanhamento: longo, em andamento, encerrado (com alta e paciente inativo), poucas
      sessões sem retorno, aguardando a primeira consulta, mensal, sem consulta e sem psicólogo;
    - os primeiros pacientes de cada organização cobrem todos esses perfis;
    - o ritmo é semanal, quinzenal ou mensal, em dia e horário fixos.
  - **Agenda:** vai de 182 dias atrás a 60 dias à frente, sem atendimento entre 24/12 e 01/01.
  - **Financeiro:** cada organização tem uma regra de vencimento (no dia, 7 dias depois ou dia 10 do mês
    seguinte) e cada paciente um perfil de pagamento (em dia, atrasado, parcial, inadimplente). Daí saem
    cobranças pagas, parciais, pendentes, vencidas (situação calculada), canceladas e estornadas.
  - **Prontuário:** texto sintético escrito para o projeto (`DemoClinicalTexts`), sem nomes. Só existe em
    memória e é protegido com o `IClinicalDataProtector` da aplicação antes de criar o registro.
  - **Convites:** o token é aleatório e só o hash fica no banco. Há convites aceitos (ligados aos membros),
    pendentes, expirados e revogados, um deles revogado por reenvio.
  - **Determinismo:** `Random` com semente fixa por organização. A mesma data de referência gera os mesmos dados;
    em outro dia, a mesma distribuição desloca-se no tempo. Os IDs continuam UUID v7.
- **Gravação** (`DemoDataSeeder`):
  - Cada organização é gravada numa transação, com ela como organização ativa: o `SaveChanges` recusa gravar em
    outra, e as FKs compostas impedem referência cruzada.
  - Usuários são criados pelo `UserManager`, com a senha `DemoPassword` guardada como hash.
  - Idempotente: uma organização do catálogo que já existe é pulada, e nada fora do catálogo é alterado.
  - Não envia e-mail nem WhatsApp, não cria mensagens e não chama integração externa.
  - O log e a saída do comando mostram só contagens.
- **Remoção:** apaga só as organizações do catálogo cujos membros são todos usuários do catálogo, com todos os
  seus dados (inclusive auditoria, mensagens, mapas mentais e arquivos de áudio de quem usou a demo). Também apaga
  os usuários do catálogo que ficaram sem organização. Uma organização do catálogo com qualquer outro membro é
  preservada. Cada organização é removida numa transação.
- **Limitações:**
  - `Patient` não tem endereço: os endereços fictícios ficam nas unidades das clínicas, para não criar migration
    só para a demonstração.
  - O CPF é opcional e não é gerado.
  - "Remarcada" não é um status: é a remarcação real (`Reschedule`) com a observação "Remarcada a pedido do
    paciente".
  - O texto clínico usa o key ring de quem executa: rode o comando no mesmo perfil do Windows e na mesma pasta
    de dados da API.
- **Testes:**
  - `DemoDataGeneratorTests` (sem banco, em três datas de referência): volumes, cenários, regras de agenda,
    financeiro, prontuário, convites e determinismo.
  - `DemoDataSeedTests` (MySQL): idempotência, integridade entre organizações, criptografia, isolamento pela API
    (404 para dados de outra organização e na troca de organização; 404 no prontuário sem vínculo e 403 para a
    recepção) e remoção restrita à demonstração.

## ADR-007 — Identificadores e tipos de dados

- **Status:** aceita
- IDs `Guid` v7 (`Guid.CreateVersion7()`), ordenáveis e não enumeráveis.
- Datas em `DateTime` UTC (`datetime(6)`); exibição no Angular em `America/Sao_Paulo`.
- Valores monetários em `decimal` com `HasPrecision(12, 2)`.
- FKs compostas `(OrganizationId, XId)` para impedir referências entre tenants no próprio banco;
  profissional referenciado via `OrganizationMembership(OrganizationId, UserId)`.
