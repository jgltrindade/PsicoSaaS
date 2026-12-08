# API do PsicoSaaS

Referência resumida dos endpoints REST. O contrato completo (schemas, códigos de resposta) é gerado pela
própria API em OpenAPI e pode ser explorado no Swagger UI em Development:
`https://localhost:7109/swagger`.

## Convenções

- **Base:** `https://localhost:7109/api` (o Angular usa `/api` via `proxy.conf.json`).
- **Autenticação:** `Authorization: Bearer <access token>` (JWT de 15 min, vinculado à sessão: deixa de valer na hora
  após logout, redefinição de senha ou troca de organização). Todos os endpoints exigem
  autenticação, exceto os marcados como *anônimo*. O refresh token trafega só no cookie
  `psicosaas_rt` (`HttpOnly`, `Secure`, `SameSite=Strict`, `Path=/api`).
- **Organização ativa:** vem do token e é revalidada no banco a cada requisição. Recursos de outra
  organização respondem **404** (não se confirma a existência).
- **Datas:** instantes em UTC (`...Z`); ao agendar, envie o horário local com deslocamento explícito
  (`2030-01-07T09:00:00-03:00`). Datas sem hora (`yyyy-MM-dd`) seguem o calendário de São Paulo.
- **Erros:** `application/problem+json` (RFC 9457).
  - `400` validação (`errors` por campo);
  - `401` sem sessão; `403` papel sem permissão; `404` inexistente ou de outra organização;
  - `409` conflito de concorrência (recarregue e tente de novo);
  - `422` regra de negócio, com `code` estável (ex.: `appointment.overlap`, `auth.reset-invalid`);
  - `429` limite de tentativas (endpoints de autenticação).
- **Cabeçalhos:** toda resposta leva CSP restritiva, `nosniff`, `X-Frame-Options: DENY`, `Referrer-Policy: no-referrer` e
  `Cache-Control: no-store` (ADR-024).
- **Paginação:** `?page=1&pageSize=20` → `{ items, page, pageSize, totalCount }`.

## Papéis e políticas

| Política | Papéis |
|---|---|
| `PatientsWrite` | Owner, ClinicAdmin, Receptionist, Psychologist (este só nos próprios pacientes) |
| `PatientAssignmentsManage` | Owner, ClinicAdmin, Receptionist |
| `TeamManage` | Owner, ClinicAdmin |
| `AppointmentsWrite` | Owner, ClinicAdmin, Receptionist, Psychologist (este só nas próprias consultas) |
| `ClinicalAccess` | Psychologist **com vínculo ativo** ao paciente (nenhum papel administrativo concede) |
| `FinanceAccess` | Owner, ClinicAdmin, Financial |
| `OrganizationSettings` | Owner, ClinicAdmin |

## Saúde

| Método | Rota | Acesso | Descrição |
|---|---|---|---|
| GET | `/health` | anônimo | Health check do ASP.NET Core |

## Autenticação (`/auth`)

| Método | Rota | Acesso | Descrição |
|---|---|---|---|
| POST | `/auth/register-organization` | anônimo, limite próprio (5/10 min por IP) | Cria usuário, organização (Individual/Clinic) e sessão |
| POST | `/auth/login` | anônimo, rate limit | Inicia sessão. Qualquer falha: 401 com a mesma mensagem (5 falhas bloqueiam a origem e-mail + IP; 20 somadas, a conta) |
| POST | `/auth/refresh` | anônimo (cookie), rate limit | Renova o access token com rotação atômica. **409** `auth.refresh-in-progress` se outra requisição acabou de renovar (repita) |
| POST | `/auth/logout` | anônimo (cookie) | Revoga a família do refresh token e apaga o cookie |
| GET | `/auth/me` | autenticado | Sessão atual (usuário, organização ativa, papéis) |
| POST | `/auth/forgot-password` | anônimo, rate limit | Sempre **202**; gera link de redefinição (ver abaixo) |
| POST | `/auth/reset-password` | anônimo, rate limit | `{ userId, token, newPassword }` → **204**; encerra todas as sessões |

