# Spec 001: Protótipo da arquitetura híbrida de persistência

**Estado:** Draft (passa a Approved quando a secção 14 estiver vazia)
**Data:** 30/11/2026
**Fonte:** Relatório de Projeto, versão v43 (Capítulos 3, 4, 5 e 7)
**Entrega do relatório:** 18/01/2027

Em caso de conflito entre este ficheiro e o v43, regista-se o conflito na secção 13 ou 14. O código não diverge em silêncio de nenhum dos dois.

## 1. Problema e objetivo

Instanciar em .NET 10 a arquitetura híbrida (PostgreSQL, MongoDB, Redis, outbox e Redis Streams) e duas variantes monolíticas (V-PG e V-MG), para demonstrar os casos de uso UC-01 a UC-05 e executar a avaliação das hipóteses HP1 a HP7.

## 2. Âmbito

### Dentro

- RF-01 a RF-06 e RNF-01 a RNF-05.
- RF-04 e RNF-06 até passarem os testes de aceitação L1 e L2.
- Variantes H, V-PG e V-MG, escolhidas por configuração.
- Simulador de dados, cenários de carga, injeção de falhas e recolha de métricas.

### Fora

- Reservas, subscrições e contratos.
- Imagens de reconhecimento de matrículas e integração com parquímetros.
- Interface gráfica.
- Gateway de pagamentos real (o pagamento é simulado no processo).
- Apache Kafka, Cassandra, Cosmos DB, *sharding* e distribuição por várias regiões.

## 3. Cenário de referência (Tabela 9)

| Parâmetro | Valor |
|---|---|
| Lugares monitorizados | 5 000 |
| Eventos por sensor | 1 a cada 5 min (288 por dia) |
| Eventos por dia | cerca de 1,44 milhões |
| Débito médio / pico | 17 / 170 eventos por segundo |
| Sessões | 30 000 por dia (0,35/s em média, 3,5/s no pico) |
| Consultas de disponibilidade | 3,5/s em média, 35/s no pico |
| Pedidos de relatório | 1 por minuto |

## 4. Solução .NET

```
src/
  Parking.Domain/                  entidades, regras e cálculo de tarifas; sem dependências
  Parking.Application/             casos de uso e interfaces (repositórios, IOutbox, IEventBus)
  Parking.Infrastructure.Postgres/ EF Core, migrações, outbox, auditoria, analítica, V-PG
  Parking.Infrastructure.Mongo/    registo de eventos, arquivo, V-MG
  Parking.Infrastructure.Redis/    estado, geo, pub/sub, Redis Streams
  Parking.Api/                     endpoints, ingestão, autenticação
  Parking.Workers/                 publicador, projetores, republicador, agregação, ciclo de vida
tools/Parking.Simulator/           gerador determinístico e resultado de referência
load/Parking.LoadTests/            cenários NBomber
tests/
  Parking.UnitTests/
  Parking.IntegrationTests/        Testcontainers, cenários funcionais
  Parking.ArchitectureTests/
deploy/                            docker compose por variante, certificados, observabilidade
scripts/                           reposição, falhas, verificação de integridade
results/                           dados brutos por execução
docs/                              esta especificação, guião, registo de decisões
```

Dependências: `Domain` não referencia nada; `Application` referencia `Domain`; as infraestruturas referenciam `Application` e `Domain`; só `Api` e `Workers` referenciam as infraestruturas.

Seleção da variante: `Persistence:Variant` = `H` | `VPG` | `VMG`.

## 5. Modelo do domínio

| Entidade | Atributos principais | Regras |
|---|---|---|
| Park | id, nome, localização, capacidade, tipo, operatorId, zoneId | capacidade > 0 |
| ParkingSlot | id, parkId, código, tipo de viatura | código único por parque |
| Sensor | id, slotId, modelo, firmware, estado | no máximo um sensor ativo por lugar |
| Tariff | id, zoneId, validFrom, validTo, preços | versão imutável; sem sobreposição por zona |
| User | id, nome, email, função | dados pessoais cifrados na aplicação |
| Vehicle | id, userId, matrícula, tipo | matrícula cifrada e com hash para pesquisa |
| PaymentMethod | id, userId, tipo, token fictício | nunca guardar dados de cartão |
| ParkingSession | id, slotId, vehicleId, userId, tariffId, startedAt, plannedEndAt, endedAt, amount, status, versão | `Open` → `Closed` → `Paid`; uma sessão aberta por lugar e por viatura |
| Payment | id, sessionId, paymentMethodId, amount, paidAt | `sessionId` único |
| OccupancyEvent | eventId, sensorId, slotId, parkId, type, occurredAt, receivedAt, sensorType, metadata | imutável; `metadata` extensível |

