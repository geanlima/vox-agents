# Banco de dados

PostgreSQL 18 com pgvector. Entity Framework Core 10.0.15 com provider Npgsql 10.0.4.

---

## Instância local

| Item | Valor |
|---|---|
| Imagem | `pgvector/pgvector:pg18` |
| Container | `voxagents-db` |
| Versão verificada | PostgreSQL 18.7 (Debian 18.7-1.pgdg12+2) |
| Porta no host | **5433** (não 5432, para não colidir com instalação nativa futura) |
| Banco | `voxagents` |
| Usuário | `voxagents` |
| Volume | `voxagents-pgdata`, montado em `/var/lib/postgresql` |
| Encoding | UTF8, locale `C` |
| Extensões | `vector` 0.8.7, `pg_trgm` 1.6, `plpgsql` 1.0 |

### Convenção de volume do PostgreSQL 18

A imagem oficial do PostgreSQL 18 espera **um** mount em `/var/lib/postgresql` e grava
os dados em subdiretório por versão major (`.../18/docker`), para permitir
`pg_upgrade --link` sem atravessar fronteira de mount.

Montar em `/var/lib/postgresql/data`, convenção das versões ≤ 17, coloca o container
em laço de reinicialização com a mensagem `these Docker images are configured to store
database data in a format which is compatible with "pg_ctlcluster"`.

### Operação

```powershell
docker compose up -d
```

```powershell
docker compose ps
```

```powershell
docker compose exec db psql -U voxagents -d voxagents
```

```powershell
docker compose logs --tail=30 db
```

Derrubar **apagando os dados** (irreversível):

```powershell
docker compose down -v
```

---

## Convenções

| Convenção | Decisão |
|---|---|
| Nomenclatura | `snake_case`, via `EFCore.NamingConventions`. O banco será consultado por pessoas em `psql`, não só pelo ORM. |
| Enums | Persistidos como **texto**, não como inteiro: legíveis em consulta direta e estáveis diante de reordenação dos membros. |
| Datas | `timestamp with time zone`, sempre em UTC na escrita. |
| Chaves | `bigint` identity para tabelas de alto volume (auditoria, passos de execução); `uuid` para entidades de negócio referenciadas externamente (a partir da Fase C). |
| Índices | Nomeados explicitamente (`ix_<tabela>_<colunas>`), nunca pelo nome gerado. |
| Histórico de migrations | `__ef_migrations_history` |

---

## Migrations

Migrations **nunca** são aplicadas automaticamente pela aplicação. `EnsureCreated`
não é usado em nenhum ambiente. O Worker avisa quando há migration pendente e não a
aplica (ADR-010).

As ferramentas do EF Core leem a connection string da variável
`VOXAGENTS_DESIGN_CONNECTION` (ver `VoxAgentsDbContextFactory`). Para `migrations
add` não é preciso banco disponível: um valor sintético basta, porque gerar o arquivo
não exige conexão.

Criar uma migration:

```powershell
dotnet ef migrations add <Nome> --project src/VoxAgents.Infrastructure --startup-project src/VoxAgents.Api --output-dir Persistence/Migrations
```

Aplicar:

```powershell
$env:VOXAGENTS_DESIGN_CONNECTION = "Host=localhost;Port=5433;Database=voxagents;Username=voxagents;Password=<senha do .env>"; dotnet ef database update --project src/VoxAgents.Infrastructure --startup-project src/VoxAgents.Api
```

Gerar script SQL para revisão antes de aplicar em ambiente compartilhado:

```powershell
dotnet ef migrations script --idempotent --project src/VoxAgents.Infrastructure --startup-project src/VoxAgents.Api --output artifacts/migration.sql
```

Migrations são **código gerado**: o `.editorconfig` as marca como tal e silencia
analisadores apenas nesse escopo (ADR-016). Não edite migrations à mão.

---

## Esquema atual

### `audit_log`

Trilha de auditoria append-only (ADR-017). Nunca alterada, nunca removida.

