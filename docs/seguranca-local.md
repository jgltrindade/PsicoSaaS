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
`appsettings*.json` não contém segredos.

## 2. Autenticação e sessão

- Senhas: ASP.NET Core Identity (hash PBKDF2 do framework); política de 10+ caracteres com maiúscula,
  minúscula e número; bloqueio de 10 minutos após 5 falhas.
- Access token JWT HS256 de **15 minutos**, mantido **somente em memória** no Angular (nada em
  `localStorage`/`sessionStorage`).
- Refresh token de 512 bits em cookie `psicosaas_rt` com `HttpOnly`, `Secure`, `SameSite=Strict` e `Path=/api`.
  No banco fica só o hash SHA-256. Rotação a cada uso; reuso de um token já trocado revoga toda a cadeia.
- Papéis não vão no token: são lidos do banco a cada requisição (mudanças e desativações valem na hora).
- Rate limiting por IP em cadastro, login, refresh, `forgot-password` e `reset-password`.

### Recuperação de senha (simulada)

- Não há envio de e-mail. Em **Development**, o link é gravado em
  `src/PsicoSaaS.Api/App_Data/DevOutbox/*.txt` (ignorado pelo Git). Em qualquer outro ambiente, nada é
  entregue, mesmo que `PasswordReset:Delivery` esteja configurado.
- `POST /api/auth/forgot-password` responde **202** para qualquer e-mail (não revela contas cadastradas).
- O token não aparece em respostas nem em logs; vale 60 minutos e é de uso único.
- Ao redefinir, **todas as sessões** do usuário são encerradas (refresh tokens revogados).
- Os arquivos da caixa de saída contêm links válidos até expirarem: apague a pasta quando quiser.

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

## 5. Criptografia de dados clínicos

- Texto do prontuário, adendos e suas justificativas, e bytes de áudio são criptografados com
  **ASP.NET Core Data Protection** antes de chegar ao MySQL ou ao disco (purposes
  `PsicoSaaS.ClinicalText.v1` e `PsicoSaaS.AudioFile.v1`).
- O key ring fica em `%LOCALAPPDATA%\ASP.NET\DataProtection-Keys`, com as chaves cifradas por **Windows
  DPAPI** e vinculadas ao usuário Windows que executa a API (`SetApplicationName("PsicoSaaS")`).
- Áudios em `src/PsicoSaaS.Api/App_Data/EncryptedAudio/{GUID}.bin`; reprodução sempre pela API autenticada,
  com `Cache-Control: no-store`.
- Leituras e alterações clínicas são auditadas **sem** conteúdo.

### Consequências importantes

- Trocar de usuário Windows, de computador, ou apagar a pasta de chaves torna os dados clínicos
  **ilegíveis** (a API responde com erro genérico, sem conteúdo parcial). Faça backup do key ring junto com o
  banco e a pasta de áudio se quiser preservar os dados.
- Data Protection protege dados em repouso; não protege contra quem controla o computador, o usuário
  Windows ou o processo da API em execução.
- Nome, telefone e e-mail de pacientes ficam em texto simples (necessários para busca e WhatsApp); são
  protegidos por autorização, não por criptografia.

## 6. Como verificar

| Controle | Verificação |
|---|---|
| Texto clínico cifrado no banco | `SELECT LEFT(ContentProtected, 40) FROM psicosaas.ClinicalRecords;` → começa com `CfDJ8…` |
| Áudio cifrado em disco | abrir um `.bin` em `App_Data/EncryptedAudio`: não há cabeçalho WebM/OGG legível |
| Isolamento e RBAC | `dotnet test` (classes `TenantIsolationTests`, `ClinicalTests`, `AcceptanceFlowTests`) |
| Reinício com o mesmo key ring | reinicie a API e reabra um registro finalizado; o teste unitário de DPAPI confirma que as chaves estão cifradas no XML |
| Token de redefinição fora dos logs | `PasswordResetTests` + inspeção do log da API (só nome do arquivo e id do usuário) |

## 7. Fora do escopo do protótipo

- Provedor de e-mail real, MFA, política formal de retenção (prazos do CFP), backup automatizado,
  HSM/KMS, auditoria imutável externa, hardening de servidor e implantação em nuvem.
- Equalização de tempo de resposta em `forgot-password` (ver ADR-017).
- Transcrição automática de áudio (somente ponto de extensão desativado).