Convenções: identificadores com `Guid.CreateVersion7()`, instantes em UTC obtidos de `TimeProvider`, montantes em `decimal` (EUR).

## 6. Modelos de persistência (variante H)

### 6.1 PostgreSQL

- Esquemas: `core` (configuração, utilizadores, sessões, pagamentos), `messaging` (outbox e inbox), `audit`, `analytics`.
- `messaging.outbox(id, type, payload jsonb, occurred_at, published_at, attempts)`, escrita na transação da alteração de negócio.
- `messaging.inbox(consumer, message_id)` com chave composta, para consumidores idempotentes.
- `audit.entries` só por acréscimo: um *trigger* rejeita `UPDATE` e `DELETE`, e a função da aplicação não tem essas permissões.
- `analytics.occupancy_{hour,day,week,month}` e `analytics.revenue_{hour,day,week,month}`, por lugar, parque, zona e tipo de viatura.
- Concorrência otimista com a coluna `xmin` como *token*.
- Índice único parcial para sessões abertas, por lugar e por viatura.
- PostGIS para a geografia dos parques.
- Primário com uma réplica síncrona, `fsync` ativo.

### 6.2 MongoDB

Coleção `occupancy_events` (coleção normal, para permitir `_id` único):

```json
{
  "_id": "<eventId>",
  "sensorId": "…", "slotId": "…", "parkId": "…", "zoneId": "…",
  "type": "occupied | free",
  "occurredAt": "…", "receivedAt": "…",
  "sensorType": "magnetic-v1",
  "metadata": { "temperatureC": 18.2 },
  "pending": true,
  "expireAt": null
}
```

- Índices: `{parkId, occurredAt}`, `{slotId, occurredAt desc}`, `{receivedAt}`, parcial `{pending, receivedAt}` com filtro `pending: true`, TTL em `expireAt`.
- Coleção `rejected_events` para mensagens inválidas (A4).
- Conjunto replicado de três nós, escrita com `w: majority` e `j: true`, leituras no primário.

### 6.3 Redis

| Chave | Tipo | Conteúdo |
|---|---|---|
| `slot:{slotId}` | hash | estado, occurredAt, eventId, parkId, zoneId, tipo |
| `free:park:{parkId}` | hash | lugares livres por tipo de viatura |
| `free:zone:{zoneId}` | hash | lugares livres por tipo de viatura |
| `park:{parkId}` | hash | nome, zona, operador, capacidade |
| `geo:parks` | geo | posição dos parques |
| `occupancy.changed` | canal pub/sub | notificação de alteração |
| `stream:occupancy` | stream | eventos de sensores a projetar |
| `stream:domain` | stream | eventos publicados pelo outbox |
| `state:ready` | string | marca de estado reconstruído |

`appendfsync always`, primário com réplica, instância sem *cluster*. Os *streams* têm comprimento máximo aproximado, configurável.

## 7. Fluxos

### 7.1 Ingestão (decisão: MongoDB primeiro)

1. A API valida os campos mínimos. Se falhar, grava em `rejected_events` e devolve 400.
2. Insere o evento no MongoDB (`w: majority`, `j: true`). Chave repetida: devolve `200` com `status: duplicate`, sem publicar.
3. Publica em `stream:occupancy` com o `traceparent`. Uma falha do Redis não anula a aceitação.
4. Devolve `202`.
5. O projetor (grupo de consumidores) aplica um *script* Lua que, numa só operação:
   - ignora o evento se `occurredAt` for anterior ao guardado (empate: comparar `eventId`);
   - atualiza `slot:{id}`;
   - altera os contadores só se o estado mudar;
   - publica em `occupancy.changed`.
6. O projetor remove `pending` no MongoDB e só depois faz `XACK`.
7. O republicador volta a publicar eventos com `pending: true` há mais de 30 s (valor configurável), em lotes limitados. Mensagens pendentes de consumidores parados são recuperadas com `XAUTOCLAIM`.

Garantia: um evento com resposta `202` está confirmado na maioria dos nós do MongoDB. A entrega à projeção é «pelo menos uma vez».

