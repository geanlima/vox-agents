# Sprint 01 — Fundação e análise técnica

**Objetivo.** Demonstrar o ciclo completo: cadastrar demanda → Arthur investiga
código real → análise técnica e estimativa estruturadas persistidas → demanda parada
aguardando aprovação humana. Sem tocar no código analisado.

---

## Fases

| Fase | Nome | Estado |
|---|---|---|
| A | Diagnóstico e planejamento | **concluída** |
| B | Fundação da solução e infraestrutura | **concluída** |
| C | Domínio, máquina de estados e API | **concluída** |
| D | Motor de IA (Anthropic Claude primário, ADR-018) | **concluída** |
| E | Ferramentas de leitura e path jail | **concluída** |
| F | Agente Arthur e ciclo de execução | aguardando aprovação |
| G | Consolidação e documentação | pendente |

---

## Fase A — Diagnóstico e planejamento ✅

Inspeção do ambiente sem modificar arquivos. Diagnóstico, arquitetura recomendada,
estrutura proposta, dependências verificadas, 14 decisões arquiteturais iniciais, 14
riscos e o plano em 7 fases com critérios de aceite.

**Achados decisivos:** PowerBuilder 22.0 completo com ORCAScript e PBAutoBuild;
ausência de PostgreSQL; ausência de MSVC; Node abaixo do mínimo do Angular 22;
`Serilog.AspNetCore` 11.0.0 pertencente à linha do .NET 11.

---

## Fase B — Fundação da solução e infraestrutura ✅

### Critérios de aceite

| # | Critério | Estado |
|---|---|---|
| 1 | PostgreSQL 18 no ar com extensão `vector` | ✅ 18.7, pgvector 0.8.7 |
| 2 | `dotnet build` sem erros **e sem avisos** | ✅ 0 avisos, 0 erros |
| 3 | `/health` 200 com check de banco; readiness ≠ liveness | ✅ |
| 4 | Migration inicial aplicada; histórico populado | ✅ `20261130130100_Initial` |
| 5 | Nenhum segredo em arquivo versionado | ✅ |
| 6 | `ARCHITECTURE.md`, `DECISIONS.md`, `PROJECT_STATUS.md` coerentes | ✅ |

### Entregue

Solução com 10 projetos, versionamento central de pacotes, SDK travado, container
PostgreSQL 18 com pgvector, `AuditLog` append-only com garantia em tempo de execução,
health checks com liveness e readiness separados, endpoint de diagnóstico, Worker
conectado ao banco, 27 testes passando.

Detalhamento em [../PROJECT_STATUS.md](../PROJECT_STATUS.md).

### Correções de rumo registradas

1. `Serilog.AspNetCore` 11.0.0 arrasta `Microsoft.Extensions.*` 11.x e quebra o build
   (`NU1109`). Correto para .NET 10: 10.0.0.
2. A imagem do PostgreSQL 18 exige mount em `/var/lib/postgresql`, não em
   `/var/lib/postgresql/data`.
3. A escolha de runner do `dotnet test` vive em `global.json`, não em `dotnet.config`.
4. Código gerado pelo EF Core precisa ser isento dos analisadores (ADR-016).

---

## Fase C — Domínio, máquina de estados e API ✅

### Critérios de aceite

| # | Critério | Estado |
|---|---|---|
| 1 | Entidades mapeadas, migration aplicada, `DATABASE.md` atualizado | ✅ 16 tabelas |
| 2 | Transições como lista explícita; inválida devolve 409 dizendo qual foi tentada | ✅ |
| 3 | Teste cobrindo **toda** transição inválida a partir de cada um dos 22 status | ✅ 22 × 22 |
| 4 | `Completed` inalcançável sem análise e aprovação | ✅ 12 casos |
| 5 | Endpoints com FluentValidation; 400 com detalhe por campo | ✅ |
| 6 | `ProjectWorkspace` exige caminho absoluto existente | ✅ 4 casos de recusa |
| 7 | Toda transição gera histórico **e** auditoria na mesma transação | ✅ verificado no banco |
| 8 | Build sem avisos; testes passando | ✅ 159 testes |

