# Segurança local do PsicoSaaS

Como o protótipo protege dados quando executado **localmente no Windows**, o que fica fora do escopo e
como verificar cada controle. Decisões detalhadas estão em
[architecture-decisions.md](architecture-decisions.md).

> ⚠️ Projeto de portfólio. Não é uma solução certificada em LGPD/CFP nem está pronto para produção.
> Use apenas dados fictícios.

## 1. Segredos e configuração

| Item | Onde fica | Observação |
|---|---|---|
| Connection strings (`DefaultConnection`, `TestConnection`) | .NET User Secrets do projeto `PsicoSaaS.Api` | Gerados por `scripts/setup-local-secrets.ps1` |
| Chave de assinatura JWT (`Jwt:SigningKey`) | User Secrets | ≥ 256 bits; a API não inicia sem ela |
| Credenciais da Meta (opcional) | User Secrets ou variáveis de ambiente | Sem todas elas, o WhatsApp permanece em Demo |
| Senha do usuário `root` do MySQL | digitada só por você | nunca gravada pelo projeto |
| Script SQL com a senha do usuário da aplicação | `.local/` | ignorado pelo Git |

O `.gitignore` exclui `bin/`, `obj/`, `node_modules/`, `App_Data/`, `.local/`, `.env` e similares.
`appsettings*.json` não contém segredos. Dados da aplicação (chaves, áudios, caixa de saída) **não ficam no
repositório**: ficam em `%LOCALAPPDATA%\PsicoSaaS\` (ver seção 6).

## 2. Autenticação e sessão

- Senhas: ASP.NET Core Identity (hash PBKDF2 do framework); política de 10+ caracteres com maiúscula,
  minúscula e número.
- **Login sem enumeração:** e-mail inexistente, senha errada e origem/conta bloqueada recebem a mesma resposta
  (401 e mesma mensagem) e o mesmo custo — sem conta, a senha é verificada contra um hash fictício (medido:
  ~55–75 ms nos dois casos). Cadastro com e-mail já usado recebe mensagem genérica e tem limite próprio (5 por
  10 min por IP); sem verificação de e-mail, esse caminho ainda permite inferir contas (risco residual).
- **Bloqueio que terceiros não conseguem provocar:** 5 falhas em 15 min bloqueiam só a origem (e-mail + IP)
  que errou; 20 falhas somadas de várias origens bloqueiam a conta por 15 min (ataque distribuído). A
  redefinição de senha libera a conta. Contadores em memória (`LoginProtection:*`), zerados ao reiniciar a API.
- Access token JWT HS256 de **15 minutos**, mantido **somente em memória** no Angular (nada em
  `localStorage`/`sessionStorage`).
- Refresh token de 512 bits em cookie `psicosaas_rt` com `HttpOnly`, `Secure`, `SameSite=Strict` e `Path=/api`.
  No banco fica só o hash SHA-256. Rotação **atômica** a cada uso (`UPDATE … WHERE RevokedAtUtc IS NULL` em
  transação: só uma renovação simultânea vence; as demais recebem 409 e o Angular repete uma vez). Reuso de um
  token já trocado revoga toda a cadeia (fora da janela de 30 s, tratada como corrida entre abas).
- **Revogação imediata:** o access token leva a sessão (`sid` = família do refresh token), conferida no banco a
  cada requisição. Logout, redefinição de senha (todas as sessões), reuso detectado e troca de organização
  invalidam o access token na hora, sem esperar os 15 minutos.
- Papéis não vão no token: são lidos do banco a cada requisição (mudanças e desativações valem na hora).
- Rate limiting por IP em login, refresh, `forgot-password`, `reset-password` e convites; cadastro com limite próprio.

### Sessões e troca de senha

- Cada sessão (navegador) expira após **7 dias sem uso** ou **30 dias após o login**, o que vier primeiro; renovar
  nunca ultrapassa o limite absoluto.
- Em **Minha conta**, a pessoa vê as sessões ativas (navegador, IP mascarado, organização, início, último uso) e pode
  encerrar uma ou todas as outras; o access token da sessão encerrada para de valer na hora.
- Trocar a senha exige a atual (com limite de tentativas), encerra todas as sessões e mantém conectado só o navegador
  que trocou (com uma sessão nova).

### Recuperação de senha (simulada)

- Não há envio de e-mail. Em **Development**, o link é gravado em
  `%LOCALAPPDATA%\PsicoSaaS\DevOutbox\*.txt`. Em qualquer outro ambiente, nada é entregue, mesmo que
  `Email:Delivery` esteja configurado.
- `POST /api/auth/forgot-password` responde **202** para qualquer e-mail (não revela contas cadastradas).
- O token não aparece em respostas nem em logs; vale 60 minutos e é de uso único.
- Ao redefinir, **todas as sessões** do usuário são encerradas (refresh tokens revogados).
- Os arquivos da caixa de saída contêm links válidos até expirarem: apague a pasta quando quiser.

### Convites de membros

- Ninguém é adicionado a uma organização sem aceitar: o gestor envia um convite (token de 256 bits, guardado
  só como hash SHA-256, válido por 7 dias e de uso único) e a pessoa aceita pelo link.
- A resposta ao gestor é idêntica exista ou não uma conta com o e-mail; o nome mostrado é o digitado por ele.
- Conta existente só aceita com a **própria senha** (tentativas erradas contam para o bloqueio); a senha nunca
  é alterada pelo convite. Conta nova é criada pela própria pessoa.
- Limitação local: com a caixa de saída simulada, quem tem acesso ao computador pode ler os links. Isso só
  permite criar contas novas (a pessoa ainda não existe); contas existentes continuam exigindo a senha.

### Cabeçalhos HTTP

| Cabeçalho | API | Frontend (`ng serve`) |
|---|---|---|
| Content-Security-Policy | `default-src 'none'; frame-ancestors 'none'; …` | `script-src 'self'`; estilos `'self' 'unsafe-inline'` + Google Fonts; `blob:` para áudio; `frame-ancestors 'none'` |
| X-Frame-Options | `DENY` | `DENY` |
| X-Content-Type-Options | `nosniff` | `nosniff` |
| Referrer-Policy | `no-referrer` | `no-referrer` (links de convite/redefinição levam token na URL) |
| Permissions-Policy | câmera, microfone, localização desligados | microfone só para o próprio site (gravação) |
| Cache-Control | `no-store` em `/api` | — |
| Server / X-Powered-By | removidos | ausentes |

Conferência: `powershell -ExecutionPolicy Bypass -File scripts/check-security-headers.ps1` (API e frontend rodando).

## 3. Isolamento entre organizações (multi-tenancy)

- A organização ativa vem do token e é revalidada no banco (associação ativa) a cada requisição.
- Filtro global do EF Core em toda entidade da organização; sem organização resolvida, nada é retornado.
- `SaveChanges` recusa inclusão/alteração/exclusão fora da organização ativa.
- FKs compostas `(OrganizationId, Id)` impedem, no próprio banco, que uma consulta aponte para paciente,
  profissional, unidade ou cobrança de outra organização.
- Acesso a recurso de outra organização responde **404**, sem confirmar que ele existe.

## 4. Autorização por papel

- Políticas na API (`PatientsWrite`, `AppointmentsWrite`, `FinanceAccess`, `ClinicalAccess`, ...) e
  verificação adicional nos serviços (ex.: psicólogo só nos próprios pacientes e consultas).
- **Acesso clínico** (prontuário e áudio) exige papel Psicólogo **e** vínculo ativo com o paciente.
  Proprietário(a), administração, recepção e financeiro recebem 403, mesmo sendo administradores.
- O painel inicial só mostra a contagem de rascunhos do próprio psicólogo, nunca conteúdo clínico.
- O lembrete de cobrança por WhatsApp usa apenas campos administrativos.

## 4.1 Auditoria

- **Segurança** (`SecurityEvents`): falhas e bloqueios de login, logout, reuso de token, redefinição e troca de senha,
  sessões encerradas, falha ao aceitar convite, acesso negado (403) e tentativa de gravar em outra organização.
- **Operações** (`AuditLogs`): ações administrativas e de prontuário (sem conteúdo).
- Nada de senha, token, link com token ou conteúdo clínico nos registros; IP mascarado.
- Tela **Auditoria** só para Owner/ClinicAdmin, restrita às organizações que a pessoa administra, com filtros por
  período, organização, usuário, categoria e tipo. Falhas de login com e-mail inexistente não aparecem para nenhuma
  organização (ficam só no banco).

## 5. Criptografia de dados clínicos

- Texto do prontuário, o campo "Para a próxima sessão", adendos e suas justificativas, o mapa mental do paciente (JSON inteiro), as imagens
  do mapa e os bytes de áudio são criptografados com **ASP.NET Core Data Protection** antes de chegar ao MySQL
  ou ao disco (purposes `PsicoSaaS.ClinicalText.v1`, `PsicoSaaS.ClinicalAttachment.v1` e
  `PsicoSaaS.AudioFile.v1`). As imagens do mapa ficam no banco (até 5 MB, PNG/JPEG/WebP conferidos pelos bytes)
  e entram no `database.sql` do backup.
- O key ring fica em `%LOCALAPPDATA%\PsicoSaaS\DataProtection-Keys` (pasta própria, não a pasta do ASP.NET
  compartilhada com outros apps), com as chaves cifradas por **Windows DPAPI** e vinculadas ao usuário Windows
  que executa a API (`SetApplicationName("PsicoSaaS")`).
- Áudios em `%LOCALAPPDATA%\PsicoSaaS\EncryptedAudio\{GUID}.bin` (fora do repositório: um `git clean` não os
  apaga); reprodução sempre pela API autenticada,
  com `Cache-Control: no-store`.
- Leituras e alterações clínicas são auditadas **sem** conteúdo.

### Consequências importantes

- Trocar de usuário Windows, de computador, ou apagar a pasta de chaves sem backup torna os dados clínicos
  **ilegíveis** (a API responde com erro genérico, sem conteúdo parcial). Use o backup da seção 6.
- Data Protection protege dados em repouso; não protege contra quem controla o computador, o usuário
  Windows ou o processo da API em execução.
- Nome, telefone e e-mail de pacientes ficam em texto simples (necessários para busca e WhatsApp); são
  protegidos por autorização, não por criptografia.

## 6. Dados locais, backup e restauração

| Item | Local padrão | No backup |
|---|---|---|
| Banco | MySQL `psicosaas` | `database.sql` (mysqldump, transação única) |
| Key ring | `%LOCALAPPDATA%\PsicoSaaS\DataProtection-Keys` | `DataProtection-Keys\` |
| Áudios | `%LOCALAPPDATA%\PsicoSaaS\EncryptedAudio` | `EncryptedAudio\` |
| E-mails simulados | `%LOCALAPPDATA%\PsicoSaaS\DevOutbox` | não (links temporários) |

- `scripts/backup-local-data.ps1`: gera `psicosaas-AAAAMMDD-HHMMSS\` com os três itens e `manifest.json`
  (SHA-256 de cada arquivo, usuário Windows de origem). A pasta recebe permissão só para o usuário atual. A senha
  do MySQL é lida dos User Secrets e passada ao `mysqldump` por arquivo de opções temporário (nunca na linha de
  comando nem no console).
- `scripts/restore-local-data.ps1`: confere os SHA-256, recusa sobrescrever dados sem `-Force` (e, com `-Force`,
  move os arquivos atuais para `_antes-da-restauracao-*`), importa o banco, copia chaves e áudios e roda
  `--verify-protected-data` contra o resultado.
- `dotnet run --project src/PsicoSaaS.Api -- --verify-protected-data`: abre todos os registros, adendos, mapas mentais, imagens do mapa e áudios
  com as chaves/pastas configuradas e informa apenas contagens (saída 0 = íntegro, 2 = falha).
- **Limite da DPAPI:** o backup só é restaurável pelo mesmo usuário Windows (as chaves estão cifradas para ele).
  Para levar os dados a outra máquina/usuário seria preciso proteger o key ring com certificado
  (`ProtectKeysWithCertificate`), fora do escopo do protótipo.
- Ensaio validado em 17/11/2026: backup do banco de desenvolvimento → restauração no banco de testes e em pasta
  temporária → verificação OK (1 registro, 1 adendo, 1 áudio). Backup adulterado foi recusado (SHA-256) e um key
  ring diferente foi detectado pela verificação (saída 2).

## 7. Como verificar

| Controle | Verificação |
|---|---|
| Texto clínico cifrado no banco | `SELECT LEFT(ContentProtected, 40) FROM psicosaas.ClinicalRecords;` → começa com `CfDJ8…` |
| Áudio cifrado em disco | abrir um `.bin` em `%LOCALAPPDATA%\PsicoSaaS\EncryptedAudio`: não há cabeçalho WebM/OGG legível |
| Backup restaurável | ensaio do README (restauração no banco de testes) termina com "Restauração concluída e verificada" |
| Convites sem vazamento | `InvitationTests` (resposta idêntica, senha própria exigida, link de uso único) |
| Login sem enumeração / bloqueio por terceiros | `AuthProtectionTests` (mesma resposta e tempo; origem bloqueada não afeta o dono) |
| Revogação imediata de sessão | `SessionRevocationTests` (logout, redefinição, troca de organização, token sem `sid`) |
| Concorrência | `ConcurrencyTests` (cobranças, pagamentos e refresh em paralelo; índice único direto no banco) |
| Cabeçalhos HTTP | `SecurityHeadersTests` + `scripts/check-security-headers.ps1` |
| Sessões | `SessionManagementTests` (lista, encerramento, limite absoluto, troca de senha) |
| Auditoria | `AuditTests` (eventos sem segredos, permissões, visibilidade por organização, filtros) |
| Isolamento e RBAC | `dotnet test` (classes `TenantIsolationTests`, `ClinicalTests`, `AcceptanceFlowTests`) |
| Reinício com o mesmo key ring | reinicie a API e reabra um registro finalizado; o teste unitário de DPAPI confirma que as chaves estão cifradas no XML |
| Token de redefinição fora dos logs | `PasswordResetTests` + inspeção do log da API (só nome do arquivo e id do usuário) |

## 8. Fora do escopo do protótipo

- Provedor de e-mail real, MFA, política formal de retenção (prazos do CFP), backup automatizado,
  HSM/KMS, auditoria imutável externa, hardening de servidor e implantação em nuvem.
- Equalização de tempo de resposta em `forgot-password` (ver ADR-017).
- Transcrição automática de áudio (somente ponto de extensão desativado).