### 7.2 Comandos e outbox

1. O comando altera as entidades, escreve a entrada de auditoria e, através de `IOutbox`, a mensagem no outbox numa só transação.
2. O publicador lê com `FOR UPDATE SKIP LOCKED`, publica em `stream:domain` e marca `published_at`.
3. Os projetores aplicam a configuração no Redis (versão por entidade) e a receita nas tabelas analíticas (com inbox).

### 7.3 Reconstrução do estado (H1)

Se `state:ready` não existir: marcar o serviço de disponibilidade como indisponível (503), recriar os grupos de consumidores, carregar a configuração do PostgreSQL, aplicar o último evento de cada lugar a partir do MongoDB com o mesmo *script* Lua e definir `state:ready`. Um lugar sem eventos ativos fica livre. Alvo: menos de 60 s para 5 000 lugares.

### 7.4 Agregação e ciclo de vida

- A agregação recalcula os intervalos afetados por eventos recebidos desde a última marca (por `receivedAt`, com sobreposição). Recalcular o mesmo intervalo dá o mesmo resultado.
- A ocupação de um intervalo usa o último estado anterior ao seu início.
- Eventos com mais de 90 dias, segundo o `TimeProvider`, já agregados e sem `pending`: exportar para ficheiros NDJSON comprimidos, verificar contagem e *hash*, e só então definir `expireAt`.
- `expireAt` usa o relógio real do sistema, porque o TTL do MongoDB não conhece o relógio simulado.
- `Lifecycle:Enabled` liga ou desliga as políticas (J1).

## 8. API

Prefixo `/api/v1`. Erros em *ProblemDetails* com `code` estável.

| Método e rota | Função | Requisito | Respostas |
|---|---|---|---|
| `POST /occupancy-events` | Sensor | RF-01 | 202, 200 (duplicado), 400 |
| `POST /sessions` | Driver | RF-02 | 201, 404, 409 |
| `POST /sessions/{id}/extend` | Driver | RF-02 | 200, 404, 409 |
| `POST /sessions/{id}/close` (pagamento opcional) | Driver | RF-02 | 200, 404, 409 |
| `POST /sessions/{id}/payment` | Driver | RF-02 | 200, 404, 409 |
| `GET /sessions/{id}` | Driver | RF-02 | 200, 404 |
| `GET /availability?parkId&zoneId&operatorId&vehicleType` | Driver | RF-03 | 200, 503 |
| `GET /parks/nearby?lat&lon&radiusM&sort=distance\|availability` | Driver | RF-04 | 200, 400 |
| `GET /reports/occupancy?from&to&granularity&groupBy&format=json\|csv` | MunicipalManager | RF-05 | 200, 400 |
| `GET /reports/revenue?…` | MunicipalManager | RF-05 | 200, 400 |
| `GET, POST, PUT /parks`, `/slots`, `/sensors`, `/tariffs` | ParkOperator | RF-06 | 200, 201, 400, 404, 409 |
| `DELETE /users/{id}/personal-data` | Admin | RNF-06 | 204, 404 |
| `GET /health/live`, `/health/ready` | anónimo | operação | 200, 503 |

Evento de ocupação:

```json
{ "eventId": "uuid", "sensorId": "uuid", "slotId": "uuid",
  "type": "occupied", "occurredAt": "2027-01-04T09:15:00Z",
  "sensorType": "multi-v2", "metadata": { "co2Ppm": 520 } }
```

Obrigatórios: `eventId`, `sensorId`, `slotId`, `type`, `occurredAt`.

Códigos de erro mínimos: `validation-failed`, `not-found`, `sessions.slot-already-occupied`, `sessions.invalid-state`, `stale-version`, `tariffs.overlap`, `availability.rebuilding`.

Autenticação: JWT de um emissor de teste local. Funções: `Sensor`, `Driver`, `ParkOperator`, `MunicipalManager`, `Admin`.

## 9. Regras de negócio

- A tarifa de uma sessão fica fixada na abertura (B4).
- Cálculo proposto: `preço por hora × minutos / 60`, com minutos arredondados para cima, valor mínimo e máximo diário, arredondamento a 2 casas (ver Q3).
- Fecho com pagamento: cálculo, pagamento, estados `Closed` e `Paid`, auditoria e outbox numa só transação (B2).
- Fechos concorrentes: um sucesso, os restantes 409 (B3).
- Abrir uma sessão não altera o estado do sensor: a disponibilidade resulta só dos eventos.
- Apagamento de dados pessoais: pseudonimizar utilizador e viaturas e manter os registos financeiros. Os eventos de ocupação não têm dados pessoais.

