# Gestão de custos

> **Estado:** implementado na Fase D da Sprint 01. Limites por equipe e por
> organização entram na Sprint 04; multi-tenancy na Sprint 06.

Princípio que organiza tudo neste documento: **controle de custo reativo não é
controle, é relatório** (ADR-013). A verificação acontece antes de a chamada ser
feita, não depois de ela ser cobrada.

---

## O que é registrado

Uma linha de `token_usage` por **chamada ao modelo** — não um acumulado por
demanda. O acumulado é derivável; o detalhe, não. Sem o detalhe não se responde
"qual passo custou caro" nem se calibra preço por modelo.

| Campo | Conteúdo |
|---|---|
| `execution_id`, `demand_id`, `agent_id` | Correlação com execução, demanda e agente |
| `provider`, `model_id` | Quem respondeu, e com qual modelo |
| `input_tokens`, `output_tokens` | Consumo cobrado |
| `cached_input_tokens` | Leitura de cache, **separado** |
| `estimated_cost` | Calculado pela plataforma |
| `actual_cost` | Informado pelo provedor, quando disponível |
| `pricing_version` | Qual tabela de preços produziu o cálculo |
| `currency`, `duration_ms`, `occurred_at` | Moeda, latência, momento |

Consumo é registrado **mesmo quando a resposta não serve**. Uma tentativa
rejeitada por não conformidade também foi cobrada, e esconder isso falsearia o
custo da demanda.

### Por que `cached_input_tokens` é separado

Leitura de cache é cobrada a uma fração do preço de entrada — no Claude Opus 5.5,
$0,20 contra $4,00 por milhão, ou seja 5%. Somar token de cache a token de
entrada superestimaria o custo e faria o gate de orçamento bloquear execuções que
cabem no limite.

### Por que `pricing_version` existe

Preço de provedor muda. Um custo histórico recalculado com preço novo é um número
falso. Cada linha guarda a versão da tabela usada no cálculo, e a tabela
(`ModelPricingTable`) carrega a data de referência: **ao mudar qualquer preço,
mude também a versão.**

---

## Tabela de preços

Dólar por milhão de tokens. Versão `2026-11-30`, verificada nessa data.

| Modelo | Entrada | Saída | Leitura de cache |
|---|---:|---:|---:|
| `claude-opus-5-5` | 4,00 | 20,00 | 0,20 |
| `claude-opus-5` | 5,00 | 25,00 | 0,20 |
| `claude-sonnet-5-5` | 2,00 | 10,00 | 0,10 |
| `claude-haiku-5-5` | 0,10 | 0,50 | 0,01 ¹ |
| `claude-fable-5-2` | 8,00 | 40,00 | 0,20 |

¹ Onde o preço de leitura de cache não foi publicado, ele é derivado como 10% do
preço de entrada, que é a proporção padrão da Anthropic. Os derivados estão
marcados no comentário de cada linha em `ModelPricingTable`.

**Modelo ausente da tabela não impede a chamada:** o custo é registrado como zero
e isso fica visível no relatório. A alternativa — bloquear — faria um modelo novo
parar a plataforma por falta de uma linha de configuração.

**Modelos locais (Ollama, `LocalModel`) custam zero em dinheiro.** O custo deles é
tempo de máquina, que não entra no orçamento financeiro. Os limites de token
continuam valendo.

OpenAI, Azure OpenAI e Gemini **não têm preço na tabela**: preencher preço de
provedor que a plataforma ainda não chama produziria uma tabela que ninguém
verifica e que envelhece sem ser notada. Entra junto com o adaptador.

---

## Estratégia multimodelo

A diferença entre Opus e Haiku é de **40×** na entrada e **40×** na saída. Isso
torna a escolha de modelo por agente uma decisão econômica real, não cosmética.

| Agente | Modelo | Por quê |
|---|---|---|
| Arthur (desenvolvedor) | `claude-opus-5-5` | Análise de impacto em legado é a tarefa mais difícil do produto |
| Helena (tester) | `claude-sonnet-5-5` | Derivar casos de teste de critérios de aceite |
| Victor (tech lead) | `claude-opus-5-5` | Revisão técnica e avaliação de risco |
| Classificação, roteamento | `claude-haiku-5-5` | Tarefa simples, volume alto |

Regra da especificação, mantida: **não usar modelo mais caro quando um mais
econômico resolve, e não reduzir a qualidade de validação crítica para economizar
tokens.** A segunda metade da regra é a que costuma ser esquecida.

