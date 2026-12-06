# Spec 001: Protótipo da arquitetura híbrida de persistência

**Estado:** Approved (30/11/2026). Q1, Q4 a Q7, Q9a, Q18 e Q19 continuam provisórias até o orientador responder (secção 15).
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
  Parking.Infrastructure.PersonalData/ cifragem dos dados pessoais e índice da matrícula, para a API e a ferramenta de semente
  Parking.Telemetry/               registo do OpenTelemetry (rastreio e métricas), partilhado pela API e pelos workers
  Parking.Api/                     endpoints, ingestão, autenticação
  Parking.Workers/                 publicador, projetores, republicador, agregação, ciclo de vida
tools/Parking.Simulator/           gerador determinístico e resultado de referência
tools/Parking.Migrator/            aplica as migrações como dono do esquema (serviço de execução única do compose)
tools/Parking.Seeder/              cria o catálogo e carrega o histórico dos conjuntos de dados (serviço a pedido do compose)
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

Dependências: `Domain` não referencia nada; `Application` referencia `Domain`; as infraestruturas referenciam `Application` e `Domain`; das aplicações, só `Api` e `Workers` referenciam as infraestruturas dos motores (nas ferramentas, a de migração usa a do PostgreSQL e a de semente as do PostgreSQL e do MongoDB) e `Telemetry` (que só referencia `Application`, pelos nomes das fontes de rastreio); `Infrastructure.PersonalData` é referenciada pela `Api` e, nas ferramentas, pela de semente (F5-H).

Seleção da variante: `Persistence:Variant` = `H` | `VPG` | `VMG`.

## 5. Modelo do domínio

| Entidade | Atributos principais | Regras |
|---|---|---|
| Park | id, nome, localização, capacidade, tipo, operatorId, zoneId | capacidade > 0 |
| ParkingSlot | id, parkId, código, tipo de viatura | código único por parque |
| Sensor | id, slotId, modelo, firmware, estado | no máximo um sensor ativo por lugar |
| Tariff | id, zoneId, validFrom, validTo, preços | versão imutável; sem sobreposição por zona |
| User | id, nome, email, função | dados pessoais cifrados na aplicação |
| Vehicle | id, userId, matrícula, tipo | matrícula cifrada (Data Protection API); índice de pesquisa em HMAC-SHA256 da matrícula normalizada, com chave fora da base de dados e do repositório (Q16) |
| PaymentMethod | id, userId, tipo, token fictício | nunca guardar dados de cartão |
| ParkingSession | id, slotId, vehicleId, userId, tariffId, parkId, zoneId, vehicleType (do lugar), startedAt, plannedEndAt, endedAt, amount, status, versão | `Open` → `Closed` → `Paid`; uma sessão aberta por lugar e por viatura; parque, zona e tipo fixados na abertura (F4-D4, F4-D11) |
| Payment | id, sessionId, paymentMethodId, amount, paidAt | `sessionId` único |
| OccupancyEvent | eventId, sensorId, slotId, parkId, type, occurredAt, receivedAt, sensorType, metadata | imutável; `metadata` extensível |

Convenções: identificadores com `Guid.CreateVersion7()`, instantes em UTC obtidos de `TimeProvider`, montantes em `decimal` (EUR).

Dados pessoais existem só em `core.users` e `core.vehicles`, cifrados. A auditoria, o outbox e os *streams* guardam apenas identificadores (`userId`, `vehicleId`) e valores não pessoais (Q15).

## 6. Modelos de persistência (variante H)

### 6.1 PostgreSQL