## 10. Variantes de comparação

| Aspeto | H | V-PG | V-MG |
|---|---|---|---|
| Eventos | MongoDB | tabela com JSONB | coleção |
| Estado | Redis | tabela | coleção |
| Sessões e pagamentos | PostgreSQL | PostgreSQL | transações multidocumento |
| Projeção | assíncrona (stream) | na transação do evento (Q1) | na transação do evento (Q1) |
| Outbox | PostgreSQL, publicado em Redis Streams | por decidir (Q1) | por decidir (Q1) |
| Geografia | Redis GEO | PostGIS | índice 2dsphere |
| Analítica | tabelas de resumo | tabelas de resumo | coleções de resumo |

As três variantes usam a mesma API, o mesmo `Domain`, os mesmos contratos e os mesmos testes funcionais. V-PG e V-MG recebem índices e configuração adequados, documentados em `docs/baselines.md` (validade da comparação).

## 11. Requisitos não funcionais e ambiente

| ID | Critério |
|---|---|
| RNF-01 | P95: disponibilidade < 200 ms; evento recebido até visível < 1 s; escrita de sessão < 2 s |
| RNF-02 | eficiência de escalonamento ≥ 0,8 com 2 e 4 consumidores |
| RNF-03 | RTO < 60 s; zero eventos e transações confirmados perdidos |
| RNF-04 | campos novos sem migração síncrona e com 0 s de indisponibilidade |
| RNF-05 | armazenamento total ≥ 10 % inferior e CPU por milhão de eventos ≥ 5 % inferior, agregados exatos |
| RNF-06 | cifragem em trânsito e em repouso, RBAC, auditoria só por acréscimo |

Ambiente: Windows 11 Pro, Docker Desktop (VM limitada a 18 GB), Ryzen 5 3600X, 24 GB, docker compose. Variante: 6 vCPU e 12 GB. API: 2 vCPU e 2 GB. Gerador de carga: 2 vCPU e 2 GB.

Repartição inicial em H: PostgreSQL 1,5 vCPU / 3 GB; MongoDB 2,5 / 5,5; Redis 0,5 / 1,5; publicador 0,5; até 4 projetores de 0,25. Os 2 GB de memória restantes são do publicador e dos projetores. O republicador, a agregação e o ciclo de vida contam para este orçamento.

Imagens e pacotes com versão exata, registada em `docs/versions.md`. Nenhuma versão é escrita de memória.

Observabilidade: OpenTelemetry (um rastreio por evento), Prometheus, Grafana, cAdvisor, `pg_stat_statements` e o *profiler* do MongoDB. Verificar na Fase 1 se o cAdvisor devolve métricas por contentor no Docker Desktop; em alternativa, recolher `docker stats`.