| Coluna | Tipo | Nulo | Descrição |
|---|---|---|---|
| `id` | `bigint` identity | não | Chave primária (`pk_audit_log`) |
| `occurred_at` | `timestamptz` | não | Momento do evento, sempre UTC |
| `category` | `varchar(32)` | não | `System`, `Security`, `Agent`, `Demand`, `Tool`, `Approval`, `Cost`, `Data` |
| `action` | `varchar(120)` | não | Verbo do evento, ex. `DemandStatusChanged` |
| `actor_type` | `varchar(32)` | não | `System`, `Human`, `Agent` |
| `actor_id` | `varchar(200)` | sim | Identificador do ator |
| `subject_type` | `varchar(200)` | sim | Tipo da entidade afetada, ex. `Demand` |
| `subject_id` | `varchar(200)` | sim | Identificador da entidade afetada |
| `outcome` | `varchar(32)` | não | `Succeeded`, `Failed`, `Denied`, `Pending` |
| `detail` | `varchar(4000)` | sim | Detalhe legível. **Nunca** credenciais ou dados sensíveis |
| `correlation_id` | `varchar(64)` | sim | Correlaciona registros de uma requisição ou execução |
| `detail_truncated` | `boolean` | não | Indica que `detail` foi cortado por exceder o limite |

Índices:

| Nome | Colunas | Consulta prevista |
|---|---|---|
| `ix_audit_log_occurred_at` | `occurred_at` | Timeline geral |
| `ix_audit_log_subject` | `subject_type`, `subject_id` | Auditoria de uma entidade |
| `ix_audit_log_correlation_id` | `correlation_id` | Rastreio de uma execução inteira |
| `ix_audit_log_category_outcome` | `category`, `outcome` | Recusas de segurança, falhas por área |

**Por que `Denied` é separado de `Failed`:** recusa por permissão é sinal de
segurança; erro de execução é defeito. Confundir os dois esconde tentativa de acesso
indevido no meio de ruído operacional.

**Por que detalhe longo é truncado, não rejeitado:** auditoria que derruba a operação
auditada incentiva a desligar a auditoria. O corte é registrado em
`detail_truncated`.

---

---

## Esquema completo (Fase C)

16 tabelas, verificadas no banco em 2026-11-30.

| Tabela | Colunas | Índices | Conteúdo |
|---|---:|---:|---|
| `agent` | 17 | 3 | Profissional virtual. Contadores de fatos; taxas são calculadas, não persistidas |
| `agent_configuration` | 11 | 2 | Instruções de sistema e limites de execução e orçamento |
| `agent_model_configuration` | 8 | 2 | Provedor e modelos. Um agente, um provedor |
| `agent_skill` | 5 | 2 | Especialidades técnicas |
| `agent_permission` | 5 | 2 | Permissões, com autor e data da concessão |
| `project` | 15 | 3 | Projeto, com o consentimento de IA externa |
| `project_workspace` | 11 | 3 | Diretório autorizado. Raiz do path jail |
| `demand` | 25 | 5 | Unidade de trabalho |
| `demand_status_history` | 9 | 3 | Transições, append-only |
| `demand_analysis` | 16 | 4 | Análise técnica, com oito listas em `jsonb` |
| `demand_estimate` | 14 | 3 | Estimativa em intervalos, com `CHECK` constraints |
| `agent_execution` | 20 | 4 | Execução retomável, com checkpoint |
| `agent_execution_step` | 14 | 2 | Passos. Maior volume previsto |
| `agent_tool_execution` | 14 | 4 | Auditoria de ferramentas, recusas incluídas |
| `token_usage` | 15 | 5 | Consumo por chamada ao modelo |
| `audit_log` | 12 | 5 | Trilha transversal, append-only |

### Decisões de modelagem que valem registro

**Identificadores.** `Guid` v7 (`Guid.CreateVersion7()`) para entidades de negócio: ordenável por tempo, com localidade de índice, e gerado no domínio — o que permite montar um agregado completo antes de salvar. `bigint` identity para as tabelas de alto volume (`audit_log`, `demand_status_history`, `agent_execution_step`, `agent_tool_execution`, `token_usage`).

**Nada derivado é persistido.** `Agent.ApprovalRate`, `Agent.ReworkRate`, `ProjectWorkspace.AllowsWrite`, `AgentPermission.IsWriteOperation`, `Demand.HasAnalysis` e `DemandEstimate.AgentTimeWithinEstimate` são calculados. Guardar um valor derivado em coluna cria a possibilidade de ele divergir do fato que o originou — e `AllowsWrite` em coluna permitiria um workspace marcado como somente leitura com a coluna dizendo que aceita escrita.

