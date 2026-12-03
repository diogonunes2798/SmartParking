# Q4 (armazenamento do J1) e calendário do J1

Escrito a 03/12/2026. Tem três partes: a questão da Q4, a decisão do calendário do J1 e uma mensagem pronta a enviar ao orientador. Os valores medidos vêm do ensaio curto do J1 (`results/raw/j1/20261203T000330880Z-*.json`) e são **formativos**: um par de 30 minutos, que não decide o J1.

## 1. Q4: o que conta como armazenamento

### O problema

O J1 exige que, com o ciclo de vida ligado, o armazenamento seja pelo menos 10 % inferior. A Q4, enviada a 30/11, diz que se conta «uma cópia lógica de cada repositório (dados e índices do primário, mais o arquivo)». Não diz se, no MongoDB, «dados e índices» são o **espaço ocupado por dados** ou o **tamanho dos ficheiros em disco**. O ensaio mostrou que a resposta muda o sinal do resultado.

Quando o ciclo de vida apaga eventos, o motor do MongoDB (WiredTiger) marca o espaço como livre para o reutilizar, mas não o devolve logo ao disco.

### Os valores do ensaio

Depois da janela de 30 minutos, em MB (milhões de bytes):

| Definição | Ciclo de vida ligado | Desligado | Ligado em relação a desligado |
|---|---:|---:|---:|
| **Medida primária**, fixada antes da execução: MongoDB em uso + PostgreSQL + Redis + arquivo | 317,0 | 347,8 | **8,9 % inferior** |
| A mesma, sem o Redis | 301,2 | 323,8 | 7,0 % inferior |
| Só o que a política altera: MongoDB em uso + arquivo | 47,3 | 68,7 | 31,2 % inferior |
| MongoDB em disco (dados e índices) | 97,1 | 80,8 | **20,1 % superior** |
| Total com o MongoDB em disco | 369,4 | 360,0 | 2,6 % superior |
| Volumes físicos, com réplicas | 3165,7 | 3059,1 | 3,5 % superior |

CPU da variante na janela: 1332 s com o ciclo de vida ligado e 1281 s desligado, ou seja, **4,0 % superior** (o J1 pede pelo menos 5 % inferior; pela Q5, reporta-se com a causa).

### Ressalvas

- É um par, com uma execução do ciclo de vida e um historial muito menor que o do J1. Não se sabe como estes valores se comportam em 24 horas, em que o MongoDB pode reutilizar o espaço libertado.
- O Redis já diferia cerca de 8 MB entre as duas metades **antes** da janela, por razões alheias à política.
- O PostgreSQL e o Redis dependem de como o historial foi carregado, não da política. Falta fixar um procedimento para eles antes da F7.

### Recomendação

Manter como primária a definição fixada antes de haver valores (**MongoDB em uso**), e publicar ao lado, como secundária, a medida em disco, com a explicação. Escolher a definição depois de ver os resultados, ou escolher a que passa o limiar, retiraria valor à avaliação. A definição tem de ficar fechada antes da etiqueta `eval-v1`.

### O que o orientador tem de decidir

- **a) (recomendado)** MongoDB em uso como medida primária; em disco como secundária.
- **b)** MongoDB em disco como primária. É mais próxima do custo físico, mas no ensaio o resultado é desfavorável.
- **c)** Outra definição, a indicar antes de `eval-v1`.

## 2. Calendário do J1

### O que é preciso

O J1 são 3 pares, ou seja, 6 execuções de 24 horas em tempo real, cada uma sobre um historial de cerca de 120 dias (Q6). São **144 horas de máquina**, mais o tempo de repor o historial antes de cada execução. Durante as execuções a máquina não pode ser usada para mais nada.

O guião reserva-lhe 05/01 a 10/01, que são exatamente 144 horas: não sobra tempo para reposições. Começar a 04/01 só resulta se cada reposição demorar no máximo 4 horas, e nesse caso o K1, o F1 e os cenários até I3 não cabem em 02/01 e 03/01.

### O obstáculo maior: carregar o historial

