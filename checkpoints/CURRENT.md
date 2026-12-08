# Checkpoint — PsicoSaaS

**Data:** 07/12/2026 · **Branch:** `main` · **Último commit:** `6bfa8e9` (enviado para `origin/main`)

Primeiro checkpoint do projeto (não havia checkpoints anteriores). O histórico detalhado de fases continua em
`docs/IMPLEMENTATION_PLAN.md`, e as decisões, em `docs/architecture-decisions.md`.

## 1. Estado atual

MVP concluído (fases 1–7), com três rodadas de correções da auditoria técnica. O trabalho atual é a **reformulação
visual das páginas principais**, uma de cada vez: para cada página, mock-ups no canvas, escolha do usuário e
implementação. Já foram refeitas: Paciente, Início, Atendimento, Cobrança e, agora, **Financeiro**.

Stack: .NET 10 + EF Core 10 + MySQL 8.4 (API em camadas, com Application/ports) e Angular 22 + Material 3 (signals,
OnPush). Testes: xUnit v3 (unitários e integração com MySQL) e Vitest.

Verificado ao fechar esta etapa: `dotnet build PsicoSaaS.sln -c Release` sem avisos, `dotnet test` **311/311**,
`ng test` **201/201** e `ng build` sem avisos de orçamento.

## 2. Última implementação — página do Financeiro (proposta 1b, ADR-033)

- **"A receber":** saldo em aberto, "N cobranças de M pacientes" e barra em 4 faixas (a vencer, 1–7, 8–30 e mais de
  30 dias de atraso). Clicar numa faixa filtra a lista (chip "Faixa: …"); um segundo clique remove o filtro.
- **Ao lado:** "Recebido no mês", com barra por forma de pagamento, e "Faturado no mês".
- **Gráfico "Recebido e faturado · 6 meses"** (SVG próprio): o mês corrente aparece marcado como parcial, e a nota
  mostra a média dos meses fechados.
- **"Para cobrar hoje":** vencidas da mais antiga para a mais recente, com rolagem a partir de cerca de 5 itens,
  botões "Abrir" e "Lembrete" e o link "Ver todas as vencidas".
- **Cobranças em Lista ou Quadro** (a preferência fica no `localStorage`).
  - Filtros por situação, profissional e busca por paciente.
  - Botão "Abrir" em cada linha e cartão; o nome do paciente deixou de ser link.
- **Lembrete pela lista:**
  - No modo Demo, o aviso oferece "Abrir no WhatsApp" (`wa.me`).
  - Se já existe um lembrete igual (`whatsapp.reminder-duplicated`), oferece "Ver cobrança".
- **API:**
  - Filtros `open`, `professionalUserId`, `search` e `sort` em `/api/charges`.
  - Campos `openPatients` e `aging` no resumo.
  - Endpoints novos: `GET /api/finance/monthly` e `GET /api/finance/payments`.
  - Sem migration.
- **Verificação manual:** em instâncias próprias (API na porta 7120, web na 4210, banco de teste), com capturas em
  desktop e celular. Funcionaram:
  - o filtro por faixa e o Quadro;
  - o lembrete em modo Demo e o aviso de lembrete repetido.

  Durante a conferência foram corrigidos a cor da legenda "Faturado", o estouro da grade no celular e a data da
  sessão no quadro, que usava UTC.

## 3. Arquivos modificados (commit `6bfa8e9`)

**Criados**
- `frontend/.../features/finance/charge-board.component.{ts,html,scss,spec.ts}`: visualização em quadro.
- `frontend/.../features/finance/monthly-totals-chart.component.{ts,spec.ts}`: gráfico de 6 meses.
- `frontend/.../features/finance/finance-format.ts`: formatação de moeda, datas curtas, dias e plural.
- `frontend/.../features/finance/finance.page.spec.ts`

**Alterados**
- Backend:
  - `src/PsicoSaaS.Application/Finance/FinanceContracts.cs`, `FinancePorts.cs` e `FinanceUseCases.cs`
  - `src/PsicoSaaS.Infrastructure/Finance/EfFinanceStore.cs`
  - `src/PsicoSaaS.Api/Controllers/FinanceController.cs`
- Testes de backend:
  - `tests/PsicoSaaS.Tests/Integration/FinanceTests.cs`
  - `tests/PsicoSaaS.Tests/Unit/UseCases/FinanceUseCasesTests.cs`
- Frontend:
  - `finance.page.{ts,html,scss}`, `finance.models.ts`, `finance.service.ts` (e a spec), `finance-test-data.ts`
  - `whatsapp.models.ts`: recebeu `isDuplicateReminder`, que estava em `whatsapp-reminder.component.ts`
  - `dashboard.page.spec.ts`: campos novos do resumo
- Documentação:
  - `README.md`, `docs/api.md`, `docs/architecture-decisions.md` (ADR-033), `docs/IMPLEMENTATION_PLAN.md`

**Removidos:** nenhum.

**Neste checkpoint:** criado `checkpoints/CURRENT.md` (apenas documentação).

## 4. Funcionalidades concluídas

- **Multi-organização:**
  - Isolamento por tenant (filtro global), papéis (Owner, ClinicAdmin, Psychologist, Receptionist, Financial),
    unidades e troca de organização.
  - Acesso clínico só aos pacientes vinculados.
- **Autenticação:** sessões com limite absoluto e por inatividade, "Minha conta", troca de senha, recuperação de
  senha e convites simulados em Development.