### Entregue

22 status, 9 tipos, 4 prioridades, 6 complexidades. 14 entidades em 16 tabelas.
Agentes como configuração (ADR-020). Estimativas em intervalos (ADR-021).
20 endpoints. 159 testes.

Detalhamento em [../PROJECT_STATUS.md](../PROJECT_STATUS.md).

### Dois defeitos encontrados durante a implementação

1. Um agente podia aprovar o próprio trabalho: a tabela de transições não olhava o ator. Corrigido pela ADR-023, com 403 em vez de 409.
2. A API só era hospedável uma vez por processo, por causa do `Log.Logger` estático do Serilog. Corrigido pela ADR-025.

---

## Fase D — Motor de inteligência artificial ✅

### Critérios de aceite

| # | Critério | Estado |
|---|---|---|
| 1 | `IAiProvider` sem tipo de `Anthropic`, `OpenAI` ou `Microsoft.Extensions.AI` na assinatura | ✅ teste de arquitetura verifica 5 prefixos de SDK |
| 2 | Chave de user-secrets; erro claro se ausente, sem registrar o valor | ✅ a mensagem traz o comando a executar |
| 3 | Não conformidade re-solicitada no máximo 2 vezes; na terceira, falha explícita | ✅ `MaxAttempts = 3` (ADR-030) |
| 4 | `TokenUsage` com entrada, saída, cache e custo por chamada | ✅ com `pricing_version` |
| 5 | Gate de orçamento bloqueia **antes** de enviar | ✅ teste prova que o provedor não é chamado |
| 6 | Teste do motor com `IAiProvider` falso, sem rede e sem custo | ✅ 19 testes com provedor roteirizado |
| 7 | Dois agentes com provedores ou modelos diferentes na mesma execução | ✅ registro resolve por `AiProviderKind` |

### Entregue

**Application** — `IAiProvider`, `IAiProviderRegistry`, `IAiBudgetGate`, `IModelPricing`, `IAiUsageReader`/`Writer`, e o `AiCompletionService` que orquestra: gate antes de cada tentativa, conformidade verificada na volta, problemas realimentados na re-solicitação, consumo registrado em todas as tentativas.

**Infrastructure** — `AnthropicAiProvider` contra o SDK nativo (efeito de raciocínio, saída estruturada, tokens de cache, detecção de recusa), `AiProviderRegistry`, `ModelPricingTable` versionada, `AiBudgetGate` com projeção de pior caso, `AiUsageRepository` com agregação no servidor.

**API** — `GET /api/diagnostics/ai`: provedores registrados, quais estão configurados e a versão da tabela de preços, sem revelar qualquer parte de credencial.

### Um bug encontrado pelo próprio teste

`ModelPricingTable.TryGetPrice` devolvia `out price` **nulo** no caminho de falha, porque `TryGetValue` deixa o default do dicionário — e para um `record class` o default é `null`, não um preço zero. A porta declara o parâmetro como não-anulável, então qualquer chamador que ignorasse o booleano teria `NullReferenceException` em vez de custo zero. Corrigido com atribuição explícita de `FreePrice`.

### Decisões

**ADR-027** adaptador nativo por provedor, refinando a ADR-018 · **ADR-028** conformidade verificada na volta, sem garimpar JSON de prosa · **ADR-029** recusa não é repetida, truncamento é · **ADR-030** três tentativas com consumo registrado em todas · **ADR-031** fallback de recusa do servidor não usado, com o motivo verificado no pacote.

### Não implementado, com motivo declarado

- **Fallback de recusa do servidor** (ADR-031): existe só no endpoint beta do SDK 13.14.0 — `MessageCreateParams` do endpoint estável não tem `Fallbacks` nem `Betas`. Verificado na documentação do pacote, não presumido.
- **Adaptadores de OpenAI, Azure OpenAI, Gemini e Ollama**: a porta e o registro já os suportam; o adaptador entra quando houver agente que os use.
- **Limites por equipe, organização, dia e mês**, e alertas de consumo: Sprint 04 e 06. Listados em [../COST_MANAGEMENT.md](../COST_MANAGEMENT.md).