- Esquemas: `core` (configuração, utilizadores, sessões, pagamentos), `messaging` (outbox e inbox), `audit`, `analytics`.
- `messaging.outbox(id, type, payload jsonb, occurred_at, published_at, attempts)`, escrita na transação da alteração de negócio.
- `messaging.inbox(consumer, message_id)` com chave composta, para consumidores idempotentes; `stream_ms` guarda o instante da entrada mais recente do *stream* de que a mensagem foi registada (retenção, F4-LIFE).
- `audit.entries` só por acréscimo: um *trigger* rejeita `UPDATE` e `DELETE`, e a função da aplicação não tem essas permissões.
- `analytics.occupancy_{hour,day,week,month}` e `analytics.revenue_{hour,day,week,month}`, por lugar, parque, zona e tipo de viatura.
  - Ocupação (Q12): segundos-lugar ocupados, segundos-lugar disponíveis, taxa (ocupados / disponíveis) e número de transições. Os níveis superiores somam os inferiores.
  - Limites de dia, semana (ISO 8601, começa à segunda) e mês em UTC (Q13).
  - Uma linha por intervalo, lugar, parque, zona e tipo de viatura (na hora, uma por lugar); a taxa é uma coluna gerada e a de um grupo é a razão das somas (F4-D5, F4-3). A receita conta no instante do pagamento (F4-D3).
  - `analytics.aggregation_state`: intervalo já calculado, marca por `receivedAt` e limite arquivado (F4-D1).
  - `analytics.archive_batches`: manifesto de cada lote arquivado (estado `Exported`, `Verified`, `Marked` ou `Failed`, ficheiro, contagem, SHA-256 do conteúdo e limite).
- Concorrência otimista com a coluna `xmin` como *token*; em `core.users`, o apagamento e o registo de viatura escrevem sempre na linha, para entrarem em conflito entre si (F4-ERASE).
- Índice único parcial para sessões abertas, por lugar e por viatura.
- Dados pessoais (F4-SEC), colunas opcionais: `core.users.encrypted_name` e `encrypted_email`; `core.vehicles.encrypted_plate` e `plate_index` (HMAC-SHA256, indexado). A cifragem é feita pela aplicação antes de gravar, igual nas três variantes.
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

- `sensorType` é texto livre e `metadata` não tem esquema: um novo tipo de sensor não exige migração, índice nem reinício (I1), e os eventos antigos, sem estes campos, continuam legíveis (I2). O que a sonda e o I1 contam como indisponibilidade está em F4-I1.
- Índices: `{parkId, occurredAt}`, `{slotId, occurredAt desc}`, `{receivedAt}`, parcial `{pending, receivedAt}` com filtro `pending: true`, TTL em `expireAt`.
- Coleção `rejected_events` para mensagens inválidas (A4), com TTL de 30 dias pelo relógio real (F3-D8).
- Conjunto replicado de três nós, escrita com `w: majority` e `j: true`, leituras no primário.

### 6.3 Redis

| Chave | Tipo | Conteúdo |
|---|---|---|
| `slot:{slotId}` | hash | evento: `state`, `occurredAt` (ms), `eventId`; configuração: `parkId`, `vehicleType`, `active`, `configVersion`; contribuição somada aos contadores: `cPark`, `cZone`, `cType` (F3-LUA) |
| `free:park:{parkId}` | hash | lugares livres por tipo de viatura |
| `free:zone:{zoneId}` | hash | lugares livres por tipo de viatura |
| `park:{parkId}` | hash | `name`, `zoneId`, `operatorId`, `capacity`, `type`, `latitude`, `longitude`, `version`; a zona efetiva dos lugares lê-se daqui (F3-D6) |
| `slots:park:{parkId}` | set | lugares do parque, para aplicar a mudança de zona (F3-D6) |
| `parks:operator:{operatorId}` | set | parques do operador, para `?operatorId` (F3-LUA) |
| `geo:parks` | geo | posição dos parques |
| `occupancy.changed` | canal pub/sub | `parkId` de cada parque cujos contadores mudaram; sem ordem garantida (F3-LUA) |
| `stream:occupancy` | stream | eventos de sensores a projetar |
| `stream:domain` | stream | eventos publicados pelo outbox |
| `state:ready` | string | marca de estado reconstruído |
| `state:rebuild` | string | *token* da reconstrução em curso (F4-REBUILD) |

`appendfsync always`, primário com réplica, instância sem *cluster*. Os *streams* têm comprimento máximo aproximado, configurável.

Alterações de configuração de um lugar (criar, desativar, mudar o tipo de viatura ou o parque) aplicam-se com um segundo *script* Lua atómico (Q14). O *script* retira o lugar dos contadores antigos com o estado atual, grava os novos atributos em `slot:{id}` com a versão da entidade (ignora versões mais antigas) e volta a somá-lo aos contadores novos.

## 7. Fluxos

### 7.1 Ingestão (decisão: MongoDB primeiro)