- **Pacientes:** lista e cards; página do paciente com prontuário em destaque e mapa mental criptografado.
- **Agenda:** sobreposição de consultas configurável; consistência com as cobranças.
- **Prontuário e áudio:**
  - Prontuário criptografado no backend, com atendimento em etapas e o campo "Para a próxima sessão".
  - Áudio protegido.
- **Página inicial:** atendimentos do dia e pacientes em destaque.
- **Financeiro:**
  - Cobranças, pagamentos parciais e integrais manuais, cancelamento e estorno.
  - Página da cobrança com linha do tempo.
  - Novo painel financeiro.
- **WhatsApp:** lembrete em modo Demo ou Cloud API; bloqueio de repetidos por 24 h; descarte de lembretes não
  enviados.
- **Segurança e operação:**
  - Auditoria de segurança (`SecurityEvents`) e cabeçalhos HTTP de segurança.
  - Rate limiting na autenticação.
  - `IPaymentGateway` como ponto de extensão, sem implementação.
- **Portfólio:** capturas de tela em `docs/screenshots` e seed de demonstração com dados fictícios.

## 5. Problemas conhecidos e limitações

- **Financeiro (novo):**
  - Cada coluna do Quadro carrega até 30 cartões, e o total no topo soma só os cartões carregados (a coluna avisa
    "Mostrando X de N").
  - "Para cobrar hoje" carrega até 50 vencidas.
  - O histórico mensal é agregado em memória no servidor, o que serve para o volume de um consultório ou clínica
    pequena.
  - As faixas do "A receber" consideram todas as cobranças em aberto, não só as do mês selecionado.
- **Cobrança (ADR-032):**
  - A data do estorno ou cancelamento não aparece na linha do tempo.
  - Pagamentos guardam só a data.
- **Pendentes da auditoria:** M7, M9 (inclui um modo de produção servindo o build com os cabeçalhos de segurança),
  achados de criticidade baixa (como B1, fontes do Google externas) e as fases 3–7 do M6, que dependem de nova
  aprovação.
- **Fora do MVP:** e-mail real, MFA, retenção formal de prontuários, backup automatizado, equalização de tempo em
  `forgot-password`, auditoria formal de acessibilidade (WCAG) e transcrição de áudio.
- **Ambiente:**
  - O painel do navegador embutido estava pequeno demais para conferir a página; a verificação visual foi feita com
    o Edge headless (script em scratchpad, não versionado).
  - O banco de teste tem poucos dados financeiros, então gráfico e quadro foram vistos quase vazios.

## 6. Decisões técnicas a preservar

- **Camadas:** os casos de uso ficam em Application, com portas, e as implementações EF ficam na Infrastructure.
  - Regras de negócio lançam `BusinessRuleException` com `code`, que vira 422 Problem Details.
  - O frontend lê esse código em `ApiError.code`.
- **Datas de negócio:** sempre no fuso de São Paulo (`BusinessCalendar` no backend, `sao-paulo-time.ts` no
  frontend). A situação "Vencida" é derivada (`EffectiveStatus`), não fica gravada.
- **Pagamentos:** sempre lançamentos manuais, sem confirmação bancária simulada; um teste de arquitetura garante
  isso.
- **WhatsApp:**
  - Fica no modo Demo por padrão.
  - O conteúdo é só administrativo; nunca leva dado clínico.
- **Confirmações na própria tela:** sem `confirm()` nativo, que é bloqueado em navegadores embutidos.
- **Abrir cobrança:** por botão "Abrir" explícito, não pelo nome do paciente.
- **Preferências de visualização** (lista, cards ou quadro) ficam no `localStorage` de cada navegador, não na API.
- **Analisadores:** o CA1716 proíbe parâmetros `from`/`to` em membros de interface (a porta usa
  `periodStart`/`periodEnd`).
- **Ambiente local:**
  - Segredos ficam em User Secrets ou `.local`, nunca no repositório.
  - Dados sempre fictícios.
  - Migrations no banco de desenvolvimento só com o OK do usuário.

## 7. Próximas tarefas

- Escolher a próxima página para a reformulação visual. Ainda não refeitas: Agenda, lista de Pacientes,
  Equipe, Configurações, Auditoria, Mensagens de WhatsApp e Login (o Login ganhou ilustrações, mas não passou
  pelo fluxo de mock-ups).
- Considerar dados de demonstração financeiros mais ricos no seed, para as capturas do novo painel.
- Atualizar as capturas de tela do portfólio com o novo Financeiro (a `09-cobranca-…` mostra a cobrança, não o
  painel).
- Pendências da auditoria (M7, M9, achados baixos) e a fase 3 do M6 (Agenda), quando aprovadas.

## 8. Ponto de continuidade

O repositório está limpo, e `main` está sincronizada com `origin/main` em `6bfa8e9`. Na próxima sessão:

1. Confirmar com o usuário qual página reformular a seguir (ou se prefere atualizar seed e capturas do Financeiro).
2. Seguir o mesmo fluxo das páginas anteriores:
   1. Mock-ups no canvas de design.
   2. Escolha ou ajustes do usuário.
   3. Implementação com testes (backend com `-c Release`, frontend com `ng test` e `ng build`).
   4. Conferência em instâncias próprias nas portas 7120/4210, apontadas para o banco de teste.
   5. Documentação: uma ADR nova (a próxima é a ADR-034), além de `IMPLEMENTATION_PLAN` e README.
   6. Commit e push só quando o usuário pedir.
