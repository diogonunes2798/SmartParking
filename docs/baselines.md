# Linhas de base: índices e configuração das variantes

Este documento justifica os índices e a configuração das três variantes, para que a comparação entre elas seja válida (especificação 001, secção 10; `mongodb.md`; decisão Q9b). Não contém valores de desempenho: esses vêm só de `results/`. Os valores de configuração citados vêm dos ficheiros indicados; as decisões, de `docs/decisions.md`.

Estado: a repartição de CPU ficou fixada no passo 8 da F6 (ensaio formativo, Q9; decisão F6-Q9). Os tamanhos de *cache* continuam provisórios; se mudarem, regista-se a razão e este documento atualiza-se antes da etiqueta `eval-v1`.

## 1. Orçamento de recursos

Cada variante tem 6 vCPU e 12 GB (`orchestration.md`). A API (2 vCPU / 2 GB) e o gerador de carga (2 vCPU / 2 GB) ficam fora, iguais nas três. O migrador (0,25 vCPU / 256 MB, na H e na V-PG; a V-MG não tem esquema a migrar) corre uma vez no arranque e termina, por isso não conta no regime estacionário.

| Componente | H (Q9a; F6-Q9) | V-PG (44a) | V-MG (50a; F6-Q9) |
|---|---|---|---|
| Base relacional, primário | 0,6 vCPU / 2 GB | 3,5 / 8 GB | — |
| Base relacional, réplica síncrona | 0,6 / 1 GB | 1,5 / 3 GB | — |
| MongoDB, primário | 1,05 / 1877 MiB | — | 2,2 / 6 GB |
| MongoDB, 2 secundários | 2 × 1,05 / 2 × 1877 MiB | — | 2 × 1,4 / 2 × 2560 MiB |
| Redis, primário e réplica | 0,25 / 1 GB e 0,2 / 512 MiB | — | — |
| *Workers* | 1,2 / 2 GB (4 instâncias) | 1,0 / 1 GB (instância 1) | 1,0 / 1 GB (instância 1) |
| **Soma** | **6,0 vCPU / 12 GB** | **6,0 vCPU / 12 GB** | **6,0 vCPU / 12 GB** |

Fontes: `deploy/compose.h.yml`, `deploy/compose.vpg.yml` (primário 3,5 / 8 GB, réplica 1,5 / 3 GB, *workers* 1,0 / 1024 MiB), `deploy/compose.vmg.yml` (primário 2,2 / 6 GB, secundários 1,4 / 2560 MiB, *workers* 1,0 / 1024 MiB). Na H, os *workers* são 0,45 / 1024 MiB (instância 1) e 3 × 0,25 / 336 MiB (instâncias 2 a 4); a soma são os 6,0 vCPU e cerca de 12 GB, dentro do orçamento. A repartição de CPU da H e da V-MG difere da inicial (Q9a, 44a, 50a) e foi fixada no ensaio formativo (decisão F6-Q9, regra 58a): V-PG não mudou; a H e a V-MG, ver `docs/decisions.md`. A memória não mudou. Nas monolíticas a base relacional ou documental recebe tudo o que na H vai para o outro motor e para o Redis, e as instâncias 2 a 4 de projeção não existem (Q1).

A quota de períodos estrangulados não se compara entre repouso e carga (decisão F6-IDLE). Em tempo absoluto, a contenção em carga é real nos nós MongoDB, mais na H do que na V-MG; na réplica PostgreSQL da H é ruído (`results/raw/idle/`).

## 2. Regra de dimensionamento

Uma só regra por motor, aplicada igual em todas as variantes, para que nenhuma tenha vantagem por afinação diferente.

**PostgreSQL:** `shared_buffers` a 25 % da memória do contentor e `effective_cache_size` a 75 %.

| Instância | Contentor | `shared_buffers` | `effective_cache_size` |
|---|---|---|---|
| H, primário | 2 GB | 512 MB | 1536 MB |
| H, réplica | 1 GB | 256 MB | 768 MB |
| V-PG, primário | 8 GB | 2 GB | 6 GB |
| V-PG, réplica | 3 GB | 768 MB | 2304 MB |

Ficheiros: `deploy/postgres/conf/postgresql.{primary,replica}.conf` (H) e `deploy/postgres/vpg/postgresql.{primary,replica}.conf` (V-PG, F6-VPG). Iguais nas duas: `work_mem` 8 MB, `maintenance_work_mem` 128 MB, `fsync`, `full_page_writes`, `synchronous_commit = on`, TLS 1.2 ou superior, `pg_stat_statements`. A diferença entre os ficheiros da H e da V-PG é só `max_connections` e estes dois tamanhos (`diff` dos ficheiros).

**MongoDB:** *cache* do WiredTiger explícita, a cerca de 40 % do contentor.

