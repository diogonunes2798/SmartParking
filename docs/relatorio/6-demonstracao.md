# 6 Demonstração (início, rascunho da F4)

Início escrito no fecho da F4 (03/12/2026). Tem o cenário e o ambiente. A execução dos casos de uso escreve-se na F8 (guião, passo 8), porque as definições de UC-01 a UC-05 estão no relatório e não no repositório.

## 6.1 Cenário de referência

A demonstração usa o cenário de referência do relatório (Tabela 9; secção 3 da especificação).

| Parâmetro | Valor |
|---|---|
| Lugares monitorizados | 5 000 |
| Eventos por sensor | 1 a cada 5 min (288 por dia) |
| Eventos por dia | cerca de 1,44 milhões |
| Débito médio / pico | 17 / 170 eventos por segundo |
| Sessões | 30 000 por dia (0,35/s em média, 3,5/s no pico) |
| Consultas de disponibilidade | 3,5/s em média, 35/s no pico |
| Pedidos de relatório | 1 por minuto |

São valores de projeto do cenário, não medições. Os perfis de carga que os reproduzem são da F5.

## 6.2 Ambiente

Uma só máquina: Windows 11 Pro, Ryzen 5 3600X, 24 GB, Docker Desktop com a máquina virtual limitada a 18 GB, e docker compose com limites de CPU e memória por contentor.

### Contentores da variante H

| Componente | Instâncias | vCPU | Memória | Imagem |
|---|---|---:|---:|---|
| PostgreSQL com PostGIS | primário e réplica | 1,0 + 0,5 | 2 GB + 1 GB | `postgis/postgis:18-3.7` |
| MongoDB | 3 nós em conjunto replicado | 3 × 0,75 | 3 × 1877 MB | `mongo:9.0.8` |
| Redis | primário e réplica | 0,35 + 0,15 | 1 GB + 512 MB | `redis:8.12.0` |
| *Workers* | 1 com os serviços únicos e 3 projetores | 1,0 + 3 × 0,25 | 1024 MB + 3 × 336 MB | `parking-workers` (.NET 10.0.15) |
| **Variante (total)** | | **6,0** | **cerca de 12 GB** | |
| API (fora do orçamento da variante) | 1 | 2,0 | 2 GB | `parking-api` (.NET 10.0.15) |

A repartição é a inicial (Q9a) e fixa-se no ensaio formativo da F5. As versões exatas e os *digests* das imagens estão em `docs/versions.md`.

Nas memórias, MB e GB são os limites do compose, em unidades binárias (MiB e GiB). O disco que contém o Docker está cifrado com BitLocker desde 02/12/2026; as execuções formativas do H1 e do I1 anteriores a essa data correram sem cifragem e não se comparam diretamente com as seguintes.

### Software

.NET 10 (SDK 10.0.404, *runtime* 10.0.15), ASP.NET Core com Minimal APIs, EF Core 10.0.15 com Npgsql, *driver* MongoDB 3.14.1 e StackExchange.Redis 3.4.35. A API só serve HTTPS fora do ambiente de desenvolvimento, e as ligações aos motores usam TLS com a autoridade de certificação do projeto.

### Como reproduzir

A partir do repositório: `scripts/build-images.ps1` constrói as imagens, `scripts/reset.ps1` repõe a variante H e `scripts/smoke-h.ps1` faz uma prova de ponta a ponta. Os segredos ficam num ficheiro `.env` fora do Git, com o modelo `deploy/.env.example`.

### Ainda não incluído

- O gerador de carga em contentor próprio (2 vCPU e 2 GB) é da F5; até lá, o simulador corre no anfitrião.
- As variantes V-PG e V-MG são da F6.

## 6.3 Execução dos casos de uso (por escrever na F8)

- UC-01
- UC-02
- UC-03
- UC-04
- UC-05