### Documentação criada

[../TESTING_STRATEGY.md](../TESTING_STRATEGY.md) e [../COST_MANAGEMENT.md](../COST_MANAGEMENT.md), ambos obrigatórios pela especificação e sem conteúdo real antes desta fase.

### Pendência que atravessa a fase

A chave da Anthropic **não está configurada** (I-09, verificado: nem user-secrets nem variável de ambiente). O adaptador está pronto e testado contra provedor falso, mas o motor de IA **nunca foi exercitado de ponta a ponta contra o provedor real**. O smoke test existe e é reportado como ignorado.

---

## Fase E — Ferramentas de leitura e path jail ✅

| # | Critério | Estado |
|---|---|---|
| 1 | `IAgentTool` com nome, descrição, schema de entrada **e de saída**, permissão, timeout, política de aprovação e de auditoria, indicação de leitura/escrita | **Atendido** — todos os campos têm consequência de execução, nenhum é decorativo |
| 2 | As quatro ferramentas funcionando sobre um workspace real | **Atendido com ressalva** — ver abaixo |
| 3 | Path jail comprovado pelos casos de escape | **Atendido** — 23 testes, incluindo 3 com junction real |
| 4 | `.pbl`/`.pbd` recusados com mensagem | **Atendido** — por extensão **e** por assinatura `HDR*` |
| 5 | Agente sem permissão recebe recusa auditada como `Denied` | **Atendido** — nas duas trilhas, com categoria `Security` |
| 6 | Toda execução grava `AgentToolExecution` com parâmetros, duração e resultado | **Atendido** — inclusive recusas e ferramenta inexistente |
| 7 | Nenhuma ferramenta de escrita registrada | **Atendido** — teste falha se alguma aparecer |

### Seis ferramentas, todas de leitura

| Ferramenta | Permissão | Auditoria do resultado |
|---|---|---|
| `list_directory` | `FileSystemList` | sim |
| `find_files` | `FileSystemSearch` | sim |
| `read_file` | `FileSystemRead` | **não** — é código do cliente |
| `search_content` | `FileSystemSearch` | **não** — é código do cliente |
| `list_powerbuilder_objects` | `PowerBuilderAnalyze` | sim |
| `analyze_powerbuilder_object` | `PowerBuilderAnalyze` | sim |

### O path jail

Seis verificações, nenhuma omissível: byte nulo, UNC, caractere inválido, canonicalização, contenção textual na raiz e **ponto de nova análise em qualquer segmento entre a raiz e o alvo**.

A sexta é a que quase sempre falta, e é a razão da ADR-032: com uma junction em `<raiz>\atalho`, o caminho `<raiz>\atalho\segredo.txt` passa na contenção textual — textualmente está dentro — e lê de fora. Três testes criam junctions reais com `mklink /J` e exigem recusa.

### Análise estática de PowerBuilder

Sobre o formato real de export, verificado: `$PBExportHeader$`, `global type … from …`, `type … from … within …`, blocos de função e de evento, `on <objeto>.<evento>`, e para DataWindow o bloco `table(…)` com `retrieve="SELECT …"`.

Extrai objeto, ancestral, funções com escopo e tipo de retorno, eventos, controles, referências a outros objetos e, em DataWindow, tabelas, colunas e o SELECT.

**As limitações fazem parte do resultado** (ADR-036): análise textual não resolve sobrecarga, polimorfismo em tempo de execução nem chamada dinâmica, e as referências são candidatas por convenção de nome. A ferramenta instrui o agente a repassá-las nas premissas de qualquer estimativa.

### Ressalva do critério 2

As ferramentas foram validadas contra um workspace real, com fontes escritos à mão no formato verificado de export do PB 22 — incluindo um PBL com a assinatura `HDR*` real e um fonte em UTF-16LE com BOM e acentuação.

Isso prova as **ferramentas**: o parser reconhece o formato, o jail contém, o binário é recusado, o encoding é preservado.

**Não prova** a análise de legado real. Variedade, tamanho e as construções esquisitas de uma base de vinte anos só o projeto real tem, e essa validação continua dependendo do impedimento **I-05a**.