| Nó | Contentor | `cacheSizeGB` | Razão |
|---|---|---|---|
| H, cada nó | 1877 MiB | 0,7 | 37 % (F1-MONGO) |
| V-MG, primário | 6 GB | 2,4 | 40 % (50a) |
| V-MG, secundário | 2560 MiB | 1,0 | 40 % (50a) |

Ficheiros: `deploy/mongo/mongod.conf` (H), `deploy/mongo/vmg/mongod.{primary,secondary}.conf` (V-MG). A H fica ligeiramente abaixo dos 40 % (37 %) porque 0,7 GB foi fixado no F1 antes desta regra; a diferença é de 3 pontos percentuais e declara-se. O valor é explícito para ser reproduzível, e não para contrariar o predefinido do motor; não se afirma aqui qual é esse predefinido.

Os restantes parâmetros de segurança do `mongod` (`requireTLS`, TLS 1.2 ou superior, `keyFile`, `authorization: enabled`, conjunto `rs0`) são iguais nos ficheiros da H e da V-MG.

**Ligações do PostgreSQL.** `max_connections` é 100 na H e 200 na V-PG. A V-PG tem a API e o *worker* a fazer todo o trabalho no PostgreSQL, e a configuração não fixa o tamanho do *pool* do Npgsql (`grep` sem resultados em `src/` e `deploy/`), por isso aplica-se o predefinido do Npgsql, que não se afirma aqui de memória. **A escolha de 200 não está confirmada por medição.** Ficou por medir no passo 8: ler `pg_stat_activity` num E3 completo e a 340/s antes da `eval-v1` (decisão F6-READS) e ajustar se necessário, com registo.

## 3. Durabilidade: o que as três garantem

Igual em todas: `202` só depois de o armazenamento confirmar (`mongodb.md`, 48a).

| Aspeto | H | V-PG | V-MG |
|---|---|---|---|
| Evento | MongoDB `majority`, `j: true` | PostgreSQL `synchronous_commit = on` com réplica síncrona | MongoDB `majority`, `j: true`, em transação |
| Estado de disponibilidade | Redis, depois do evento (assíncrono) | mesma instrução do evento | mesma transação do evento |
| Sessões, pagamentos | PostgreSQL com réplica síncrona | idem | transações multidocumento, instantâneo, prazo de 5 s, `_rev` (stale-version) |
| *Commit* não confirmado num comando | sucesso de durabilidade incerta | idem | erro 500 em ProblemDetails (51a, mais estrita) |

A V-MG é mais estrita num ponto, por decisão (51a); o I3 e o I1 registam a diferença.

## 4. Índices

### 4.1 PostgreSQL (H e V-PG)

A V-PG usa os esquemas `core` e `analytics` da H (migrações de `Persistence/Migrations`) e acrescenta o esquema `ingest` (contexto e migrações próprias, 46a). Todos os índices abaixo existem na V-PG; os de `ingest` só nela.

| Índice | Tabela | Para quê | Onde |
|---|---|---|---|
| `ix_parks_location` (GiST) | `core.parks` | pesquisa por raio (PostGIS) | `20261201132839_Initial.cs:404` |
| `ix_parks_zone_id`, `ix_parks_operator_id` | `core.parks` | disponibilidade por zona e por operador | `Initial.cs:316-322` |
| `uq_slots_park_code` (único) | `core.slots` | regra de domínio e contagem de lugares por parque | `Initial.cs:383` |
| `uq_sensors_active_slot` (único, parcial) | `core.sensors` | um sensor ativo por lugar | `Initial.cs:347` |
| `uq_sessions_open_slot`, `uq_sessions_open_vehicle` (únicos, parciais) | `core.sessions` | uma sessão aberta por lugar e por viatura | `Initial.cs:367-375` |
| `uq_payments_session` (único) | `core.payments` | um pagamento por sessão | `Initial.cs:340` |
| `ix_sessions_user_id`, `ix_sessions_tariff_id`, `ix_vehicles_user_id`, `ix_vehicles_plate_index`, `ix_payment_methods_user_id`, `ix_payments_payment_method_id` | `core.*` | chaves estrangeiras e procura por matrícula | `Initial.cs`, `AddPersonalData.cs:42` |
| `ix_entries_entity_type_entity_id` | auditoria | leitura da auditoria | `Initial.cs:303` |
| chaves primárias dos resumos `analytics.occupancy_*`, `revenue_*` | `analytics.*` | relatórios por período (a chave começa em `period_start`) | `AddOccupancySummaries.cs`, `AddRevenueSummaries.cs` |
| `ix_occupancy_hour_slot`, `ix_occupancy_day_slot` | `analytics.occupancy_*` | o agregador lê os períodos dos lugares tocados | `AddOccupancySummaries.cs:45-46` |
| `ix_occupancy_events_slot_occurred` (`slot_id`, `occurred_at DESC`) | `ingest.occupancy_events` | último evento de um lugar, reconstrução, arquivo | `OccupancyEventRowConfiguration.cs:18` |
| `ix_occupancy_events_received` | idem | marca de água da agregação | `:19` |
| `ix_occupancy_events_park_occurred` | idem | relatórios por parque | `:20` |
| `ix_rejected_events_expire` | `ingest.rejected_events` | apagar rejeitados após 30 dias | `RejectedEventRowConfiguration.cs:15` |
| chave primária `slot_id` | `ingest.slot_state` | estado de cada lugar | `SlotStateRowConfiguration.cs:13` |
| chave primária `event_id` | `ingest.occupancy_events` | idempotência (`eventId`) | `OccupancyEventRowConfiguration.cs:14` |

