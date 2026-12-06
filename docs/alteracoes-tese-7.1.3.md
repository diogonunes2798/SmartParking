# Alterações propostas à secção 7.1.3 (passo 7 da F5)

Texto para copiares para o Word. Cada bloco diz o que substituir e porquê. Os valores vêm dos registos em `results/raw/` (construção, cópia e restauro de cada conjunto).

## 1. Dados fictícios

**Substituir** a frase que diz que os utilizadores, veículos e meios de pagamento fictícios são «gerados com uma biblioteca de dados sintéticos» por:

> Os utilizadores, os veículos e os meios de pagamento fictícios são gerados pelo próprio simulador, a partir de uma semente fixa (20261203), o que torna o conjunto de dados reprodutível.

**Razão:** o código não usa nenhuma biblioteca de dados sintéticos (decisão F5-H, risco R16).

## 2. Relógio simulado e instante de restauro

**Acrescentar** depois da frase do relógio simulado (`TimeProvider`):

> Cada conjunto de dados é construído com o relógio simulado no fim da sua janela e é reposto sempre no mesmo instante fixo, igual em todas as variantes e repetições. Entre o fim da janela e esse instante há um intervalo sem eventos, em que cada lugar mantém o último estado. Como o intervalo é o mesmo em todas as execuções, não favorece nenhuma variante; fica declarado como limitação.

**Razão:** o relógio não pode ficar exatamente no fim da janela; a agregação calcula as horas até ao instante de restauro (decisões F5-H-CLK e F5-H-SNAP).

## 3. Janelas e dimensões dos conjuntos

**Substituir ou completar** os valores do histórico por:

| Conjunto | Janela (UTC) | Eventos |
|---|---|---|
| Histórico de 120 dias | 08/08/2026 a 06/12/2026 | 17 279 987 |
| Histórico de 1 dia (H1) | 05/12/2026 a 06/12/2026 | 1 468 803 |
| Só catálogo | sem histórico | 0 |

- Os três têm o mesmo catálogo: 10 zonas, 50 parques, 5 000 lugares, 5 000 condutores e 2 000 sessões abertas.
- O instante de restauro é 06/12/2026 às 06:00 UTC, igual nos três.
- Durante a construção do conjunto de 120 dias o ciclo de vida esteve desligado.

**Atenção ao valor de H1:** a tese diz «cerca de 1,44 milhões» de eventos no histórico de 1 dia, e o conjunto construído tem **1 468 803** (cerca de 1,47 milhões). O conjunto de 1 dia foi gerado a 17 eventos por segundo, que dá 1,47 milhões; o de 120 dias tem 144 000 por dia (17 279 987 ÷ 120 = 143 999,9). Confirma o que o texto da tese diz sobre a origem dos 1,44 milhões. Corrige o valor de H1 para 1,47 milhões, ou diz-me se preferes que o conjunto de 1 dia seja refeito para dar 1,44 milhões.

## 4. Estado inicial idêntico

A frase de que «todas as variantes de persistência partem de um estado idêntico» continua verdadeira para a variante H (cada conjunto é reposto a partir de cópias dos volumes, com o conteúdo confirmado por resumos). Para V-PG e V-MG falta ainda implementar a importação própria e a composição do *seeder* (fase F6).