1. A API valida os campos mínimos. Se falhar, grava em `rejected_events` e devolve 400.
   - Enriquece o evento com `parkId` e `zoneId` a partir de um mapa de configuração em memória (lugar → parque, zona; sensor ativo → lugar), carregado do PostgreSQL e atualizado quando a configuração muda (Q11). Não depende do Redis.
   - Um `slotId` desconhecido, ou um sensor que não está ativo nesse lugar, vai para `rejected_events` e recebe 400 com um `code` próprio.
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

Garantia: um evento com resposta `202` está confirmado na maioria dos nós do MongoDB. A entrega à projeção é «pelo menos uma vez». Limitação (F3-D4, junto da Q18): a escrita do *script* no primário do Redis pode perder-se numa promoção da réplica depois de `pending` limpo. Os casos de falha entre os passos estão em `docs/decisions.md` (F3-PLAN).

Carga direta do histórico (F5-PLAN, F5-H-IMP): fora da API, a ferramenta de semente grava os eventos em lote no registo de eventos, como ficam depois de projetados (`receivedAt` igual a `occurredAt`, sem `pending` nem `expireAt`), com os *workers* parados. A carga recusa se a agregação já tiver corrido; o estado de disponibilidade e os agregados calculam-se depois.

### 7.2 Comandos e outbox

1. O comando altera as entidades, escreve a entrada de auditoria e, através de `IOutbox`, a mensagem no outbox numa só transação.
2. O publicador lê com `FOR UPDATE SKIP LOCKED`, publica em `stream:domain` e marca `published_at`.
3. Os projetores aplicam a configuração no Redis (versão por entidade) e a receita nas tabelas analíticas. Ambos registam no inbox.
4. Um reconciliador periódico volta a publicar, em lotes limitados, as mensagens publicadas há mais de N segundos (configurável) sem registo no inbox de algum consumidor (Q10). Cobre a perda do Redis, o corte por `MAXLEN` e a promoção de uma réplica atrasada. O conjunto de consumidores fica definido explicitamente. O outbox só se limpa quando todos os consumidores registaram a mensagem.

### 7.3 Reconstrução do estado (H1)

Um serviço em `workers-1` verifica `state:ready` a cada segundo, também no arranque a frio. Se não existir, a disponibilidade responde 503 e o serviço (F4-REBUILD): grava um *token* em `state:rebuild`; cria os grupos de consumidores; carrega parques e lugares do PostgreSQL com a versão da entidade; aplica os eventos do último instante de cada lugar a partir do MongoDB com o mesmo *script* Lua; corre o reconciliador do outbox (Q10) com idade zero; e define `state:ready` só se o *token* ainda existir. Um lugar sem eventos fica livre. Os projetores continuam a consumir, porque o resultado não depende da ordem. Alvo: menos de 60 s para 5 000 lugares.

### 7.4 Agregação e ciclo de vida

- A agregação recalcula os intervalos afetados por eventos recebidos desde a última marca (por `receivedAt`, com sobreposição). Recalcular o mesmo intervalo dá o mesmo resultado.
- A ocupação de um intervalo usa o último estado anterior ao seu início.
- Eventos com mais de 90 dias, segundo o `TimeProvider`, já agregados e sem `pending`: exportar para ficheiros NDJSON comprimidos, verificar contagem e *hash*, e só então definir `expireAt`.
- Relógio simulado (7.1.3 do v43; F5-H): a API e os *workers* usam o relógio do sistema deslocado por `Clock:Offset`, igual em todos os contentores, para um histórico restaurado continuar a partir da sua data. Temporizadores, *tokens*, o TTL de `rejected_events` e o `expireAt` ficam no relógio real. Cada conjunto de dados é construído com o relógio posto no fim da sua janela e, ao repor uma cópia, o relógio arranca num instante fixo do conjunto, igual em todas as variantes e repetições (F5-H-CLK). As cópias guardam todos os volumes e confirmam-se no restauro por um resumo do conteúdo de cada motor (F5-H-SNAP).
- `expireAt` usa o relógio real do sistema, porque o TTL do MongoDB não conhece o relógio simulado.
- `Lifecycle:Enabled` liga ou desliga as políticas (J1), incluindo a retenção do inbox.
- Um só serviço corre a agregação e depois o ciclo de vida, que nunca se sobrepõem. Antes de qualquer `expireAt`, o limite arquivado avança até à hora de há 90 dias, nunca além do já agregado; as horas anteriores não voltam a ser calculadas (F4-D1).
- Nunca se arquivam os eventos do último instante de cada lugar anterior ao limite (F4-D2).
- Cada lote fica num manifesto (`analytics.archive_batches`) e num ficheiro novo, em NDJSON de *Extended JSON* canónico comprimido com gzip. Só recebem `expireAt` os `_id` lidos do ficheiro verificado (F4-LIFE).
- Retenção do inbox: uma mensagem sai quando já não está no outbox e todas as entradas de `stream:domain` de que foi registada são anteriores, com margem (1 dia), à mais antiga ainda no *stream*. Nunca por idade (F4-LIFE).
- Limitações: o diretório do arquivo não é sincronizado para disco depois de renomear o ficheiro; depois do TTL o ficheiro é a única cópia; um evento cuja escrita demore a confirmar mais do que a sobreposição pode escapar à agregação.