### Decisões

**ADR-032** reparse point em toda a cadeia · **ADR-033** regex sem retrocesso para padrão do modelo · **ADR-034** política de auditoria por ferramenta · **ADR-035** binário por extensão e assinatura, com inventário que relata binários · **ADR-036** limitações como parte do resultado.

### Dois erros que os testes pegaram

1. **`NotSupportedException` não era capturada.** Um padrão com retrovisor derrubava a ferramenta em vez de devolver "seu padrão usa recurso não suportado". A mensagem útil se perdia.
2. **A limpeza do teste apagava através de junction.** `Directory.Delete(recursive: true)` numa árvore com junction falhava por permissão — e, pior, era uma operação que podia alcançar arquivos fora do diretório temporário. A junction passou a ser removida como link, antes da árvore.

---

## Fase F — Agente Arthur e ciclo de execução

### Escopo

Persona de Arthur em `agents/arthur/`, ciclo de execução no `AgentEngine`,
checkpoints, retomada, cancelamento, timeout, análise técnica e estimativa
estruturadas, endpoint de consulta.

### Critérios de aceite

1. Arthur cadastrado com persona, instruções e permissões a partir de `agents/arthur/`.
2. Ciclo completo executado: objetivo → contexto → plano → ferramentas → análise → registro → entrega.
3. A análise cita **arquivos e objetos que existem de fato** no workspace, cada um verificável, cada leitura rastreável em `AgentToolExecution`.
4. Estimativa persistida em **intervalos** (ADR-021): `complexity`, `humanEffortMinutesMin`/`Max`, `estimatedAgentMinutesMin`/`Max`, `confidenceLevel`, `affectedObjects`, `implementationSteps`, `risks`, `assumptions`, `dependencies`, `blockers`, `requiresApproval`.
5. Demanda termina em `AwaitingApproval` — **nunca** em `Completed`.
6. `GET /api/demands/{id}/analysis` retorna a análise com passos de execução e custo.
7. **Retomada comprovada:** matar o Worker no meio da execução e reiniciá-lo; a execução continua do último checkpoint, sem repetir chamadas de modelo já concluídas.
8. Cancelamento comprovado: demanda cancelada interrompe a execução em até 10 segundos.
9. Timeout e limite de iterações comprovados por teste.
10. **Zero bytes escritos no projeto analisado** — verificado por hash recursivo antes e depois.

**Depende de você:** indicar o projeto PowerBuilder de análise (impedimento I-05).

---

## Fase G — Consolidação e documentação

### Critérios de aceite

1. Os 13 critérios de aceite da Sprint 01 demonstrados em sequência, com evidência registrada.
2. Os 11 documentos obrigatórios presentes e consistentes com o código.
3. `PROJECT_STATUS.md` permitindo a uma sessão nova retomar o projeto sem contexto prévio.
4. Suíte completa verde; nenhum teste ignorado sem justificativa escrita.
5. Pendências e dívidas técnicas listadas explicitamente.

---

## Critérios de aceite da Sprint 01 (especificação)

| # | Critério | Fase |
|---|---|---|
| 1 | Iniciar a aplicação backend | B ✅ |
| 2 | Conectar ao PostgreSQL | B ✅ |
| 3 | Cadastrar um agente desenvolvedor | C |
| 4 | Cadastrar um projeto PowerBuilder | C |
| 5 | Configurar um diretório de código-fonte autorizado | C |
| 6 | Cadastrar uma demanda | C |
| 7 | Atribuir a demanda ao agente Arthur | C |
| 8 | Executar a análise técnica com ferramentas reais de pesquisa e leitura | E + F |
| 9 | Identificar arquivos e objetos potencialmente envolvidos | F |
| 10 | Gerar uma estimativa estruturada | F |
| 11 | Registrar os resultados no banco | F |
| 12 | Consultar a análise através da API | F |
| 13 | Manter a demanda aguardando aprovação humana | F |
| 14 | Não modificar o código-fonte do projeto analisado | F (verificado por hash) |