O `ix_outbox_unpublished` (`Initial.cs:309`) é da H: a V-PG não escreve outbox (Q1, `MonolithicOutbox.cs`), por isso o índice existe no esquema partilhado sem uso.

### 4.2 MongoDB (H e V-MG)

Os índices dos eventos são criados pelo inicializador da H (`MongoIndexInitializer.cs:23-43`), partilhado com a V-MG, porque ambas usam a coleção `occupancy_events` com o mesmo `_id = eventId`. Os das coleções próprias da V-MG, pelo `MonolithicSchema.cs:49-96`, de forma idempotente e no código (`mongodb.md`).

| Índice | Coleção | Para quê | Onde |
|---|---|---|---|
| `ix_park_occurred`, `ix_slot_occurred_desc`, `ix_received` | `occupancy_events` | relatórios por parque; reconstrução e arquivo; marca de água | `MongoIndexInitializer.cs:23-25` |
| `ix_pending_received` (parcial, `pending: true`) | `occupancy_events` | republicador (só H) | `:26-32` |
| `ttl_expire_at` | `occupancy_events`, `rejected_events` | expiração após arquivo verificado | `:43` |
| `ix_parks_location` (`2dsphere`) | `parks` | `$geoNear` esférico | `MonolithicSchema.cs:50` |
| `ix_parks_zone`, `ix_parks_operator` | `parks` | disponibilidade por zona e por operador | `:51-52` |
| `uq_slots_park_code` (único) | `slots` | regra de domínio e contagem por parque | `:54` |
| `uq_sensors_active_slot` (único, parcial `Active`), `ix_sensors_slot` | `sensors` | um sensor ativo por lugar; sensores de um lugar | `:56-62` |
| `ix_tariffs_zone_from` | `tariffs` | tarifário vigente de uma zona | `:64` |
| `uq_sessions_open_slot`, `uq_sessions_open_vehicle` (únicos, parciais `Open`) | `sessions` | uma sessão aberta por lugar e por viatura | `:66-77` |
| `uq_payments_session` (único) | `payments` | um pagamento por sessão | `:79` |
| `ix_vehicles_user`, `ix_vehicles_plate_index` | `vehicles` | viaturas de um utilizador; procura por matrícula | `:81-82` |
| `ix_period`, `ix_slot_period` | `occupancy_{hour,day,week,month}` | relatórios por período; leitura por lugares do agregador (só `hour` e `day`, 54a) | `:83-92` |
| `ix_period` | `revenue_{hour,day,week,month}` | relatórios por período | `:92` |
| `ix_audit_entity` | `audit_entries` | leitura da auditoria | `:96` |
| `_id` | `slot_state` | estado de cada lugar | implícito |

As chaves únicas e parciais das duas variantes dão as mesmas chaves de restrição (`ConstraintKeys`), por isso o resultado de uma violação é o mesmo.

## 5. Consulta quente, índice e prova

«Prova» é o teste que verifica o plano. Onde não há, diz-se.

