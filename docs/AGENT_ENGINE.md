# Motor de agentes

> **Estado:** projetado. Implementação na Fase F da Sprint 01. Este documento é o
> contrato que a implementação deve cumprir.

O motor é independente da interface gráfica (`VoxAgents.AgentEngine` não referencia
`VoxAgents.Api` nem ASP.NET Core — verificado por teste de arquitetura).

---

## Ciclo de execução

```
 1. Recebimento do objetivo          ← demanda adquirida pelo Worker
 2. Recuperação de contexto          ← memória, conhecimento do projeto, histórico
 3. Planejamento                     ← modelo propõe próximos passos
 4. Seleção de ferramenta autorizada ← ToolRegistry + AgentPermission
 5. Execução da ferramenta           ← path jail, timeout, auditoria
 6. Análise do resultado             ← modelo interpreta a saída
 7. Replanejamento (se necessário)   ← volta a 3, dentro dos limites
 8. Registro das atividades          ← AgentExecutionStep + AuditLog
 9. Persistência do estado           ← checkpoint
10. Entrega do resultado             ← DemandAnalysis + DemandEstimate
```

A orquestração controla as transições. O modelo executa tarefas cognitivas dentro de
limites (ADR-005). Não há dependência de uma conversa contínua com o modelo: o
contexto é remontado a partir do estado persistido a cada passo.

---

## Estados de uma execução

```
Pending → Running → Completed
            │  │
            │  ├──→ Paused ──→ Running
            │  ├──→ Cancelled
            │  ├──→ Failed
            │  └──→ BudgetExceeded
```

Cada passo gera um `AgentExecutionStep` com número de sequência, tipo
(`Plan`, `ToolCall`, `Analysis`, `Decision`), entrada, saída, duração, tokens e custo.

---

## Limites obrigatórios

| Limite | Padrão inicial | Onde é verificado |
|---|---|---|
| Iterações por execução | 25 | antes de cada passo |
| Chamadas ao modelo por demanda | 40 | gate de orçamento |
| Tokens por demanda | configurável por projeto | gate de orçamento |
| Custo em moeda por demanda | configurável por projeto | gate de orçamento |
| Timeout por ferramenta | 60 s | executor |
| Timeout global da execução | 30 min | laço principal |
| Tentativas por ferramenta | 2 | laço de ferramenta |
| Ciclos de retrabalho automáticos | 3 | fluxo da demanda |
| Execuções concorrentes no Worker | 2 | host (RAM de 15,7 GB) |

O gate de orçamento verifica **antes** de chamar o modelo (ADR-013). Controle de
custo reativo não é controle: é relatório.

### Prevenção de laço infinito

Três mecanismos, porque um só falha:

1. Teto de iterações.
2. Detecção de repetição: a mesma ferramenta com os mesmos parâmetros duas vezes
   consecutivas sem mudança de estado encerra a execução como `Failed`, com o motivo
   registrado.
3. Timeout global.

---

## Retomada após falha

O estado vive no banco, não na memória. Em caso de queda do processo:

1. Execuções em `Running` sem *heartbeat* recente são marcadas como retomáveis.
2. Na retomada, o motor carrega os `AgentExecutionStep` já concluídos.
3. Passos já concluídos **não são reexecutados**, e chamadas ao modelo já feitas não
   são repetidas — isso é dinheiro.
4. A execução continua do último checkpoint.

Critério de aceite da Fase F: matar o Worker no meio de uma análise e reiniciá-lo; a
execução continua sem repetir chamadas já concluídas.

---

## Cancelamento e pausa

Cancelamento usa `CancellationToken` propagado por todo o caminho, incluindo
chamadas HTTP ao provedor de IA e execução de processos. Critério de aceite: até 10
segundos entre o pedido e a parada efetiva.

Pausa grava checkpoint e libera o slot de concorrência.

---

## Aquisição de trabalho

```sql
SELECT ... FROM demand
WHERE status = 'Assigned'
ORDER BY priority DESC, created_at
LIMIT 1
FOR UPDATE SKIP LOCKED;
```

Dois workers nunca pegam a mesma demanda, sem broker de mensagens (ADR-010).

---

## Comunicação entre agentes

> Sprint 04.

Mensagens persistidas em `AgentCommunication`, nunca em memória compartilhada.
Transferência de responsabilidade é uma transição de status auditada, não uma
chamada direta de um agente a outro.

---

## Aprovações humanas

Quando o motor encontra um ponto que exige decisão humana, grava
`ApprovalRequest`, move a demanda para `AwaitingApproval` e **encerra a execução**.
Não fica aguardando em memória: isso prenderia um slot de concorrência por horas ou
dias.

A aprovação chega como novo evento e inicia uma nova execução.

---

## Isolamento

| Dimensão | Isolamento |
|---|---|
| Sistema de arquivos | path jail no workspace do projeto (ADR-009) |
| Processos | lista de executáveis autorizados, diretório restrito |
| Memória | filtrada por `project_id`; informação de um projeto não vaza para outro |
| Permissões | verificadas por chamada; não existe ferramenta que conceda permissão |
| Custo | orçamento por demanda |

---

## O que o motor não faz

- Não confia no modelo para decidir se a demanda está concluída.
- Não mantém conversa contínua como fonte de estado.
- Não executa ferramenta sem permissão verificada em tempo de execução.
- Não aplica migration.
- Não faz `push`, `merge` nem publicação.
- Não escreve fora do workspace autorizado.
- Na Sprint 01, não escreve em lugar nenhum (ADR-014).