## 8. API

Prefixo `/api/v1`. Erros em *ProblemDetails* com `code` estável.

| Método e rota | Função | Requisito | Respostas |
|---|---|---|---|
| `POST /occupancy-events` | Sensor | RF-01 | 202, 200 (duplicado), 400, 503 |
| `POST /sessions` | Driver | RF-02 | 201, 400, 404, 409 |
| `POST /sessions/{id}/extend` | Driver | RF-02 | 200, 400, 404, 409 |
| `POST /sessions/{id}/close` (pagamento opcional) | Driver | RF-02 | 200, 400, 404, 409 |
| `POST /sessions/{id}/payment` | Driver | RF-02 | 200, 400, 404, 409 |
| `GET /sessions/{id}` | Driver | RF-02 | 200, 404 |
| `GET /availability?parkId&zoneId&operatorId&vehicleType` | Driver | RF-03 | 200, 400, 503 |
| `GET /parks/nearby?lat&lon&radiusM&sort=distance|availability` | Driver | RF-04 | 200, 400, 503 |
| `GET /reports/occupancy?from&to&granularity&groupBy&format=json\|csv` | MunicipalManager | RF-05 | 200, 400 |
| `GET /reports/revenue?…` | MunicipalManager | RF-05 | 200, 400 |
| `GET, POST, PUT /parks`, `/slots`, `/sensors`, `/tariffs` | ParkOperator | RF-06 | 200, 201, 400, 404, 409 |
| `DELETE /users/{id}/personal-data` | Admin | RNF-06 | 204, 404, 409 |
| `GET /health/live`, `/health/ready` | anónimo | operação | 200, 503 |

Evento de ocupação:

```json
{ "eventId": "uuid", "sensorId": "uuid", "slotId": "uuid",
  "type": "occupied", "occurredAt": "2027-01-04T09:15:00Z",
  "sensorType": "multi-v2", "metadata": { "co2Ppm": 520 } }
```

Obrigatórios: `eventId`, `sensorId`, `slotId`, `type`, `occurredAt`. `metadata` é um objeto JSON com qualquer campo, exceto nomes começados por `$`, repetidos ou com carácter nulo, e números fora de inteiro de 64 bits ou `double` finito (F4-META). Um `sensorType` ou um campo novo não exige alteração ao sistema.

Códigos de erro mínimos: `validation-failed`, `not-found`, `sessions.slot-already-occupied`, `sessions.invalid-state`, `stale-version`, `tariffs.overlap`, `availability.rebuilding`.

Códigos acrescentados na F2 (registados em `docs/decisions.md`, F2-CODES-OK): `sessions.vehicle-already-parked`, `sessions.no-tariff`, `sessions.invalid-extension`, `sessions.slot-inactive`, `slots.duplicate-code`, `sensors.slot-has-active-sensor` e `tariffs.invalid-validity`. Um corpo ou parâmetro inválido responde `400 validation-failed` em todas as rotas, incluindo as de sessões.

Códigos da ingestão (F3-D1): `400 ingestion.unknown-slot`, `400 ingestion.sensor-not-active` e `503 ingestion.unavailable`; por isso `POST /occupancy-events` também responde 503.

Disponibilidade (F3-AVAIL): `GET /availability` exige exatamente um de `parkId`, `zoneId` e `operatorId` (400 `validation-failed` noutro caso); `vehicleType` filtra. A resposta traz `free` por tipo de viatura, `total` e, para um operador, a repartição `parks`. Um identificador sem lugares tem zero lugares livres. `503 availability.rebuilding` enquanto `state:ready` não existir (secção 7.3).