**Listas estruturadas em `jsonb`.** As oito listas de `demand_analysis` (objetos afetados, dependências, passos, riscos, premissas, impedimentos, perguntas abertas, conteúdo suspeito) são `jsonb`: consultáveis no PostgreSQL e sem oito tabelas filhas que só a análise lê.

**`CHECK` constraints em `demand_estimate`.** `ck_demand_estimate_human_range` e `ck_demand_estimate_agent_range` garantem `min > 0` e `max >= min` no banco, não só no domínio. A calibração de estimativas da Sprint 04 vai ler esta tabela por SQL, e um intervalo invertido gravado por um caminho futuro envenenaria o histórico em silêncio.

**Índice único parcial.** `ux_demand_external_id` tem filtro `WHERE external_id IS NOT NULL`: o identificador externo é único quando informado, e várias demandas podem não ter nenhum.

### Índices com propósito declarado

| Índice | Para quê |
|---|---|
| `ix_demand_queue` (`status`, `priority`, `created_at`) | Fila do Worker: `WHERE status='Assigned' ORDER BY priority DESC, created_at` com `FOR UPDATE SKIP LOCKED` (ADR-010) |
| `ix_agent_execution_recovery` (`status`, `last_heartbeat_at`) | Retomada após queda: execuções em `Running` sem heartbeat recente |
| `ux_agent_execution_step_sequence` (`execution_id`, `sequence`) | Único: dois passos com o mesmo número tornariam a retomada ambígua |
| `ix_agent_tool_execution_agent_status` | Consulta de segurança: toda recusa de ferramenta, por agente |
| `ix_token_usage_demand` (`demand_id`, `occurred_at`) | Gate de orçamento: custo acumulado da demanda antes de cada chamada (ADR-013) |
| `ux_agent_permission_agent_kind` | Único: barreira final contra concessão duplicada por condição de corrida |
| `ux_project_workspace_project_root` | Único: dois path jails sobre a mesma árvore não isolam nada |
| `ux_agent_name`, `ux_project_code` | Únicos de negócio |

### Aplicadas

| Migration | Data | Conteúdo |
|---|---|---|
| `20261130130100_Initial` | 2026-11-30 | `audit_log` |
| `20261130134710_DomainEntities` | 2026-11-30 | As 15 tabelas restantes, com índices e `CHECK` constraints |

---

## Esquema planejado

### Sprint 02+

`ProjectRepository`, `DemandImplementation`, `DemandReview`, `ApprovalRequest`, `DemandDependency`, `DemandBlocker`.

### Sprint 03+ — memória vetorial e qualidade

`AgentMemory`, `ProjectKnowledge` com coluna `vector`; `TestPlan`, `TestCase`, `TestExecution`, `TestEvidence`, `Defect`. O `pgvector` já está instalado desde a Fase B justamente para evitar migration de extensão depois.

Índice previsto: HNSW sobre a coluna de embedding. A dimensão depende do modelo escolhido e será fixada na Sprint 03, com o modelo e a data registrados na própria linha, junto com origem, versão, nível de confiança e permissão de acesso.

### Sprint 04+ — comunicação e custo

`AgentCommunication`, `AgentBudget`, `ProjectBudget`, `CostPolicy`, `ExecutionCost`.

### Sprint 06 — multi-tenancy

`Organization`, `Team`, `TeamMember`, `Subscription`, `SubscriptionPlan`, `User`, `Role`, `Permission`.

### Isolamento entre projetos

Memória e conhecimento são sempre filtrados por `project_id`. Informação de um
projeto não pode ser recuperada no contexto de outro. Isso é requisito de segurança,
não de modelagem — ver [SECURITY.md](SECURITY.md).

---

## Testes

`tests/VoxAgents.IntegrationTests/Infrastructure/DatabaseSchemaTests.cs` verifica
contra o banco real: versão 18, pgvector presente, zero migrations pendentes,
gravação e leitura de auditoria, recusa de alteração (tentada por reflexão) e recusa
de remoção.

Sem `VOXAGENTS_TEST_CONNECTION` definida, os testes são reportados como **ignorados**,
nunca como aprovados:

```powershell
$env:VOXAGENTS_TEST_CONNECTION = "Host=localhost;Port=5433;Database=voxagents;Username=voxagents;Password=<senha do .env>"; dotnet test --project tests/VoxAgents.IntegrationTests
```