Carga: NBomber, com modelo aberto. Segundo o fornecedor, o uso académico em dissertações é gratuito (https://nbomber.com); confirmar a licença da versão instalada.

## 12. Critérios de aceitação

| ID | Dado / quando | Então |
|---|---|---|
| A1 | evento válido | persistido e estado atualizado |
| A2 | mesmo `eventId` entregue várias vezes | persistido uma vez; estado inalterado |
| A3 | eventos do mesmo lugar fora de ordem | estado final igual ao do `occurredAt` mais recente |
| A4 | campos em falta, tipos inválidos ou JSON malformado | rejeitado, registado, sem efeito no estado |
| B1 | abrir, prolongar, fechar e pagar | `Open` → `Closed` → `Paid`, cada mudança atómica |
| B2 | falha entre o cálculo e o registo do pagamento | retrocesso completo |
| B3 | 100 repetições de fechos concorrentes | um fecho e uma cobrança |
| B4 | alterar tarifa, parque ou lugar com sessões abertas | integridade mantida; cálculo correto |
| C1 | consulta por parque, zona e tipo | contagens iguais ao estado real |
| D1 | dados de resultado conhecido | agregados sem diferenças |
| E1 | 0,5× a carga média, 30 min | registo de referência |
| E2 | 17 eventos/s, 1 h, carga mista | P95 dentro do RNF-01; 0 perdidos; atraso final ≤ 17 eventos; fila vazia em < 60 s |
| E3 | 170 eventos/s, 15 min | igual, com atraso final ≤ 170 eventos |
| F1 | rampa com 1, 2 e 4 consumidores | eficiência ≥ 0,8; latência dentro do RNF-01 |
| G1 | carga com alterações | janela de consistência P95 < 1 s |
| G2 | publicador parado com N mensagens e reiniciado | N publicadas; 0 perdidas |
| G3 | entrega repetida aos projetores | estados inalterados |
| H1 | perda total do Redis | estado igual ao anterior; reconstrução < 60 s |
| I1 | novo tipo de sensor à carga nominal | 0 s de indisponibilidade |
| I2 | leitura de eventos antigos e novos | sem erros |
| I3 | a mesma alteração em V-PG e V-MG | tempos e indisponibilidade comparados |
| J1 | 24 h com ~120 dias de histórico, com e sem políticas, 3 pares | armazenamento ≥ 10 % e CPU ≥ 5 % inferiores; M-F3 = 0 |
| K1 | E1 a E3 em V-PG e V-MG; rampa em H e V-PG | decisão das HP7a e HP7b |
| L1 | consultas por raio em posições conhecidas | parques e ordem iguais à referência |
| L2 | verificação de segurança | TLS, cifragem em repouso, RBAC, auditoria imutável, apagamento |

Cada teste automatizado leva o identificador do cenário no nome ou numa *trait*. Cada cenário de desempenho corre 5 vezes por variante, com 5 min de aquecimento excluídos e sementes registadas. Análise: teste exato de Mann-Whitney bilateral, A12 e correção de Holm na HP7a.

## 13. Alterações ao relatório que resultam desta especificação

| N.º | Secção | Alteração |
|---|---|---|
| R1 | 5.3 e Figura 8 | eventos gravados no MongoDB antes de entrarem no barramento; republicador |
| R2 | 5.6.2, 5.8, Tabelas 17 e 18 | confirmar a coerência com R1 |
| R3 | 5.3, 5.4, 5.4.1 e 5.9 | reservas, contratos, câmaras e parquímetros fora do protótipo |
| R4 | 7.1.2 | indicar os componentes novos no orçamento de recursos |
| R5 | 8.3 | alinhar a frase sobre contadores do processador com a 7.1.2 |
| R6 | 5.9 | descrever .NET 10, bibliotecas e estrutura da solução |

## 14. Questões em aberto

Cada uma tem uma proposta. Confirma ou altera antes de aprovar; as marcadas com (O) pedem também o acordo do orientador.

| N.º | Questão | Proposta |
|---|---|---|
| Q1 (O) | Como processam os eventos as variantes monolíticas? O v43 não o especifica. | Evento e estado na mesma transação, sem barramento nem projetores; auditoria e receita também na transação do comando, sem outbox |
| Q2 | Fecho e pagamento num só pedido ou em dois? | Ambos suportados: pagamento opcional no fecho |
| Q3 | Fórmula da tarifa | A da secção 9 |
| Q4 (O) | Formato do armazenamento frio e como contar o armazenamento (todas as réplicas ou uma cópia) | NDJSON comprimido; contar uma cópia lógica de cada repositório |
| Q5 (O) | O que fica desligado em «sem políticas» no J1? A agregação é necessária aos relatórios, e ligar políticas acrescenta CPU. | Agregação ativa nos dois; alternar retenção, compressão e arquivo. Alterar a redação do J1. O alvo de CPU pode não ser atingido |
| Q6 (O) | As «24 h» do J1 são tempo real ou relógio acelerado? | Tempo real; se não couber no calendário, decidir antes de 20/12 |
| Q7 (O) | Cifragem em repouso: o MongoDB Community não a inclui | BitLocker no disco da máquina e cifragem na aplicação dos dados pessoais; declarar a limitação |
| Q8 | Resposta a um evento duplicado | 200 com `status: duplicate` |
| Q9 | Repartição de vCPU entre primários e réplicas | Ajustar no ensaio formativo e fixar antes das execuções sumativas |
| Q10 | Se o Redis se perder, as mensagens de domínio já marcadas como publicadas e ainda não consumidas perdem-se, e a receita agregada fica incompleta | Na reconstrução, voltar a publicar as mensagens do outbox sem registo no inbox |