Redefinição de senha: não há provedor de e-mail no MVP. Em Development o link é gravado como arquivo
em `%LOCALAPPDATA%\PsicoSaaS\DevOutbox\` (fora do repositório); nos demais ambientes nada é entregue. O token
nunca aparece em respostas HTTP nem em logs, vale 60 minutos e é de uso único (o security stamp muda).

## Sessões e senha (`/auth`, autenticado)

| Método | Rota | Descrição |
|---|---|---|
| GET | `/auth/sessions` | Sessões ativas do usuário (navegador, IP mascarado, organização, início, último uso, expirações, `isCurrent`) |
| DELETE | `/auth/sessions/{id}` | Encerra uma sessão própria (**204**; se for a atual, apaga o cookie). De outro usuário: 404 |
| POST | `/auth/sessions/revoke-others` | Encerra todas as outras → `{ revoked }` |
| POST | `/auth/change-password` | `{ currentPassword, newPassword }` → **200** com sessão nova (cookie). Erros: `auth.current-password-invalid`, `auth.password-attempts-blocked`, `auth.password-unchanged`, `auth.password-invalid` |

## Auditoria (`/audit`, Owner/ClinicAdmin)

| Método | Rota | Descrição |
|---|---|---|
| GET | `/audit/events?from=&to=&organizationId=&userId=&category=&eventType=&page=&pageSize=` | Eventos de segurança e operações (padrão: 30 dias; máx. 1 ano). Organização não administrada: 403 |
| GET | `/audit/filters` | Organizações administradas, usuários e tipos de evento |

## Organizações (`/organizations`) e unidades (`/units`)

| Método | Rota | Acesso | Descrição |
|---|---|---|---|
| GET | `/organizations` | autenticado | Organizações em que o usuário é membro ativo |
| GET | `/organizations/current` | autenticado | Organização ativa |
| POST | `/organizations/switch` | autenticado | Troca a organização ativa (nova sessão) |
| GET | `/organizations/current/settings` | autenticado | Nome, instruções de pagamento, modo do WhatsApp e `allowsOverlappingAppointments` (política do servidor, somente leitura) |
| PUT | `/organizations/current/settings` | `OrganizationSettings` | Atualiza nome e instruções de pagamento |
| GET | `/units?includeInactive=false` | autenticado | Unidades de atendimento |
| POST | `/units` | `OrganizationSettings` | Cria unidade (nome único na organização) |
| PUT | `/units/{id}` | `OrganizationSettings` | Edita ou desativa (unidades não são excluídas) |

## Painel (`/dashboard`)

| Método | Rota | Acesso | Descrição |
|---|---|---|---|
| GET | `/dashboard/summary` | autenticado | Resumo recortado pelo papel |
| GET | `/dashboard/day?date=&weekStart=` | autenticado | Dia escolhido na página inicial (padrão: hoje), faixa de 7 dias e próximo atendimento |

Resposta: `today`, `todayAppointments` (mesma visibilidade da agenda), `upcomingAppointments` (próximos
7 dias, agendadas/confirmadas), `activePatients` (`null` para quem não vê pacientes),
`pendingClinicalDrafts` (só psicólogo; apenas contagem, sem conteúdo), `finance` (resumo do mês; `null`
sem papel financeiro), `patientsWithoutReturn` (pacientes ativos visíveis sem consulta agendada/confirmada no
futuro; `null` para quem não vê pacientes) e `attention` (até 6 pacientes; `reason`: `draft`, só para o
psicólogo; `no-show`, falta nos últimos 30 dias sem nova consulta; `inactive`, 30 dias sem consulta).

`/dashboard/day` (datas `yyyy-MM-dd` em America/Sao_Paulo, até 366 dias de hoje, senão **422**
`dashboard.date-range`): `date`, `weekStart`, `week` (7 dias com `activeAppointments`, sem canceladas),
`appointments` (consultas do dia com a visibilidade da agenda, mais `recordStatus` — só nas consultas do próprio
psicólogo —, `isFirstSession` e `patientHasUpcoming`) e `next` (primeira consulta agendada/confirmada do dia que
ainda não terminou: nascimento, telefone, paciente desde, número da sessão e `clinical` com data e situação do último
registro e contagens de registros e áudios, apenas para o próprio psicólogo; nunca conteúdo clínico).

## Equipe (`/team`)

| Método | Rota | Acesso | Descrição |
|---|---|---|---|
| GET | `/team/members` | `TeamManage` | Membros e papéis |
| POST | `/team/invitations` | `TeamManage` | Convida `{ fullName, email, roles }` → **201** (mesma resposta exista ou não conta com o e-mail) |
| GET | `/team/invitations` | `TeamManage` | Convites pendentes e expirados |
| POST | `/team/invitations/{id}/revoke` | `TeamManage` | Cancela o convite (o link deixa de valer) |
| PUT | `/team/members/{membershipId}/roles` | `TeamManage` | Altera papéis (Owner só por Owner) |
| POST | `/team/members/{membershipId}/deactivate` | `TeamManage` | Desativa (sessões deixam de valer) |
| POST | `/team/members/{membershipId}/activate` | `TeamManage` | Reativa |
| GET | `/team/professionals` | autenticado | Psicólogos ativos (para vínculos e agenda) |

## Convites (`/invitations`, anônimo, rate limit)

| Método | Rota | Descrição |
|---|---|---|
| POST | `/invitations/preview` | `{ token }` → organização, papéis, e-mail e `accountExists` (só para quem tem o link) |
| POST | `/invitations/accept` | `{ token, password, fullName? }` → **200** com sessão (cookie de refresh). Conta existente: senha atual (falhas contam para o bloqueio); conta nova: cria a conta |

O token vai sempre no corpo, nunca na URL da API. Erros: `invitation.invalid` (inexistente, expirado, cancelado
ou já usado), `invitation.password`, `invitation.locked`, `invitation.user-invalid`, `invitation.already-member`.

## Pacientes (`/patients`)

| Método | Rota | Acesso | Descrição |
|---|---|---|---|
| GET | `/patients?search=&status=&professionalUserId=&unassigned=&filter=&sort=&page=&pageSize=` | autenticado | Lista (psicólogo vê só os vinculados). `filter`: `Today`, `Next7Days`, `NoReturn`, `Overdue` (só papéis financeiros; outros recebem 403) ou `New`; `sort`: `Name` (padrão), `NextAppointment` ou `LastAppointment`; `unassigned=true` lista quem não tem psicólogo |
| GET | `/patients/summary?professionalUserId=` | autenticado | Contagens do topo da lista: `total`, `active`, `inactive`, `today`, `next7Days`, `noReturn`, `noReturnOver30Days`, `new`, `noProfessional` e, só para papéis financeiros, `overdue` e `overdueAmount` (null para os demais) |
| GET | `/patients/{id}` | autenticado | Detalhe com vínculos e permissões |
| POST | `/patients` | `PatientsWrite` | Cadastra (psicólogo fica vinculado automaticamente) |
| PUT | `/patients/{id}` | `PatientsWrite` | Edita dados e situação |
| POST | `/patients/{id}/assignments` | `PatientAssignmentsManage` | Vincula psicólogo |
| DELETE | `/patients/{id}/assignments/{professionalUserId}` | `PatientAssignmentsManage` | Encerra vínculo |

Cada item da lista traz, além de nome, contato, situação e psicólogos (ADR-034):

- `isNew`: cadastrado nos últimos 30 dias.
- `followUp`: `Scheduled`, `NoReturn`, `NoProfessional` ou `Inactive`.
- `nextAppointment`: `{ appointmentId, startsAtUtc, professionalUserId, sessionNumber }` ou null.
- `lastCompletedAtUtc`: última consulta realizada.
- `missedSinceLast`: falta ou cancelamento depois dela, nos últimos 60 dias (`{ startsAtUtc, status }`).
- `rhythm`: `Weekly`, `Biweekly` ou `Monthly`, estimado pelas últimas sessões realizadas.
- `balance`: `{ overdue, upcoming }`, só para papéis financeiros; null para os demais.

Os campos de consulta seguem a visibilidade da agenda: o psicólogo só vê as próprias consultas. Nenhum dado clínico
entra na lista.

## Agenda (`/appointments`)

| Método | Rota | Acesso | Descrição |
|---|---|---|---|
| GET | `/appointments?from=&to=&professionalUserId=&patientId=` | autenticado | Período de até 62 dias |
| GET | `/patients/{patientId}/appointments` | autenticado | Histórico paginado do paciente |
| GET | `/appointments/{id}` | autenticado | Detalhe com permissões |
| POST | `/appointments` | `AppointmentsWrite` | Agenda (bloqueia sobreposição, salvo `Scheduling:AllowOverlappingAppointments`; `unitId` opcional, unidade ativa) |
| PUT | `/appointments/{id}` | `AppointmentsWrite` | Remarca/edita; cobrança sem pagamento acompanha data/preço padrão. Troca de preço com pagamento: 422 `appointment.price-locked` |
| POST | `/appointments/{id}/confirm` | `AppointmentsWrite` | Confirma |
| POST | `/appointments/{id}/cancel` | `AppointmentsWrite` | Cancela com motivo; cancela junto a cobrança pendente sem pagamento. Com pagamento: 422 `appointment.charge-paid` |
| POST | `/appointments/{id}/complete` | `AppointmentsWrite` | Conclui (após o início) |
| POST | `/appointments/{id}/no-show` | `AppointmentsWrite` | Registra falta (após o início) |

## Prontuário e áudio (`ClinicalAccess`)

| Método | Rota | Descrição |
|---|---|---|
| GET | `/patients/{patientId}/clinical-records` | Registros (resumo, sem conteúdo) |
| POST | `/patients/{patientId}/clinical-records` | Cria rascunho `{ appointmentId?, content, nextSessionNotes? }` (`nextSessionNotes` até 2.000 caracteres) |
| GET | `/clinical-records/{id}` | Conteúdo descriptografado (leitura auditada) |
| GET | `/appointments/{appointmentId}/clinical-record` | Registro da consulta (204 se não houver) |
| GET | `/appointments/{appointmentId}/clinical-context` | Contexto da sessão `{ sessionNumber, previous, nextAppointmentAtUtc }`; `previous` é o último registro **finalizado** do paciente antes desta consulta, com o "Para a próxima sessão" (leitura auditada) |
| PUT | `/clinical-records/{id}` | Atualiza rascunho `{ content, nextSessionNotes? }` (só o autor) |
| POST | `/clinical-records/{id}/finalize` | Finaliza (texto e "Para a próxima sessão" ficam imutáveis) |
| POST | `/clinical-records/{id}/addenda` | Adendo com justificativa |
| GET | `/appointments/{appointmentId}/audio` | Áudios da consulta |
| POST | `/appointments/{appointmentId}/audio` | `multipart/form-data`: `file`, `consentConfirmed=true`, `durationSeconds` (até 25 MB) |
| GET | `/audio/{id}` | Reprodução (bytes descriptografados, `no-store`) |
| DELETE | `/audio/{id}` | Exclusão pelo autor (apaga o arquivo; metadados marcados como excluídos) |

### Mapa mental (`ClinicalAccess`, ADR-029)

| Método | Rota | Descrição |
|---|---|---|
| GET | `/patients/{patientId}/mind-map` | Mapa do paciente `{ version, nodes, edges, updatedAtUtc, updatedByName }` (versão 0 se ainda não existir) |
| PUT | `/patients/{patientId}/mind-map` | Salva o mapa inteiro `{ version, nodes, edges }` (até 2 MB); 409 se a versão mudou, 422 com `mindmap.*` se inválido |
| GET | `/patients/{patientId}/mind-map/material` | Registros finalizados, áudios e imagens do paciente que podem entrar no mapa |
| POST | `/patients/{patientId}/mind-map/images` | `multipart/form-data`: `file` (PNG, JPEG ou WebP, até 5 MB; outro formato → 422 `mindmap.image-format`) |
| GET | `/mind-map-images/{id}` | Imagem descriptografada (`no-store`, leitura auditada) |

Tipos de bloco (`kind`): `focus`, `note`, `audio` (`audioId`), `image` (`imageId`), `excerpt` (`recordId` + `text`).
Cores: `yellow`, `blue`, `green`, `pink`, `gray`.

## Financeiro (`FinanceAccess`)

| Método | Rota | Descrição |
|---|---|---|
| GET | `/charges?status=&open=&patientId=&appointmentId=&professionalUserId=&search=&dueFrom=&dueTo=&sort=&page=&pageSize=` | Cobranças. `open=true`: só com saldo (pendentes, parciais e vencidas); `search`: parte do nome do paciente (até 100 caracteres); `sort`: `DueDateDesc` (padrão) ou `DueDateAsc` |
| GET | `/charges/{id}` | Detalhe com pagamentos |
| POST | `/charges` | Gera a partir de consulta `{ appointmentId, amount?, dueDate?, description? }` |
| POST | `/charges/{id}/payments` | Pagamento manual `{ amount, method, paidOn? }` (não excede o saldo) |
| POST | `/charges/{id}/cancel` | Cancela (sem pagamentos) |
| POST | `/charges/{id}/refund` | Estorno simulado (com pagamentos) |
| GET | `/finance/summary?from=&to=` | Recebido (por forma), faturado, em aberto e vencido; `openPatients` e `aging` (saldo em aberto a vencer, 1–7, 8–30 e mais de 30 dias de atraso) |
| GET | `/finance/monthly?until=&months=6` | Recebido (data do pagamento) e faturado (vencimento) por mês, terminando no mês de `until` (padrão: hoje); 1–12 meses (`finance.history-range`); sem estornadas no recebido e sem canceladas no faturado |
| GET | `/finance/payments?from=&to=&professionalUserId=&search=&page=&pageSize=` | Pagamentos do período (padrão: mês atual, até 366 dias), mais recentes primeiro, sem cobranças estornadas |
| GET | `/finance/billable-appointments?from=&to=` | Consultas sem cobrança ativa |
| POST | `/charges/{id}/send-whatsapp` | Lembrete (Demo: `Simulated` + link `wa.me`); recusado para consulta cancelada (`whatsapp.appointment-cancelled`) e quando já existe lembrete com o mesmo texto nas últimas 24 h, simulado ou enviado (`whatsapp.reminder-duplicated`) |
| POST | `/whatsapp/messages/{id}/discard` | Descarta lembrete não enviado pelo sistema (`Simulated` ou `Failed`) → `Discarded`; enviado ao provedor é recusado (`whatsapp.discard-submitted`) |
| GET | `/whatsapp/messages?chargeId=&patientId=&includeDiscarded=false` | Histórico de mensagens (paginado); descartadas só com `includeDiscarded=true` |