Pesquisa por raio (F4-NEARBY): `lat` e `lon` obrigatórios, `radiusM` entre 1 e 10 000 m, sem limite de resultados; `sort` é `distance` (omissão) ou `availability` (total de lugares livres, do maior para o menor, depois a distância); o `parkId` desempata. A resposta traz `parks`, cada um com `parkId`, `name`, `distanceM` (metros inteiros), `free` por tipo de viatura e `total`; os parques sem lugares livres aparecem. `503 availability.rebuilding` sem `state:ready`. As distâncias podem diferir até cerca de 0,5 % entre variantes (esfera e *geohash* no Redis, esferoide no PostGIS).

Latitude (F4-LAT): `POST` e `PUT /parks` e a pesquisa por raio aceitam só ±85,05112878, o limite do Redis GEO.

Apagamento (F4-SEC): `DELETE /users/{id}/personal-data` remove nome, email, matrículas e índices e responde 204; 404 para um utilizador que não existe; 409 `stale-version` quando outro comando alterou o mesmo utilizador entretanto, e o pedido repete-se; repetir responde 204 e fica auditado. Um veículo registado depois do apagamento é aceite (F4-ERASE). Utilizador, viaturas, sessões, pagamentos e o *token* fictício ficam; uma sessão aberta não o impede. Não há rotas para registar condutores ou viaturas. A API precisa de `PersonalData:KeyDirectory`, `Certificate`, `CertificateKey` e `PlateIndexKey` (pelo menos 32 bytes) para arrancar.

Relatórios (F4-REPORT): `from` e `to` em UTC, intervalo `[from, to)`, ambos no início de um período da `granularity` (`hour`, `day`, `week`, `month`); `groupBy` obrigatório (`slot`, `park`, `zone`, `vehicleType`); `format` `json` (por omissão) ou `csv`; acima de 200 000 linhas, `400 validation-failed`. A ocupação traz `computedUntil`; a taxa de um grupo é a razão das somas, arredondada a 6 casas decimais, com o meio para longe do zero (F5-5).

Autenticação: JWT de um emissor de teste local. Funções: `Sensor`, `Driver`, `ParkOperator`, `MunicipalManager`, `Admin`.

## 9. Regras de negócio

- A tarifa de uma sessão fica fixada na abertura (B4).
- Cálculo (Q3):
  - `preço por hora × minutos / 60`, com os minutos arredondados para cima;
  - valor mínimo e máximo por cada período de 24 h iniciado desde `startedAt`;
  - arredondamento final a 2 casas com `MidpointRounding.ToEven`;
  - tempo real (`startedAt` a `endedAt`); `plannedEndAt` é indicativo e o excesso cobra-se à tarifa normal.
- Fecho com pagamento: cálculo, pagamento, estados `Closed` e `Paid`, auditoria e outbox numa só transação (B2). O pagamento é opcional no fecho; sem ele, a sessão fica `Closed` e paga-se em `/payment` (Q2).
- Fechos concorrentes: um sucesso, os restantes 409 (B3). O cliente não envia versão. Quem perde no *token* de concorrência recebe `stale-version`; quem encontra a sessão fechada recebe `sessions.invalid-state` (Q17).
- Abrir uma sessão não altera o estado do sensor: a disponibilidade resulta só dos eventos.
- Apagamento de dados pessoais: pseudonimizar utilizador e viaturas e manter os registos financeiros. Os eventos de ocupação não têm dados pessoais.

## 10. Variantes de comparação

| Aspeto | H | V-PG | V-MG |
|---|---|---|---|
| Eventos | MongoDB | tabela com JSONB | coleção |
| Estado | Redis | tabela | coleção |
| Sessões e pagamentos | PostgreSQL | PostgreSQL | transações multidocumento |
| Projeção | assíncrona (stream) | na transação do evento (Q1) | na transação do evento (Q1) |
| Outbox | PostgreSQL, publicado em Redis Streams | `IOutbox` projeta na transação do comando (Q1) | `IOutbox` projeta na transação do comando (Q1) |
| Geografia | Redis GEO | PostGIS | índice 2dsphere |
| Analítica | tabelas de resumo | tabelas de resumo | coleções de resumo |