O modelo é configuração do agente (`agent_model_configuration`), não constante no
código: trocar o modelo de Arthur é um `UPDATE`, não um deploy.

---

## Gate de orçamento

Verificado **antes de cada chamada**, inclusive antes de cada re-solicitação: uma
nova tentativa custa dinheiro igual à primeira.

Três dimensões, nesta ordem:

| # | Dimensão | Teto |
|---|---|---|
| 1 | Chamadas ao modelo por demanda | `agent_configuration.max_model_calls_per_demand` (padrão 40) |
| 2 | Tokens por demanda | menor entre `agent_configuration` e `project` |
| 3 | Custo em dinheiro por demanda | menor entre `agent_configuration` e `project` |

A ordem importa pouco para o resultado e muito para a mensagem: a primeira
dimensão excedida é a que o relatório cita, e começar pela mais simples de
entender ajuda quem lê.

**Quando agente e projeto definem limite na mesma dimensão, vale o menor.** Um
teto de projeto não deve poder afrouxar o teto de um agente, nem o contrário.

### Projeção, não só consumo

O gate não compara apenas o já gasto com o teto. Ele projeta:

```
tokens projetados = tokens já gastos
                  + estimativa de entrada desta chamada
                  + máximo de saída permitido
```

Avaliar só o consumido deixaria passar a chamada que estoura o teto sozinha.

Para custo, a projeção usa o **pior caso**: entrada estimada mais saída máxima,
sem desconto de cache. Subestimar aqui deixaria passar exatamente a chamada que o
gate existe para impedir.

### Estimativa de tokens de entrada

Quatro caracteres por token. É aproximação conhecida e suficiente: o gate precisa
saber se a chamada **cabe**, não quanto exatamente vai custar. O consumo real vem
do provedor depois e é o que fica registrado.

Contagem exata exigiria uma chamada ao endpoint de contagem de tokens, que também
custa e também leva tempo — pagar duas chamadas para ter precisão numa estimativa
de admissão não se paga.

### Quando o gate nega

A chamada **não é feita**. O serviço lança `AiBudgetExceededException`, que é
distinta de falha de resposta: é parada deliberada, e o motor precisa saber a
diferença. A recusa é auditada com `category = Cost`, `outcome = Denied` e a
dimensão excedida.

Agente inexistente também é negado: executar sem teto conhecido é pior que não
executar.

---

## Auditoria de custo

| Ação | Categoria | Desfecho | Quando |
|---|---|---|---|
| `ModelCallSucceeded` | `Cost` | `Succeeded` | Resposta conforme, com tokens e custo no detalhe |
| `ModelCallBlockedByBudget` | `Cost` | `Denied` | Gate negou, com a dimensão excedida |
| `ModelCallFailed` | `Agent` | `Failed` | Esgotadas as tentativas, com os problemas |

---

## Limites configuráveis hoje

| Nível | Campos | Entidade |
|---|---|---|
| Agente | chamadas, tokens, custo, moeda | `agent_configuration` |
| Projeto | tokens, custo | `project` |
| Demanda | ciclos de retrabalho | `demand.max_automatic_rework_cycles` |

**Ainda não implementados**, conforme a especificação: limites por equipe e por
organização, limites diários e mensais, e alertas de consumo. Entram na Sprint 04
(gestão operacional) e na Sprint 06 (multi-tenancy). Registrar aqui o que falta é
parte do controle: um documento que só lista o que existe esconde o que não existe.

---

## Como consultar

Custo acumulado de uma demanda:

```sql
SELECT count(*) AS chamadas,
       sum(input_tokens) AS entrada,
       sum(output_tokens) AS saida,
       sum(cached_input_tokens) AS cache,
       sum(estimated_cost) AS custo,
       currency
FROM token_usage
WHERE demand_id = '<uuid>'
GROUP BY currency;
```

Custo por modelo no mês:

```sql
SELECT provider, model_id, pricing_version,
       count(*) AS chamadas,
       sum(estimated_cost) AS custo
FROM token_usage
WHERE occurred_at >= date_trunc('month', now())
GROUP BY provider, model_id, pricing_version
ORDER BY custo DESC;
```

Pela API: `GET /api/diagnostics/ai` informa a versão da tabela de preços vigente e
quais provedores estão configurados — sem revelar qualquer parte de uma credencial.
