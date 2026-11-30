# Roadmap

Uma sprint por vez. Cada sprint é dividida em fases pequenas, com aprovação entre
elas. Nenhuma sprint é executada antecipadamente.

---

## Sprint 01 — Fundação e análise técnica

**Objetivo.** Dada uma demanda, Arthur investiga código PowerBuilder real, produz
análise técnica e estimativa estruturadas, persiste tudo e para para aprovação
humana. Sem alterar o código analisado.

| Fase | Escopo | Estado |
|---|---|---|
| A | Diagnóstico e planejamento | **concluída** |
| B | Fundação: solução, PostgreSQL, EF Core, health check, auditoria | **concluída** |
| C | Domínio, máquina de estados, API de agente/projeto/demanda | **concluída** |
| D | Motor de IA: Anthropic Claude primário, orçamento, tokens | aguardando aprovação |
| E | Ferramentas de pesquisa e leitura, path jail | pendente |
| F | Agente Arthur, ciclo de execução, análise e estimativa | pendente |
| G | Consolidação, documentação, demonstração | pendente |

Detalhes em [sprints/SPRINT_01.md](sprints/SPRINT_01.md).

---

## Sprint 02 — Desenvolvimento autônomo

- Workspaces isolados por projeto
- Integração Git (clone, status, log, diff, checkout, branch, commit; `push` só com aprovação)
- Integração SVN (checkout, update, status, log, diff; `commit` só com aprovação)
- Criação de branch e ambiente isolado
- Alteração controlada de código, com diff gerado e revisável
- Ferramentas PowerBuilder: export e import via ORCAScript
- Compilação via PBAutoBuild, com **spike dedicado** antes do compromisso
- Aprovação humana antes da implementação
- Commits locais

**Pré-requisitos:** atualizar cliente SVN para 1.14 (I-06); licença de PowerBuilder
válida para build.

**Risco principal.** Automação de build do PowerBuilder 22 é a parte mais
imprevisível de todo o roadmap: depende de licença, de configuração de workspace e de
comportamento não documentado do `pbautobuild`. Mantida fora da Sprint 01 de
propósito, para descobrir isso com a fundação já estável.

---

## Sprint 03 — Agente tester

- Implementar Helena
- Planos e casos de teste derivados dos critérios de aceite, **não** do relato de Arthur
- Execução dos testes disponíveis
- Registro de evidências
- Aprovação e reprovação de demandas
- Ciclos de retrabalho (máximo 3 automáticos)
- Memória vetorial com pgvector e RAG, com indexação incremental
- *Spike* de automação de interface desktop (FlaUI primeiro)

**Regra que define a sprint.** Helena não aprova porque Arthur disse que concluiu.
Teste não executado é `NotExecuted`, `Blocked` ou `Inconclusive` — nunca `Passed`.
Helena não altera código de produção.

---

## Sprint 04 — Orquestração multiagentes

- Implementar Victor (tech lead)
- Comunicação entre agentes, persistida
- Distribuição de demandas e revisão de estimativas
- Execução paralela com limite de concorrência
- Gestão de custos e produtividade
- Recuperação de falhas e checkpoints consolidados
- Calibração de estimativas pelo histórico real

---

## Sprint 05 — Central de gerenciamento

- Frontend Angular 22.3.0
- Dashboard, Kanban, central de aprovações
- Monitoramento de execução em tempo real via SignalR
- Visualização de diffs
- Relatórios de testes, indicadores de produtividade e financeiros
- Gestão de agentes, ferramentas, permissões e bases de conhecimento
- Tema claro e escuro, responsivo
- Testes com Playwright

**Pré-requisitos:** Node 24 LTS (I-03) e Angular CLI 22 (I-04).

**Regra.** Não implementar o frontend antes de o motor de agentes estar validado.

---

## Sprint 06 — Expansão

- Novos agentes especializados
- Integração com Jira, Azure DevOps, GitHub e outros sistemas de demandas
- Suporte a múltiplos projetos e múltiplas equipes
- Preparação para comercialização

---

## O que fica fora por decisão

| Item | Motivo |
|---|---|
| Microsserviços | ADR-002. Reavaliar somente com volume que justifique. |
| Terminal irrestrito para o modelo | Nunca. Executor com lista de permissão. |
| Escrita em banco de projeto analisado | Somente leitura, por enquanto e por padrão. |
| `push` ou `merge` automático | Nunca, em nenhuma sprint. |
| As 31 entidades de uma vez | 14 na Sprint 01; o resto quando houver uso. |