As três variantes usam a mesma API, o mesmo `Domain`, os mesmos contratos e os mesmos testes funcionais. V-PG e V-MG recebem índices e configuração adequados, documentados em `docs/baselines.md` (validade da comparação).

Nas monolíticas não há barramento, projetores nem outbox persistido: a implementação de `IOutbox` aplica a auditoria e a receita na transação do comando, e as interfaces da `Application` são as mesmas (Q1). O tempo «recebido até visível» fica quase nulo nestas variantes, o que se declara na comparação. G2 não se aplica.

## 11. Requisitos não funcionais e ambiente

| ID | Critério |
|---|---|
| RNF-01 | P95: disponibilidade < 200 ms; evento recebido até visível < 1 s; escrita de sessão < 2 s |
| RNF-02 | eficiência de escalonamento ≥ 0,8 com 2 e 4 consumidores |
| RNF-03 | RTO < 60 s; zero eventos e transações confirmados perdidos. Avaliado só para a perda do Redis (H1) e a paragem de componentes assíncronos (G2); a falha dos primários PostgreSQL e MongoDB fica fora e é uma limitação declarada (Q18) |
| RNF-04 | campos novos sem migração síncrona e com 0 s de indisponibilidade |
| RNF-05 | armazenamento total ≥ 10 % inferior e CPU por milhão de eventos ≥ 5 % inferior, agregados exatos |
| RNF-06 | cifragem em trânsito e em repouso, RBAC, auditoria só por acréscimo. Em repouso: BitLocker no disco do anfitrião e cifragem na aplicação dos dados pessoais; os motores não cifram de forma nativa, o que se declara como limitação (Q7) |

Ambiente: Windows 11 Pro, Docker Desktop (VM limitada a 18 GB), Ryzen 5 3600X, 24 GB, docker compose. Variante: 6 vCPU e 12 GB. API: 2 vCPU e 2 GB. Gerador de carga: 2 vCPU e 2 GB.

Repartição inicial em H (Q9a): PostgreSQL 1,5 vCPU / 3 GB; MongoDB 2,25 / 5,5; Redis 0,5 / 1,5; *workers* 1,75 vCPU / 2 GB no total.
- `Parking.Workers` corre como um contentor por instância. A instância 1 (1,0 vCPU) tem o publicador, um projetor, o republicador, o reconciliador, a agregação e o ciclo de vida. As instâncias 2 a 4 (0,25 vCPU cada) só projetam.
- A repartição final, incluindo primários e réplicas, fixa-se no ensaio formativo (Q9).

Em V-PG e V-MG (Q9b), a API mantém 2 vCPU / 2 GB. Os 6 vCPU / 12 GB da variante vão para a base de dados e para os *workers* de agregação e ciclo de vida.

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
| F1 | rampa com 1, 2 e 4 consumidores (H); em V-PG, rampa da taxa de chegada com recursos fixos (Q19) | H: eficiência ≥ 0,8; latência dentro do RNF-01. V-PG: ponto de saturação e latência comparados com H |
| G1 | carga com alterações | janela de consistência P95 < 1 s |
| G2 | publicador parado com N mensagens e reiniciado | N publicadas; 0 perdidas |
| G3 | entrega repetida aos projetores | estados inalterados |
| H1 | perda total do Redis | estado igual ao anterior; reconstrução < 60 s |
| I1 | novo tipo de sensor à carga nominal | 0 s de indisponibilidade |
| I2 | leitura de eventos antigos e novos | sem erros |
| I3 | a mesma alteração em V-PG e V-MG | tempos e indisponibilidade comparados |
| J1 | 24 h em tempo real com ~120 dias de histórico, 3 pares; agregação ativa nos dois casos; `Lifecycle:Enabled` alterna retenção, compressão e arquivo (Q5, Q6) | armazenamento ≥ 10 % e CPU ≥ 5 % inferiores (mediana e amplitude face aos limiares); M-F3 = 0 |
| K1 | E1 a E3 em V-PG e V-MG; rampa em H e V-PG | decisão das HP7a e HP7b |
| L1 | consultas por raio em posições conhecidas | parques e ordem iguais à referência |
| L2 | verificação de segurança | TLS, cifragem em repouso, RBAC, auditoria imutável, apagamento |