A especificação não diz expressamente quantos eventos tem o historial de 120 dias. À densidade do cenário de referência (5 000 lugares, 288 eventos por lugar e por dia) são cerca de **173 milhões de eventos**.

No ensaio, carregar 287 997 eventos pela API demorou 3695 s e 4055 s, ou seja, entre 71 e 78 eventos por segundo (uma execução anterior chegou a 98). A esse ritmo, **uma reposição demoraria 20 a 28 dias**. Para caber em 4 horas seriam precisos cerca de 12 000 eventos por segundo.

Sem resolver isto, o J1 não é executável, seja qual for o calendário.

Caminhos possíveis, **nenhum medido ainda**:

| Caminho | Ideia | O que custa |
|---|---|---|
| Carregar diretamente no MongoDB | um carregador que não passa pela API | código novo; o caminho de carga deixa de ser o de produção e tem de se declarar |
| Carregar uma vez e repor por cópia | guardar uma cópia dos volumes depois do primeiro carregamento e restaurá-la antes de cada execução | exige espaço em disco; as datas do historial ficam fixas |
| Historial menor | menos eventos por lugar e por dia, ou menos lugares | afasta-se do cenário de referência; precisa do acordo do orientador |

Os dois primeiros podem combinar-se. O espaço em disco também tem de ser medido: há 184 GB livres no disco, e o historial à densidade de referência, em três nós do MongoDB, pode ocupar uma parte grande disso. Há ainda o risco de memória na agregação, registado em F4-11.

### O que mudou a favor

A F4 estava planeada para 21/12 a 24/12 e ficou concluída a 03/12. A F5 (24 h estimadas) e a F6 (36 h) somam 60 horas. A 36 horas por semana, pelas estimativas do guião, poderiam terminar por volta de meados de dezembro, o que permitiria **antecipar o J1 para a segunda quinzena de dezembro**, com folga para reposições e até para repetir uma execução. O guião já o prevê: «Se o código ficar pronto antes, antecipa tudo.» É uma estimativa, não uma garantia.

### Opções

- **a) (recomendado) Antecipar.** Começar a F5 pelo carregamento do historial, medir o tempo de reposição e o espaço o mais cedo possível, e marcar o J1 logo a seguir à `eval-v1`. Mantém as 6 execuções de 24 horas.
- **b) Manter 05/01 a 10/01.** Só é viável com reposições de poucos minutos, ou começando a 04/01 com reposições até 4 horas e mudando o K1 e o F1 para antes. Não há margem para falhas.
- **c) Reduzir o âmbito com o orientador:** historial menor, menos pares ou execuções mais curtas. Altera o método do relatório (v43) e a Q6. Fica como recurso.

### Quando decidir

O guião marca a decisão para **20/12**. Com a opção a), convém decidir antes: assim que a F5 meça o carregamento e a reposição.

## 3. Mensagem ao orientador (rascunho)

**Assunto:** Protótipo — duas questões sobre o J1 (armazenamento e calendário)

Caro Professor,

A fase de analítica e ciclo de vida está concluída. Fiz um ensaio curto do J1 (um par de 30 minutos, só formativo) e surgiram duas questões em que preciso do seu acordo.

**1. Definição do armazenamento (Q4).** Na medida que fixei antes do ensaio (dados e índices do MongoDB em uso, mais PostgreSQL, Redis e arquivo), o armazenamento ficou 8,9 % inferior com o ciclo de vida. Medindo os ficheiros do MongoDB em disco, ficou 20,1 % superior, porque o motor não devolve logo o espaço libertado. Proponho manter a primeira como medida primária e publicar a segunda ao lado, com a explicação. Concorda?

**2. Historial do J1 (Q6).** À densidade do cenário de referência, 120 dias são cerca de 173 milhões de eventos, e carregá-los pela API demoraria semanas por execução. Vou testar um carregamento direto e a reposição por cópia dos dados. Se não bastar, terei de propor um historial menor. Há alguma densidade mínima que considere necessária para o J1 ser válido?

Continuam também sem resposta as questões que enviei a 30/11. Posso mostrar-lhe os valores numa reunião curta.

Com os melhores cumprimentos,
[nome]