| Consulta | V-PG | V-MG | Prova |
|---|---|---|---|
| **Disponibilidade por parque** (contada em cada leitura, 42a e 49a) | `core.slots` por `uq_slots_park_code` (primeira coluna `park_id`), junção a `ingest.slot_state` pela chave primária | `slots` por `uq_slots_park_code`, `$lookup` a `slot_state` por `_id` | **Nenhuma** nas duas. Mede-se no passo 8 |
| Disponibilidade por zona e por operador | `ix_parks_zone_id` ou `ix_parks_operator_id`, depois a de cima | `ix_parks_zone` ou `ix_parks_operator`, depois a de cima | V-MG: `Find_HotQuery_UsesItsIndex` (parques por zona e por operador). V-PG: nenhuma |
| Pesquisa por raio | `ix_parks_location` (GiST) | `ix_parks_location` (`2dsphere`) | V-MG: `GeoNear_Parks_UsesThe2dsphereIndex`. V-PG: nenhuma |
| Sessão aberta por lugar e por viatura | os dois parciais únicos | os dois parciais únicos | V-MG: `Find_PartialUniqueIndexes_ServeTheQueriesThatStateTheirFilter`. V-PG: nenhuma |
| Sensores, tarifário, viaturas, auditoria | índices acima | índices acima | V-MG: `Find_HotQuery_UsesItsIndex` (um caso por índice). V-PG: nenhuma |
| Relatórios e agregador por período | chaves e `ix_occupancy_*_slot` | `ix_period`, `ix_slot_period` | V-MG: `Find_HotQuery_UsesItsIndex` (`occupancy_hour`). V-PG: nenhuma |
| Último evento do lugar, marca de água, republicador | índices de `ingest` | índices de `occupancy_events` | Mongo: `StaleQuery_Plan_IsAnIndexScanOfPendingReceivedWithoutSort` (só H) e `MongoOccupancyHistoryTests`. V-PG: nenhuma |

Duas lacunas, ditas sem eufemismo:

1. **Não há teste de plano em PostgreSQL, em nenhuma variante** (procurei `EXPLAIN` nos testes: só há planos de MongoDB). A regra `mongodb.md` exige-o só para o MongoDB. Nenhuma consulta quente da V-PG tem prova de que usa o índice indicado acima; a coluna «V-PG» da tabela descreve o desenho, não um plano observado. Fechar a lacuna é trabalho de código (testes que corram `EXPLAIN` sobre as consultas reais), a decidir à parte.
2. **A disponibilidade por parque não tem prova em nenhuma das duas.** Percorre todos os lugares ativos do parque (custo proporcional ao número de lugares do parque, sem contadores e sem *cache*, por regra). O índice serve a seleção por parque, mas o custo cresce com o parque e é isso que o passo 8 e a F7 medem.

## 6. Diferenças declaradas que afetam a comparação

- **Onde corre a projeção (Q9b).** Na H, o estado é aplicado por projetores nos *workers* (até 1,2 vCPU no total, F6-Q9); nas monolíticas é aplicado na transação do evento, dentro da API, com os mesmos 2 vCPU. O tempo «recebido até visível» fica quase nulo nas monolíticas (secção 10 da especificação) e G2 não se aplica.
- **Ordem e idempotência.** As regras do *script* Lua da H (estado só avança com `occurredAt` mais recente; desempate pelo `eventId`; contadores só mudam com o estado) aplicam-se igual nas duas monolíticas, no SQL e na transação.
- **`json` e não `jsonb` (47a).** Na V-PG `metadata` e os erros dos rejeitados guardam-se em `json`, porque `jsonb` recusava um `\u0000` que a H aceita.
- **Precisão dos instantes.** Milissegundos na V-MG, microssegundos no PostgreSQL.
- **Raio da pesquisa.** O `$geoNear` esférico difere cerca de 0,1 % da esfera do PostGIS.
- **Arquivo e expiração.** A H marca o evento para o TTL; a V-PG apaga-o depois de verificar o arquivo (45a). A regra de seleção é a mesma.
- **Índices herdados.** Na V-MG, `ix_pending_received` vem da H por partilharem o inicializador; o armazenamento de eventos da V-MG não escreve `pending` (Q1), pelo que o índice parcial não recebe entradas. Na V-PG, `ix_occupancy_events_park_occurred` custa uma escrita por evento e não tem consulta quente com prova.
- **Paridade dos índices dos resumos (54a).** O agregador da V-MG só lê por lugar os níveis `hour` (para o dia) e `day` (para a semana e o mês) (`MongoOccupancySummaryStore.cs:45-47`). A V-MG criava `ix_slot_period` também em `week` e `month`, escrita sem leitura; deixou de o criar (`MonolithicSchema.cs:83-92`), como a V-PG, que só o tem em `hour` e `day`. Teste: `Schema_OccupancySummaries_HaveASlotIndexOnlyWhereTheRollUpReadsBySlot`. Um volume da V-MG criado antes desta alteração conserva os dois índices; nenhum conjunto de dados da V-MG foi ainda construído (passo 8).

## 7. O que está por fazer antes de `eval-v1`

- Repartição de CPU fixada (passo 8, Q9; secção 1). Falta confirmar na carga completa a contenção de CPU nos nós MongoDB da H (ver F6-Q9 e F6-IDLE).
- Confirmar `max_connections` e o tamanho dos *pools* com `pg_stat_activity`.
- Decidir se se acrescentam testes de plano em PostgreSQL (secção 5, lacuna 1).
- Este documento não se altera depois de `eval-v1` sem registar a razão e repetir as execuções afetadas (`CLAUDE.md`).