Cada teste automatizado leva o identificador do cenário no nome ou numa *trait*. Cada cenário de desempenho corre 5 vezes por variante, com 5 min de aquecimento excluídos e sementes registadas. Análise: teste exato de Mann-Whitney bilateral, A12 e correção de Holm na HP7a. O J1 decide-se de forma descritiva: com 3 pares, o Mann-Whitney exato bilateral tem p mínimo de 0,10 (Q6). Com 5 repetições, o p mínimo é cerca de 0,008, e a Holm na HP7a só pode ter significância com até 6 comparações.

O armazenamento conta-se como uma cópia lógica de cada repositório (dados e índices no primário, mais o arquivo em NDJSON comprimido com gzip); o total com réplicas regista-se à parte (Q4).

## 13. Alterações ao relatório que resultam desta especificação

| N.º | Secção | Alteração |
|---|---|---|
| R1 | 5.3 e Figura 8 | eventos gravados no MongoDB antes de entrarem no barramento; republicador |
| R2 | 5.6.2, 5.8, Tabelas 17 e 18 | confirmar a coerência com R1 |
| R3 | 5.3, 5.4, 5.4.1 e 5.9 | reservas, contratos, câmaras e parquímetros fora do protótipo |
| R4 | 7.1.2 | indicar os componentes novos no orçamento de recursos |
| R5 | 8.3 | alinhar a frase sobre contadores do processador com a 7.1.2 |
| R6 | 5.9 | descrever .NET 10, bibliotecas e estrutura da solução |
| R7 | 5.9, 7.1, 7.5 | variantes monolíticas: evento e estado na mesma transação; `IOutbox` projeta de forma síncrona (Q1) |
| R8 | 7.1, 7.4 | J1: agregação ativa nas duas condições; só retenção, compressão e arquivo alternam (Q5) |
| R9 | 7.1, 7.4, 7.6 | J1 com 24 h reais e 3 pares, decidido de forma descritiva face aos limiares (Q6) |
| R10 | 7.1.2 | nova repartição de recursos e topologia dos *workers* (Q9a, Q9b) |
| R11 | 5.3, 5.6.2 | reconciliador entre outbox e inbox; conta para o orçamento (Q10) |
| R12 | 5.3 | enriquecimento dos eventos a partir de um mapa de configuração em memória (Q11) |
| R13 | 7.6, 8 | âmbito do RNF-03 limitado ao H1 e ao G2; falha dos primários como limitação (Q18) |
| R14 | 7.1.3 | a Tabela 9 não tem a «duração média das ocupações»; o gerador é calibrado para as 6 «sessões de estacionamento por lugar e por dia», lidas como ocupações do sensor (interpretação aprovada pelo autor, F5-6A), e a duração é um resultado que se mede |
| R15 | 3 (Tabela 9) | «um evento a cada 5 min (288 por dia)» e «cerca de 17 eventos por segundo» diferem em 2 %; o protótipo segue os 17/s (um relatório a cada 294,12 s, 293,8 por sensor e 1 468 800 eventos por dia; F5-6A): o relatório deve usar estes valores ou declarar o arredondamento |
| R16 | 7.1.3 | os utilizadores, veículos, matrículas e meios de pagamento fictícios são gerados com o gerador de semente do protótipo, sem biblioteca de dados sintéticos (F5-H) |

## 14. Questões em aberto

Q1 a Q19 têm resposta em `docs/decisions.md`, já integrada nesta especificação. As divergências com a secção 7.1.3 do v43 (F5-6A) ficaram decididas na F5-H: relógio simulado no J1 e dados fictícios sem biblioteca. As marcadas (O) são provisórias até o orientador responder: Q1, Q4, Q5, Q6, Q7, Q9a, Q18 e Q19.

## 15. Riscos aceites na aprovação

| Risco | Efeito se se concretizar | Quando rever |
|---|---|---|
| A especificação foi aprovada antes de o orientador responder às questões (O) | Q1 ou Q9a alteradas obrigam a rever a F2 e a F6; Q5, Q6 ou Q19 alteradas obrigam a rever a F7 | assim que o orientador responder, e o mais tardar no ponto de controlo de 20/12 |
| R1 a R13 não foram confrontadas com o v43 (não está no repositório) | divergências por registar entre o relatório e o protótipo | antes de enviar ao orientador e na F8 (passo 10) |
| O calendário da F7 depende dos tempos de reposição (Q6) | o J1 pode não caber em 04/01 a 10/01 | F5 (passos 7 e 10); decisão a 20/12 |
